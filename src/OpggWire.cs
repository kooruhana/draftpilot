using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace DraftPilot
{
    // The MCP text block declares record field order, then encodes nested records positionally.
    // The same record type may occur in both counter arrays. Its parent field carries the direction.
    internal sealed class OpggWire
    {
        private readonly Dictionary<string, string[]> types = new Dictionary<string, string[]>();
        private readonly string input;
        private int index;

        public static Dictionary<string, object> Decode(string text)
        {
            if (text.TrimStart().StartsWith("{", StringComparison.Ordinal))
                return Map(new JavaScriptSerializer().DeserializeObject(text));
            var parser = new OpggWire(text);
            var result = Map(parser.Value(0));
            parser.Space();
            if (parser.index != parser.input.Length) throw FormatError();
            return result;
        }

        private OpggWire(string value)
        {
            using (var reader = new StringReader(value.Trim()))
            {
                string line;
                while (!string.IsNullOrWhiteSpace(line = reader.ReadLine()))
                {
                    var match = Regex.Match(line, @"^class (\w+):\s*(.*)$");
                    if (!match.Success) throw FormatError();
                    var fields = match.Groups[2].Value;
                    types.Add(match.Groups[1].Value, fields.Length == 0 ? new string[0] :
                        fields.Split(',').Select(f => f.Trim()).ToArray());
                }
                input = reader.ReadToEnd();
            }
        }

        private void Space() { while (index < input.Length && char.IsWhiteSpace(input[index])) index++; }

        private bool Take(char c)
        {
            Space();
            if (index >= input.Length || input[index] != c) return false;
            index++;
            return true;
        }

        private object[] Sequence(char end, int depth)
        {
            var items = new List<object>();
            if (Take(end)) return items.ToArray();
            do { items.Add(Value(depth + 1)); } while (Take(','));
            if (!Take(end)) throw FormatError();
            return items.ToArray();
        }

        private object Value(int depth)
        {
            Space();
            if (depth > 32 || index >= input.Length) throw FormatError();
            if (Take('[')) return Sequence(']', depth);
            int start = index;
            if (Take('"'))
            {
                while (index < input.Length)
                {
                    char c = input[index++];
                    if (c == '\\') index++;
                    if (c == '"') return new JavaScriptSerializer().Deserialize<string>(input.Substring(start, index - start));
                }
                throw FormatError();
            }

            while (index < input.Length && !char.IsWhiteSpace(input[index]) && ",()[]".IndexOf(input[index]) < 0) index++;
            string token = input.Substring(start, index - start);
            if (Take('('))
            {
                string[] fields;
                if (!types.TryGetValue(token, out fields)) throw FormatError();
                var values = Sequence(')', depth);
                if (fields.Length != values.Length) throw FormatError();
                var record = new Dictionary<string, object>();
                for (int i = 0; i < fields.Length; i++) record.Add(fields[i], values[i]);
                return record;
            }
            if (token == "null") return null;
            if (token == "true" || token == "false") return token == "true";
            decimal number;
            if (decimal.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out number)) return number;
            throw FormatError();
        }

        public static InvalidDataException FormatError()
        {
            return new InvalidDataException("Unexpected OP.GG response format.");
        }

        public static Dictionary<string, object> Map(object value)
        {
            var record = value as Dictionary<string, object>;
            if (record == null) throw FormatError();
            return record;
        }

        public static object Field(Dictionary<string, object> record, string field)
        {
            object value;
            if (!record.TryGetValue(field, out value)) throw FormatError();
            return value;
        }

        public static IEnumerable<Dictionary<string, object>> Rows(Dictionary<string, object> record, string field)
        {
            var items = Field(record, field) as object[];
            if (items == null) throw FormatError();
            return items.Select(Map);
        }
    }
}
