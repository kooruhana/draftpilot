using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DraftPilot;

internal static class Checks
{
    private static void Require(bool value, string context)
    {
        if (!value) throw new Exception(context);
    }

    private static readonly ChampionCatalog Catalog = new ChampionCatalog();
    private static Champion Ahri { get { return Catalog.Resolve("Ahri", null); } }

    private static void Local(string directory)
    {
        using (var art = new ChampionArt())
        {
            foreach (var hero in Catalog.All)
                Require(art.Face(hero.Id) != null && art.Banner(hero.Id) != null, "Missing local art: " + hero.English);
            Require(art.Face("opgg-future") == null && art.Banner("opgg-future") == null, "Unknown hero fallback");
        }
        Require(Ahri.Matches("阿狸") && Ahri.Id == "103" && Catalog.Resolve("Wukong", null).Id == "62", "Champion aliases");
        // Both lists use the same record name. Only the parent field establishes perspective.
        var raw = "class Analysis: data,position,champion\nclass Data: strong_counters,weak_counters\n" +
            "class Counter: play,counter_win_rate,champion_name,champion_id\n\n" +
            "Analysis(Data([Counter(101,0.43,\"Ziggs\",115)],[Counter(180,0.56,\"Annie\",1)]),\"MID\",\"AHRI\")";
        var counters = OpggClient.Parse(OpggWire.Decode(raw), "MIDDLE", Ahri);
        var empty = OpggClient.Parse(OpggWire.Decode("{\"champion\":\"AHRI\",\"position\":\"MID\",\"data\":{\"counters_meta\":{\"message\":\"low sample\"}}}"), "MIDDLE", Ahri);
        Require(empty.rows.Length == 0, "Empty result");
        var lanes = OpggClient.Parse(OpggWire.Decode("class Root: data\nclass Data: positions\nclass Positions: mid\n" +
            "class Mid: rank,tier,play,win_rate,champion\n\nRoot(Data(Positions([Mid(1,1,250,0.51,\"Lux\"),Mid(2,2,210,0.52,\"Ziggs\")])))"), "MIDDLE", null);
        var picks = PickRow.Build(Catalog, lanes, counters, Ahri, new HashSet<string>()).ToArray();
        Require(picks.Length == 3 && picks[0].Champion.Id == "1" && picks[0].Lane == null &&
            picks[0].Matchup.rate == 0.56 && picks[1].Matchup == null && picks[2].Matchup.favorable == false, "Direction and missing data");
        Require(PickRow.Build(Catalog, lanes, counters, Ahri, new HashSet<string> { "115" }).First().Champion.Id == "115", "Personal pool priority");
        var guideJson = "{\"my_champion\":\"Ahri\",\"position\":\"mid\",\"data\":{\"summary\":{\"id\":103}," +
            "\"counters\":[{\"champion_id\":134,\"champion_name\":\"Syndra\",\"play\":6978,\"win\":3665}," +
            "{\"champion_id\":1,\"champion_name\":\"Annie\",\"play\":1500,\"win\":720}," +
            "{\"champion_id\":99,\"champion_name\":\"Lux\",\"play\":0,\"win\":0}]}}";
        var guide = OpggClient.ParseGuide(OpggWire.Decode(guideJson), "MIDDLE", Ahri);
        Require(guide.rows.Length == 2 && guide.rows[0].rate == (double)3313 / 6978, "Guide uses candidate wins, drops zero samples");
        var merged = PickRow.Build(Catalog, lanes, counters, Ahri, new HashSet<string> { "134" }, guide).ToArray();
        Require(merged.Length == 4 && merged[0].Champion.Id == "134" && merged[0].Recommendation == null &&
            merged[0].Matchup.games == 6978 && merged[1].Recommendation.favorable == true &&
            merged[1].Matchup.games == 1500 && merged[1].Matchup.rate == 0.52 && merged.Last().Matchup.games == 101,
            "Guide-only, shared, and recommendation-only rows keep distinct evidence");
        Require(PickRow.Build(Catalog, null, null, Ahri, new HashSet<string>(), guide).Count() == 2, "Guide works alone");
        foreach (var bad in new[] { guideJson.Replace("3665", "7000"), guideJson.Replace("\"id\":103", "\"id\":134"),
            guideJson.Replace("\"mid\"", "\"top\"") })
        {
            bool failed = false;
            try { OpggClient.ParseGuide(OpggWire.Decode(bad), "MIDDLE", Ahri); } catch (InvalidDataException) { failed = true; }
            Require(failed, "Reject impossible counts or unrelated guide");
        }
        Require(Catalog.Resolve("New Champion", null) == Catalog.Resolve("New Champion", "9999"), "New champion identity");

        bool rejected = false;
        try { OpggClient.Parse(OpggWire.Decode(raw), "JUNGLE", Ahri); }
        catch (InvalidDataException) { rejected = true; }
        Require(rejected, "Wrong lane rejected");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "preferences.json"),
            "{\"role\":\"MIDDLE\",\"pools\":{\"MIDDLE\":[\"1\"]},\"topmost\":true,\"feedUrl\":\"unused\"}");
        var local = new LocalData(directory);
        var preferences = local.ReadPreferences();
        Require(preferences.role == "MIDDLE" && preferences.topmost && preferences.Pool("MIDDLE").Contains("1"), "Upgrade preferences");
        local.SavePage(lanes);
        local.SavePage(counters);
        Require(local.ReadPage("MIDDLE", "103", true) == null, "Old shortlist cache cannot mask a missing guide");
        local.SavePage(guide);
        Require(local.ReadPage("MIDDLE", "103", true).rows[0].games == 6978, "Independent guide cache");
        Require(local.ReadPage("MIDDLE", null).rows.Length == 2 && local.ReadPage("MIDDLE", "103").rows.Length == 2 &&
            local.ReadPage("TOP", "103") == null, "Cache isolation");
        lanes.fetchedUtc = DateTime.UtcNow.AddHours(-2).Ticks;
        local.SavePage(lanes);
        Require(local.ReadPage("MIDDLE", null) == null, "Expired data");
        File.WriteAllText(Path.Combine(directory, "opgg-v1", "MIDDLE-103.json"), "{broken");
        Require(local.ReadPage("MIDDLE", "103") == null && local.ReadPage("MIDDLE", "103", true) != null, "Damaged cache isolation");
        Console.WriteLine("PASS offline checks");
    }

    private static async Task Live()
    {
        using (var client = new OpggClient())
        {
            foreach (var role in Roles.Keys)
            {
                var page = await client.FetchAsync(role, null, CancellationToken.None);
                Require(page.rows.Length > 0, role + " has rows");
                var unknown = PickRow.Build(Catalog, page, null, null, new HashSet<string>())
                    .Where(r => r.Champion.Id.StartsWith("opgg-")).Select(r => r.Champion.Name);
                Console.WriteLine("{0}: {1} ranked; English fallback [{2}]", role, page.rows.Length, string.Join(", ", unknown));
                var enemy = role == "MIDDLE" ? Ahri : Catalog.Resolve(page.rows[0].english, null);
                var guide = await client.FetchGuideAsync(role, enemy, CancellationToken.None);
                Require(guide.rows.Length > 6, role + " guide extends coverage");
                Console.WriteLine("{0} {1}: {2} guide matchups", role, enemy.English, guide.rows.Length);
                if (role == "MIDDLE")
                {
                    var syndra = guide.rows.Single(r => r.championId == "134");
                    Console.WriteLine("Syndra into Ahri: {0} games, {1:P2}", syndra.games, syndra.rate);
                }
            }
            var counters = await client.FetchAsync("MIDDLE", Ahri, CancellationToken.None);
            Require(counters.rows.Any(r => r.favorable == true) && counters.rows.Any(r => r.favorable == false), "Live matchup");
            Console.WriteLine("AHRI: {0} favorable / {1} unfavorable", counters.rows.Count(r => r.favorable == true), counters.rows.Count(r => r.favorable == false));
            var rare = await client.FetchAsync("UTILITY", Catalog.Resolve("Kassadin", null), CancellationToken.None);
            var rareGuide = await client.FetchGuideAsync("UTILITY", Catalog.Resolve("Kassadin", null), CancellationToken.None);
            Console.WriteLine("KASSADIN support: {0} recommended, {1} guide matchups", rare.rows.Length, rareGuide.rows.Length);
        }
    }

    [STAThread]
    public static void Main(string[] args)
    {
        string work = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "checks", Guid.NewGuid().ToString("N"));
        Local(Path.Combine(work, "offline"));
        if (args.Contains("--live")) Live().GetAwaiter().GetResult();
        if (args.Contains("--window")) WindowChecks.Run(Path.Combine(work, "window"));
    }
}
