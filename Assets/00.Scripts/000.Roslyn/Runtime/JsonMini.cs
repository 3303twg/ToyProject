using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace RoslynLab
{
    enum JsonKind
    {
        Null,
        Bool,
        Number,
        String,
        Array,
        Object
    }

    sealed class JsonNode
    {
        public JsonKind Kind;
        public bool Bool;
        public double Number;
        public string Text;
        public List<JsonNode> Items;
        public Dictionary<string, JsonNode> Map;
        public string Raw;

        public JsonNode Get(string key)
        {
            JsonNode node;
            if (Map != null && Map.TryGetValue(key, out node))
                return node;
            return null;
        }

        public string Str(string key)
        {
            var node = Get(key);
            if (node == null || node.Kind != JsonKind.String)
                return "";
            return node.Text ?? "";
        }
    }

    static class JsonMini
    {
        public static string Quote(string value)
        {
            var builder = new StringBuilder(value == null ? 2 : value.Length + 8);
            builder.Append('"');
            if (value != null)
            {
                for (int i = 0; i < value.Length; i++)
                {
                    var c = value[i];
                    switch (c)
                    {
                        case '"': builder.Append("\\\""); break;
                        case '\\': builder.Append("\\\\"); break;
                        case '\b': builder.Append("\\b"); break;
                        case '\f': builder.Append("\\f"); break;
                        case '\n': builder.Append("\\n"); break;
                        case '\r': builder.Append("\\r"); break;
                        case '\t': builder.Append("\\t"); break;
                        default:
                            if (c < 32)
                                builder.Append("\\u").Append(((int)c).ToString("x4"));
                            else
                                builder.Append(c);
                            break;
                    }
                }
            }
            builder.Append('"');
            return builder.ToString();
        }

        public static JsonNode Parse(string source)
        {
            var parser = new Parser(source ?? "");
            var node = parser.ParseValue();
            parser.Skip();
            if (parser.HasMore)
                throw new FormatException("JSON 뒤에 문자가 더 있습니다.");
            return node;
        }

        sealed class Parser
        {
            readonly string source;
            int index;

            public Parser(string source)
            {
                this.source = source;
            }

            public bool HasMore
            {
                get { return index < source.Length; }
            }

            public void Skip()
            {
                while (index < source.Length && char.IsWhiteSpace(source[index]))
                    index++;
            }

            public JsonNode ParseValue()
            {
                Skip();
                if (index >= source.Length)
                    throw new FormatException("JSON이 비어 있습니다.");
                int start = index;
                char c = source[index];
                JsonNode node;
                if (c == '{')
                    node = ParseObject();
                else if (c == '[')
                    node = ParseArray();
                else if (c == '"')
                    node = ParseString();
                else if (c == 't' || c == 'f')
                    node = ParseBool();
                else if (c == 'n')
                    node = ParseNull();
                else
                    node = ParseNumber();
                node.Raw = source.Substring(start, index - start);
                return node;
            }

            JsonNode ParseObject()
            {
                index++;
                var map = new Dictionary<string, JsonNode>();
                Skip();
                if (index < source.Length && source[index] == '}')
                {
                    index++;
                    return new JsonNode { Kind = JsonKind.Object, Map = map };
                }
                while (index < source.Length)
                {
                    Skip();
                    var keyNode = ParseString();
                    Skip();
                    Expect(':');
                    var value = ParseValue();
                    map[keyNode.Text ?? ""] = value;
                    Skip();
                    if (index < source.Length && source[index] == ',')
                    {
                        index++;
                        continue;
                    }
                    Expect('}');
                    break;
                }
                return new JsonNode { Kind = JsonKind.Object, Map = map };
            }

            JsonNode ParseArray()
            {
                index++;
                var items = new List<JsonNode>();
                Skip();
                if (index < source.Length && source[index] == ']')
                {
                    index++;
                    return new JsonNode { Kind = JsonKind.Array, Items = items };
                }
                while (index < source.Length)
                {
                    items.Add(ParseValue());
                    Skip();
                    if (index < source.Length && source[index] == ',')
                    {
                        index++;
                        continue;
                    }
                    Expect(']');
                    break;
                }
                return new JsonNode { Kind = JsonKind.Array, Items = items };
            }

            JsonNode ParseString()
            {
                if (index >= source.Length || source[index] != '"')
                    throw new FormatException("문자열이 필요합니다.");
                index++;
                var builder = new StringBuilder();
                while (index < source.Length)
                {
                    char c = source[index++];
                    if (c == '"')
                        return new JsonNode { Kind = JsonKind.String, Text = builder.ToString() };
                    if (c != '\\')
                    {
                        builder.Append(c);
                        continue;
                    }
                    if (index >= source.Length)
                        break;
                    char e = source[index++];
                    switch (e)
                    {
                        case '"':
                        case '\\':
                        case '/': builder.Append(e); break;
                        case 'b': builder.Append('\b'); break;
                        case 'f': builder.Append('\f'); break;
                        case 'n': builder.Append('\n'); break;
                        case 'r': builder.Append('\r'); break;
                        case 't': builder.Append('\t'); break;
                        case 'u':
                            if (index + 4 > source.Length)
                                throw new FormatException("유니코드 이스케이프가 짧습니다.");
                            int code = int.Parse(source.Substring(index, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                            builder.Append((char)code);
                            index += 4;
                            break;
                        default:
                            builder.Append(e);
                            break;
                    }
                }
                throw new FormatException("문자열이 닫히지 않았습니다.");
            }

            JsonNode ParseBool()
            {
                if (Match("true"))
                    return new JsonNode { Kind = JsonKind.Bool, Bool = true };
                if (Match("false"))
                    return new JsonNode { Kind = JsonKind.Bool, Bool = false };
                throw new FormatException("참/거짓이 아닙니다.");
            }

            JsonNode ParseNull()
            {
                if (!Match("null"))
                    throw new FormatException("null이 아닙니다.");
                return new JsonNode { Kind = JsonKind.Null };
            }

            JsonNode ParseNumber()
            {
                int start = index;
                if (index < source.Length && (source[index] == '-' || source[index] == '+'))
                    index++;
                while (index < source.Length && (char.IsDigit(source[index]) || source[index] == '.' || source[index] == 'e' || source[index] == 'E' || source[index] == '+' || source[index] == '-'))
                    index++;
                double number;
                if (!double.TryParse(source.Substring(start, index - start), NumberStyles.Float, CultureInfo.InvariantCulture, out number))
                    throw new FormatException("숫자를 읽지 못했습니다.");
                return new JsonNode { Kind = JsonKind.Number, Number = number };
            }

            bool Match(string word)
            {
                if (index + word.Length > source.Length)
                    return false;
                if (string.CompareOrdinal(source, index, word, 0, word.Length) != 0)
                    return false;
                index += word.Length;
                return true;
            }

            void Expect(char c)
            {
                if (index >= source.Length || source[index] != c)
                    throw new FormatException("'" + c + "'가 필요합니다.");
                index++;
            }
        }
    }
}
