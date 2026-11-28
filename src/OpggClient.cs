using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace DraftPilot
{
    internal sealed class OpggClient : IDisposable
    {
        private const string Endpoint = "https://mcp-api.op.gg/mcp";
        private const string Protocol = "2025-06-18";
        private readonly HttpClient http;
        private readonly SemaphoreSlim gate = new SemaphoreSlim(1);
        private bool initialized;
        private string session;
        private int sequence;
        private DateTime retryAt;

        public OpggClient() : this(new HttpClientHandler {
            AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.Deflate | DecompressionMethods.GZip
        }) { }

        internal OpggClient(HttpMessageHandler handler) { http = new HttpClient(handler); }
        public void Dispose() { http.Dispose(); }

        public async Task<StatPage> FetchAsync(string role, Champion enemy, CancellationToken token)
        {
            var position = Roles.ApiKey(role);
            var args = new Dictionary<string, object> { { "position", position }, { "lang", "en_US" }, { "client_app", "DraftPilot/0.5" } };
            string tool;
            if (enemy == null)
            {
                tool = "lol_list_lane_meta_champions";
                args["desired_output_fields"] = new[] { "data.positions." + position + "[].{champion,play,win_rate,tier,rank}" };
            }
            else
            {
                tool = "lol_get_champion_analysis";
                args["game_mode"] = "ranked";
                args["tier"] = "diamond_plus";
                args["champion"] = enemy.ApiName;
                args["desired_output_fields"] = new[] { "champion", "position",
                    "data.weak_counters[].{champion_id,champion_name,play,counter_win_rate}",
                    "data.strong_counters[].{champion_id,champion_name,play,counter_win_rate}" };
            }
            var result = await CallAsync(tool, args, token).ConfigureAwait(false);
            return Parse(result, role, enemy);
        }

        public async Task<StatPage> FetchGuideAsync(string role, Champion enemy, CancellationToken token)
        {
            // The guide requires a second champion for its lane tips. data.counters contains
            // the first champion's lane-wide table, independently of that second champion.
            var position = Roles.ApiKey(role);
            string reference;
            switch (role)
            {
                case "TOP": reference = enemy.Id == "86" ? "DARIUS" : "GAREN"; break;
                case "JUNGLE": reference = enemy.Id == "32" ? "VI" : "AMUMU"; break;
                case "MIDDLE": reference = enemy.Id == "103" ? "SYNDRA" : "AHRI"; break;
                case "BOTTOM": reference = enemy.Id == "22" ? "JINX" : "ASHE"; break;
                case "UTILITY": reference = enemy.Id == "117" ? "LEONA" : "LULU"; break;
                default: throw new ArgumentOutOfRangeException("role");
            }
            var result = await CallAsync("lol_get_lane_matchup_guide", new {
                position, my_champion = enemy.ApiName, opponent_champion = reference,
                lang = "en_US", client_app = "DraftPilot/0.5"
            }, token).ConfigureAwait(false);
            return ParseGuide(result, role, enemy);
        }

        internal static StatPage ParseGuide(Dictionary<string, object> root, string role, Champion enemy)
        {
            var data = OpggWire.Map(OpggWire.Field(root, "data"));
            var summary = OpggWire.Map(OpggWire.Field(data, "summary"));
            var heroId = Integer(summary, "id");
            int knownId;
            var matchesHero = int.TryParse(enemy.Id, out knownId)
                ? heroId == knownId
                : ChampionCatalog.Fold(OpggWire.Field(root, "my_champion") as string ?? "") == ChampionCatalog.Fold(enemy.English);
            if (!matchesHero || !string.Equals(OpggWire.Field(root, "position") as string, Roles.ApiKey(role), StringComparison.OrdinalIgnoreCase))
                throw OpggWire.FormatError();

            var rows = new List<StatLine>();
            foreach (var row in OpggWire.Rows(data, "counters"))
            {
                var id = Integer(row, "champion_id");
                var games = Integer(row, "play");
                var enemyWins = Integer(row, "win");
                if (id <= 0 || enemyWins < 0 || enemyWins > games) throw OpggWire.FormatError();
                if (games == 0 || id == heroId) continue;
                rows.Add(new StatLine { championId = id.ToString(CultureInfo.InvariantCulture),
                    english = OpggWire.Field(row, "champion_name") as string, games = games,
                    rate = (double)(games - enemyWins) / games });
            }
            var page = new StatPage { role = role, enemy = enemy.Id, guide = true, fetchedUtc = DateTime.UtcNow.Ticks, rows = rows.ToArray() };
            if (!page.Valid(role, enemy.Id, true)) throw OpggWire.FormatError();
            return page;
        }

        private static int Integer(Dictionary<string, object> row, string key)
        {
            int value;
            if (!int.TryParse(Convert.ToString(OpggWire.Field(row, key), CultureInfo.InvariantCulture),
                NumberStyles.Integer, CultureInfo.InvariantCulture, out value)) throw OpggWire.FormatError();
            return value;
        }

        private static double Rate(Dictionary<string, object> row, string key)
        {
            double value;
            if (!double.TryParse(Convert.ToString(OpggWire.Field(row, key), CultureInfo.InvariantCulture),
                NumberStyles.Float, CultureInfo.InvariantCulture, out value)) throw OpggWire.FormatError();
            return value;
        }

        internal static StatPage Parse(Dictionary<string, object> root, string role, Champion enemy)
        {
            var data = OpggWire.Map(OpggWire.Field(root, "data"));
            var rows = new List<StatLine>();
            if (enemy == null)
            {
                var lanes = OpggWire.Map(OpggWire.Field(data, "positions"));
                foreach (var row in OpggWire.Rows(lanes, Roles.ApiKey(role)))
                {
                    rows.Add(new StatLine { english = OpggWire.Field(row, "champion") as string, games = Integer(row, "play"),
                        rate = Rate(row, "win_rate"), rank = Integer(row, "rank"),
                        tier = row.ContainsKey("tier") && row["tier"] != null ? (int?)Integer(row, "tier") : null });
                }
            }
            else
            {
                var returned = OpggWire.Field(root, "champion") as string;
                if (string.IsNullOrWhiteSpace(returned) ||
                    !string.Equals(OpggWire.Field(root, "position") as string, Roles.ApiKey(role), StringComparison.OrdinalIgnoreCase))
                    throw OpggWire.FormatError();
                var name = ChampionCatalog.Fold(returned);
                if (name != ChampionCatalog.Fold(enemy.English) && name != ChampionCatalog.Fold(enemy.Key) &&
                    !(enemy.Id == "20" && name == "nunuandwillump")) throw OpggWire.FormatError();
                if (!data.ContainsKey("weak_counters") && !data.ContainsKey("strong_counters") && !data.ContainsKey("counters_meta"))
                    throw OpggWire.FormatError();
                foreach (var field in new[] { "weak_counters", "strong_counters" })
                {
                    if (!data.ContainsKey(field)) continue;
                    foreach (var row in OpggWire.Rows(data, field))
                    {
                        rows.Add(new StatLine { english = OpggWire.Field(row, "champion_name") as string,
                            championId = Integer(row, "champion_id").ToString(CultureInfo.InvariantCulture),
                            games = Integer(row, "play"), rate = Rate(row, "counter_win_rate"), favorable = field == "weak_counters" });
                    }
                }
            }
            var page = new StatPage { role = role, enemy = enemy == null ? null : enemy.Id, fetchedUtc = DateTime.UtcNow.Ticks, rows = rows.ToArray() };
            if (!page.Valid(role, page.enemy)) throw OpggWire.FormatError();
            return page;
        }

        private async Task<Dictionary<string, object>> CallAsync(string name, object args, CancellationToken token)
        {
            await gate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                if (DateTime.UtcNow < retryAt) throw new InvalidDataException("OP.GG rate limit reached. Try again later.");
                if (!initialized) await InitializeAsync(token).ConfigureAwait(false);
                Dictionary<string, object> result;
                try { result = await ExchangeAsync("tools/call", new { name, arguments = args }, token).ConfigureAwait(false); }
                catch (SessionExpired)
                {
                    initialized = false;
                    await InitializeAsync(token).ConfigureAwait(false);
                    result = await ExchangeAsync("tools/call", new { name, arguments = args }, token).ConfigureAwait(false);
                }
                if (result.ContainsKey("isError") && Equals(result["isError"], true))
                    throw new InvalidDataException("OP.GG could not complete the query. Try again later.");
                object structured;
                if (result.TryGetValue("structuredContent", out structured) && structured is Dictionary<string, object> &&
                    OpggWire.Map(structured).ContainsKey("data")) return OpggWire.Map(structured);
                foreach (var block in OpggWire.Rows(result, "content"))
                {
                    object value;
                    if (!block.TryGetValue("text", out value) || !(value is string)) continue;
                    var text = ((string)value).TrimStart();
                    if (text.StartsWith("class ", StringComparison.Ordinal) || text.StartsWith("{", StringComparison.Ordinal))
                        return OpggWire.Decode(text);
                }
                throw OpggWire.FormatError();
            }
            finally { gate.Release(); }
        }

        private async Task InitializeAsync(CancellationToken token)
        {
            session = null;
            var result = await ExchangeAsync("initialize", new { protocolVersion = Protocol,
                capabilities = new Dictionary<string, object>(), clientInfo = new { name = "DraftPilot", version = "0.5" } }, token).ConfigureAwait(false);
            if (!Equals(OpggWire.Field(result, "protocolVersion"), Protocol)) throw OpggWire.FormatError();
            await ExchangeAsync("notifications/initialized", null, token).ConfigureAwait(false);
            initialized = true;
        }

        private sealed class SessionExpired : IOException { }

        private async Task<Dictionary<string, object>> ExchangeAsync(string method, object parameters, CancellationToken token)
        {
            var id = ++sequence;
            var envelope = new Dictionary<string, object> { { "jsonrpc", "2.0" }, { "method", method } };
            if (parameters != null) { envelope.Add("id", id); envelope.Add("params", parameters); }
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token))
            using (var request = new HttpRequestMessage(HttpMethod.Post, Endpoint))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(12));
                request.Headers.TryAddWithoutValidation("Accept", "application/json, text/event-stream");
                if (method != "initialize") request.Headers.TryAddWithoutValidation("MCP-Protocol-Version", Protocol);
                if (session != null) request.Headers.TryAddWithoutValidation("Mcp-Session-Id", session);
                request.Content = new StringContent(new JavaScriptSerializer().Serialize(envelope), Encoding.UTF8, "application/json");
                using (var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false))
                {
                    if (response.StatusCode == HttpStatusCode.NotFound && session != null && method == "tools/call")
                        throw new SessionExpired();
                    if ((int)response.StatusCode == 429)
                    {
                        var delay = response.Headers.RetryAfter;
                        retryAt = delay != null && delay.Date.HasValue ? delay.Date.Value.UtcDateTime :
                            DateTime.UtcNow.Add(delay == null || !delay.Delta.HasValue ? TimeSpan.FromMinutes(1) : delay.Delta.Value);
                        throw new InvalidDataException("OP.GG rate limit reached. Try again later.");
                    }
                    if (!response.IsSuccessStatusCode)
                        throw new InvalidDataException("OP.GG HTTP " + (int)response.StatusCode);
                    if (parameters == null) return null;
                    IEnumerable<string> ids;
                    if (method == "initialize" && response.Headers.TryGetValues("Mcp-Session-Id", out ids)) session = ids.First();
                    using (var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (timeout.Token.Register(stream.Dispose))
                    using (var reader = new StreamReader(stream, Encoding.UTF8))
                    {
                        var type = response.Content.Headers.ContentType;
                        if (type != null && type.MediaType == "text/event-stream")
                            return await ReadEventAsync(reader, id).ConfigureAwait(false);
                        var buffer = new char[8192];
                        var body = new StringBuilder();
                        int count;
                        while ((count = await reader.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false)) > 0)
                        {
                            body.Append(buffer, 0, count);
                            if (body.Length > 1024 * 1024) throw OpggWire.FormatError();
                        }
                        return Unwrap(body.ToString(), id) ?? throw OpggWire.FormatError();
                    }
                }
            }
        }

        private static async Task<Dictionary<string, object>> ReadEventAsync(StreamReader reader, int id)
        {
            var data = new StringBuilder();
            string line;
            while ((line = await reader.ReadLineAsync().ConfigureAwait(false)) != null)
            {
                if (line.StartsWith("data:", StringComparison.Ordinal)) data.AppendLine(line.Substring(5).TrimStart());
                if (data.Length > 1024 * 1024) throw OpggWire.FormatError();
                if (line.Length != 0 || data.Length == 0) continue;
                var result = Unwrap(data.ToString(), id);
                if (result != null) return result;
                data.Clear();
            }
            throw OpggWire.FormatError();
        }

        private static Dictionary<string, object> Unwrap(string json, int id)
        {
            var record = OpggWire.Map(new JavaScriptSerializer().DeserializeObject(json));
            object returned;
            if (!record.TryGetValue("id", out returned) || !Equals(returned, id)) return null;
            if (record.ContainsKey("error")) throw new InvalidDataException("OP.GG rejected the query.");
            return OpggWire.Map(OpggWire.Field(record, "result"));
        }
    }
}
