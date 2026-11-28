using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Web.Script.Serialization;

namespace DraftPilot
{
    internal sealed class Preferences
    {
        public string role { get; set; }
        public string language { get; set; }
        public bool topmost { get; set; }
        public Dictionary<string, string[]> pools { get; set; }

        public HashSet<string> Pool(string key)
        {
            string[] pool;
            return pools.TryGetValue(key, out pool) && pool != null
                ? new HashSet<string>(pool, StringComparer.Ordinal) : new HashSet<string>(StringComparer.Ordinal);
        }

        public void SetPool(string key, HashSet<string> pool)
        {
            var items = new string[pool.Count];
            pool.CopyTo(items);
            pools[key] = items;
        }
    }

    internal sealed class LocalData
    {
        private readonly string directory;
        public LocalData(string directory) { this.directory = directory; }

        public Preferences ReadPreferences()
        {
            var value = Read<Preferences>(Path.Combine(directory, "preferences.json")) ?? new Preferences();
            if (Array.IndexOf(Roles.Keys, value.role) < 0) value.role = "TOP";
            if (value.pools == null) value.pools = new Dictionary<string, string[]>();
            return value;
        }

        public void SavePreferences(Preferences value) { Write(Path.Combine(directory, "preferences.json"), value); }

        // A separate namespace keeps earlier Riot snapshots out of OP.GG views.
        private string PagePath(string role, string enemy, bool guide)
        {
            return Path.Combine(directory, "opgg-v1", role + "-" + (enemy ?? "lane") + (guide ? "-guide.json" : ".json"));
        }

        public StatPage ReadPage(string role, string enemy, bool guide = false)
        {
            var page = Read<StatPage>(PagePath(role, enemy, guide));
            return page != null && page.IsFresh && page.Valid(role, enemy, guide) ? page : null;
        }

        public void SavePage(StatPage page) { Write(PagePath(page.role, page.enemy, page.guide), page); }

        private static T Read<T>(string path) where T : class
        {
            try
            {
                using (var file = File.OpenRead(path))
                using (var reader = new StreamReader(file, Encoding.UTF8))
                {
                    if (file.Length > 1024 * 1024) return null;
                    return new JavaScriptSerializer().Deserialize<T>(reader.ReadToEnd());
                }
            }
            catch (Exception error) when (IsInputError(error)) { return null; }
        }

        private static void Write(string path, object value)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, new JavaScriptSerializer().Serialize(value), new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        public static bool IsInputError(Exception error)
        {
            return error is IOException || error is InvalidDataException || error is UnauthorizedAccessException ||
                error is InvalidOperationException || error is ArgumentException || error is FormatException ||
                error is OverflowException || error is HttpRequestException || error is OperationCanceledException;
        }
    }
}
