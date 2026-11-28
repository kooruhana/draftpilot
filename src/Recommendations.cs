using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;

namespace DraftPilot
{
    internal sealed class Champion
    {
        public string Id, Name, English, Key, Alias;
        public string DisplayName { get { return UiText.English ? English : string.IsNullOrEmpty(Alias) ? Name : Alias; } }
        public string ApiName { get { return Regex.Replace(English, @"[^a-zA-Z0-9]+", "_").Trim('_').ToUpperInvariant(); } }

        public bool Matches(string query)
        {
            return new[] { Name, Alias, English, Key }.Any(value =>
                value.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        public override string ToString() { return DisplayName; }
    }

    internal sealed class ChampionCatalog
    {
        private readonly Dictionary<string, Champion> byName = new Dictionary<string, Champion>();
        private readonly Dictionary<string, Champion> byId = new Dictionary<string, Champion>();
        public IEnumerable<Champion> All { get { return byId.Values; } }

        public ChampionCatalog()
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("DraftPilot.champions.tsv"))
            using (var reader = new StreamReader(stream))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    var f = line.Split('\t');
                    var champion = new Champion { Id = f[0], Name = f[1], Key = f[2], English = f[3], Alias = f[4] };
                    byId.Add(champion.Id, champion);
                    byName[Fold(champion.Key)] = byName[Fold(champion.English)] = champion;
                }
            }
        }

        public static string Fold(string name)
        {
            return Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]", "");
        }

        public Champion Find(string id)
        {
            Champion champion;
            return byId.TryGetValue(id, out champion) ? champion : null;
        }

        public Champion Resolve(string english, string numericId)
        {
            Champion champion;
            if (numericId != null && byId.TryGetValue(numericId, out champion)) return champion;
            var key = Fold(english);
            if (byName.TryGetValue(key, out champion)) return champion;
            champion = new Champion { Id = "opgg-" + key, Name = english, Key = english, English = english, Alias = "" };
            byName.Add(key, champion);
            byId.Add(champion.Id, champion);
            return champion;
        }
    }

    internal static class Roles
    {
        public static readonly string[] Keys = { "TOP", "JUNGLE", "MIDDLE", "BOTTOM", "UTILITY" };
        private static readonly string[] ApiKeys = { "top", "jungle", "mid", "adc", "support" };
        public static string ApiKey(string role) { return ApiKeys[Array.IndexOf(Keys, role)]; }
    }

    internal sealed class StatLine
    {
        public string english { get; set; }
        public string championId { get; set; }
        public int? tier { get; set; }
        public int? rank { get; set; }
        public int games { get; set; }
        public double rate { get; set; } // Provider's fraction in the range 0..1, from our pick's perspective.
        public bool? favorable { get; set; }
    }

    internal sealed class StatPage
    {
        public string role { get; set; }
        public string enemy { get; set; }
        public bool guide { get; set; }
        public long fetchedUtc { get; set; }
        public StatLine[] rows { get; set; }

        public bool IsFresh
        {
            get
            {
                var age = DateTime.UtcNow.Ticks - fetchedUtc;
                return age >= 0 && age < TimeSpan.TicksPerHour;
            }
        }

        public string LocalTime { get { return new DateTime(fetchedUtc, DateTimeKind.Utc).ToLocalTime().ToString("HH:mm"); } }

        public bool Valid(string expectedRole, string expectedEnemy, bool expectGuide = false)
        {
            return role == expectedRole && enemy == expectedEnemy && guide == expectGuide && (!guide || enemy != null) &&
                rows != null && rows.Length < 1000 &&
                (enemy != null || rows.Length > 0) && rows.All(row => row != null && !string.IsNullOrWhiteSpace(row.english)
                && ChampionCatalog.Fold(row.english).Length > 0 && row.games > 0 && row.rate >= 0 && row.rate <= 1
                && (enemy == null ? row.rank > 0 && !row.favorable.HasValue :
                    !string.IsNullOrEmpty(row.championId) && row.favorable.HasValue == !guide))
                && rows.Select(row => enemy == null ? ChampionCatalog.Fold(row.english) : row.championId).Distinct().Count() == rows.Length;
        }
    }

    internal sealed class PickRow
    {
        public Champion Champion;
        public StatLine Lane, Recommendation, Guide;
        public StatLine Matchup { get { return Guide ?? Recommendation; } }
        public bool InPool;

        public static IEnumerable<PickRow> Build(ChampionCatalog catalog, StatPage lane, StatPage counters,
            Champion opponent, HashSet<string> pool, StatPage guide = null)
        {
            var rows = new Dictionary<string, PickRow>();
            foreach (var page in new[] { lane, counters, guide })
            {
                if (page == null) continue;
                foreach (var stat in page.rows)
                {
                    var champion = catalog.Resolve(stat.english, stat.championId);
                    if (opponent != null && champion.Id == opponent.Id) continue;
                    PickRow row;
                    if (!rows.TryGetValue(champion.Id, out row))
                        rows[champion.Id] = row = new PickRow { Champion = champion, InPool = pool.Contains(champion.Id) };
                    if (page.enemy == null) row.Lane = stat;
                    else if (page.guide) row.Guide = stat;
                    else row.Recommendation = stat;
                }
            }
            foreach (var id in pool)
            {
                if (rows.ContainsKey(id) || (opponent != null && id == opponent.Id)) continue;
                var champion = catalog.Find(id);
                if (champion != null) rows.Add(id, new PickRow { Champion = champion, InPool = true });
            }
            return rows.Values.OrderByDescending(r => r.InPool)
                .ThenByDescending(r => r.Recommendation == null ? 0 : r.Recommendation.favorable == true ? 1 : -1)
                .ThenByDescending(r => r.Recommendation == null && r.Guide != null ? r.Guide.games : 0)
                .ThenByDescending(r => r.Matchup == null ? 0 : r.Matchup.rate)
                .ThenBy(r => r.Lane == null ? int.MaxValue : r.Lane.rank.Value)
                .ThenBy(r => r.Champion.Id, StringComparer.Ordinal);
        }
    }
}
