// Compact, dependency-free JSON parser/serializer for the Claude MCP plugin.
// JsonUtility can't round-trip arbitrary dictionaries/arrays, and we don't want
// to force a Newtonsoft dependency, so we ship a small self-contained parser.
//
// Parsed types: Dictionary<string,object>, List<object>, string, double, long,
// bool, null. Serializer handles those plus IDictionary/IEnumerable.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ClaudeMcp
{
    public static class MiniJson
    {
        public static object Deserialize(string json)
        {
            if (json == null) return null;
            return Parser.Parse(json);
        }

        public static string Serialize(object obj)
        {
            var sb = new StringBuilder();
            Serializer.Write(sb, obj);
            return sb.ToString();
        }

        // -- helpers for handler code -------------------------------------
        public static Dictionary<string, object> AsObject(object o)
        {
            return o as Dictionary<string, object> ?? new Dictionary<string, object>();
        }

        public static string GetString(Dictionary<string, object> d, string key, string fallback = null)
        {
            if (d != null && d.TryGetValue(key, out var v) && v != null) return v.ToString();
            return fallback;
        }

        public static double GetNumber(Dictionary<string, object> d, string key, double fallback = 0)
        {
            if (d != null && d.TryGetValue(key, out var v) && v != null)
            {
                try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); }
                catch { return fallback; }
            }
            return fallback;
        }

        public static bool GetBool(Dictionary<string, object> d, string key, bool fallback = false)
        {
            if (d != null && d.TryGetValue(key, out var v) && v is bool b) return b;
            return fallback;
        }

        public static List<object> GetArray(Dictionary<string, object> d, string key)
        {
            if (d != null && d.TryGetValue(key, out var v)) return v as List<object>;
            return null;
        }

        // -- parser -------------------------------------------------------
        private sealed class Parser : IDisposable
        {
            private const string WordBreak = "{}[],:\"";
            private System.IO.StringReader json;

            private Parser(string s) { json = new System.IO.StringReader(s); }

            public static object Parse(string s)
            {
                using (var p = new Parser(s)) return p.ParseValue();
            }

            public void Dispose() { json.Dispose(); json = null; }

            private Dictionary<string, object> ParseObject()
            {
                var table = new Dictionary<string, object>();
                json.Read(); // {
                while (true)
                {
                    switch (NextToken)
                    {
                        case Token.None: return null;
                        case Token.Comma: continue;
                        case Token.CurlyClose: return table;
                        default:
                            string name = ParseString();
                            if (name == null) return null;
                            if (NextToken != Token.Colon) return null;
                            json.Read(); // :
                            table[name] = ParseValue();
                            break;
                    }
                }
            }

            private List<object> ParseArray()
            {
                var array = new List<object>();
                json.Read(); // [
                bool parsing = true;
                while (parsing)
                {
                    Token t = NextToken;
                    switch (t)
                    {
                        case Token.None: return null;
                        case Token.Comma: continue;
                        case Token.SquareClose: parsing = false; break;
                        default: array.Add(ParseByToken(t)); break;
                    }
                }
                return array;
            }

            private object ParseValue()
            {
                return ParseByToken(NextToken);
            }

            private object ParseByToken(Token token)
            {
                switch (token)
                {
                    case Token.String: return ParseString();
                    case Token.Number: return ParseNumber();
                    case Token.CurlyOpen: return ParseObject();
                    case Token.SquareOpen: return ParseArray();
                    case Token.True: return true;
                    case Token.False: return false;
                    case Token.Null: return null;
                    default: return null;
                }
            }

            private string ParseString()
            {
                var s = new StringBuilder();
                json.Read(); // opening quote
                bool parsing = true;
                while (parsing)
                {
                    if (json.Peek() == -1) break;
                    char c = NextChar;
                    switch (c)
                    {
                        case '"': parsing = false; break;
                        case '\\':
                            if (json.Peek() == -1) { parsing = false; break; }
                            char e = NextChar;
                            switch (e)
                            {
                                case '"': s.Append('"'); break;
                                case '\\': s.Append('\\'); break;
                                case '/': s.Append('/'); break;
                                case 'b': s.Append('\b'); break;
                                case 'f': s.Append('\f'); break;
                                case 'n': s.Append('\n'); break;
                                case 'r': s.Append('\r'); break;
                                case 't': s.Append('\t'); break;
                                case 'u':
                                    var hex = new char[4];
                                    for (int i = 0; i < 4; i++) hex[i] = NextChar;
                                    s.Append((char)Convert.ToInt32(new string(hex), 16));
                                    break;
                            }
                            break;
                        default: s.Append(c); break;
                    }
                }
                return s.ToString();
            }

            private object ParseNumber()
            {
                string number = NextWord;
                if (number.IndexOf('.') == -1 && number.IndexOf('e') == -1 &&
                    number.IndexOf('E') == -1)
                {
                    long.TryParse(number, NumberStyles.Any, CultureInfo.InvariantCulture, out long l);
                    return l;
                }
                double.TryParse(number, NumberStyles.Any, CultureInfo.InvariantCulture, out double d);
                return d;
            }

            private void EatWhitespace()
            {
                while (json.Peek() != -1 && char.IsWhiteSpace((char)json.Peek()))
                {
                    json.Read();
                }
            }

            private char PeekChar => (char)json.Peek();
            private char NextChar => (char)json.Read();

            private string NextWord
            {
                get
                {
                    var word = new StringBuilder();
                    while (json.Peek() != -1 && WordBreak.IndexOf(PeekChar) == -1 &&
                           !char.IsWhiteSpace(PeekChar))
                    {
                        word.Append(NextChar);
                    }
                    return word.ToString();
                }
            }

            private enum Token
            {
                None, CurlyOpen, CurlyClose, SquareOpen, SquareClose,
                Colon, Comma, String, Number, True, False, Null
            }

            private Token NextToken
            {
                get
                {
                    EatWhitespace();
                    if (json.Peek() == -1) return Token.None;
                    switch (PeekChar)
                    {
                        case '{': return Token.CurlyOpen;
                        case '}': json.Read(); return Token.CurlyClose;
                        case '[': return Token.SquareOpen;
                        case ']': json.Read(); return Token.SquareClose;
                        case ',': json.Read(); return Token.Comma;
                        case '"': return Token.String;
                        case ':': return Token.Colon;
                        case '0': case '1': case '2': case '3': case '4':
                        case '5': case '6': case '7': case '8': case '9':
                        case '-': return Token.Number;
                    }
                    string word = NextWord;
                    switch (word)
                    {
                        case "false": return Token.False;
                        case "true": return Token.True;
                        case "null": return Token.Null;
                    }
                    return Token.None;
                }
            }
        }

        // -- serializer ---------------------------------------------------
        private static class Serializer
        {
            public static void Write(StringBuilder sb, object value)
            {
                if (value == null) { sb.Append("null"); return; }

                switch (value)
                {
                    case string s: WriteString(sb, s); break;
                    case bool b: sb.Append(b ? "true" : "false"); break;
                    case IDictionary dict: WriteObject(sb, dict); break;
                    case IList list: WriteArray(sb, list); break;
                    case char c: WriteString(sb, c.ToString()); break;
                    case float f:
                        sb.Append(f.ToString("R", CultureInfo.InvariantCulture)); break;
                    case double d:
                        sb.Append(d.ToString("R", CultureInfo.InvariantCulture)); break;
                    case sbyte _:
                    case byte _:
                    case short _:
                    case ushort _:
                    case int _:
                    case uint _:
                    case long _:
                    case ulong _:
                        sb.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
                        break;
                    default:
                        WriteString(sb, value.ToString());
                        break;
                }
            }

            private static void WriteObject(StringBuilder sb, IDictionary dict)
            {
                sb.Append('{');
                bool first = true;
                foreach (DictionaryEntry e in dict)
                {
                    if (!first) sb.Append(',');
                    WriteString(sb, e.Key.ToString());
                    sb.Append(':');
                    Write(sb, e.Value);
                    first = false;
                }
                sb.Append('}');
            }

            private static void WriteArray(StringBuilder sb, IList list)
            {
                sb.Append('[');
                bool first = true;
                foreach (var item in list)
                {
                    if (!first) sb.Append(',');
                    Write(sb, item);
                    first = false;
                }
                sb.Append(']');
            }

            private static void WriteString(StringBuilder sb, string str)
            {
                sb.Append('"');
                foreach (char c in str)
                {
                    switch (c)
                    {
                        case '"': sb.Append("\\\""); break;
                        case '\\': sb.Append("\\\\"); break;
                        case '\b': sb.Append("\\b"); break;
                        case '\f': sb.Append("\\f"); break;
                        case '\n': sb.Append("\\n"); break;
                        case '\r': sb.Append("\\r"); break;
                        case '\t': sb.Append("\\t"); break;
                        default:
                            if (c < ' ') sb.Append("\\u").Append(((int)c).ToString("x4"));
                            else sb.Append(c);
                            break;
                    }
                }
                sb.Append('"');
            }
        }
    }
}
