using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace NightRacer.Physics.Plugins.SimLite
{
    /// <summary>
    /// Minimal strict JSON reader (copy of the arcade-u2 reader: plugins must not reference each other; a shared home is an RG-022/028 decision) (RFC 8259 subset: no comments, no trailing commas, duplicate keys refused, depth limited).
    /// The plugin cannot use System.Text.Json because it ships to a Mono player as a bare netstandard2.1 DLL. Only used at load time, never in Step.
    /// Result model: Dictionary&lt;string, object&gt; (object), List&lt;object&gt; (array), double, string, bool, null.
    /// </summary>
    internal sealed class MiniJson
    {
        private const int MaxDepth = 8;
        private readonly string _s;
        private int _i;

        private MiniJson(string s) { _s = s; }

        /// <summary>Returns false and sets <paramref name="error"/> (with a character offset) for any syntax error.</summary>
        public static bool TryParse(string text, out object value, out string error)
        {
            value = null;
            error = "";
            if (text == null) { error = "text is null"; return false; }
            var p = new MiniJson(text);
            try
            {
                p.SkipWs();
                value = p.ReadValue(0);
                p.SkipWs();
                if (p._i != p._s.Length) throw new FormatException("unexpected content after the JSON value");
                return true;
            }
            catch (FormatException ex)
            {
                value = null;
                error = ex.Message + " at offset " + p._i.ToString(CultureInfo.InvariantCulture);
                return false;
            }
        }

        private void SkipWs()
        {
            while (_i < _s.Length && (_s[_i] == ' ' || _s[_i] == '\t' || _s[_i] == '\n' || _s[_i] == '\r')) _i++;
        }

        private object ReadValue(int depth)
        {
            if (depth > MaxDepth) throw new FormatException("nesting deeper than " + MaxDepth);
            if (_i >= _s.Length) throw new FormatException("unexpected end of text");
            char c = _s[_i];
            if (c == '{') return ReadObject(depth);
            if (c == '[') return ReadArray(depth);
            if (c == '"') return ReadString();
            if (c == 't') { Expect("true"); return true; }
            if (c == 'f') { Expect("false"); return false; }
            if (c == 'n') { Expect("null"); return null; }
            if (c == '-' || (c >= '0' && c <= '9')) return ReadNumber();
            throw new FormatException("unexpected character '" + c + "'");
        }

        private void Expect(string word)
        {
            if (string.CompareOrdinal(_s, _i, word, 0, word.Length) != 0) throw new FormatException("invalid literal");
            _i += word.Length;
        }

        private Dictionary<string, object> ReadObject(int depth)
        {
            var d = new Dictionary<string, object>(StringComparer.Ordinal);
            _i++;
            SkipWs();
            if (_i < _s.Length && _s[_i] == '}') { _i++; return d; }
            while (true)
            {
                SkipWs();
                if (_i >= _s.Length || _s[_i] != '"') throw new FormatException("object key expected");
                string key = ReadString();
                if (d.ContainsKey(key)) throw new FormatException("duplicate key '" + key + "'");
                SkipWs();
                if (_i >= _s.Length || _s[_i] != ':') throw new FormatException("':' expected");
                _i++;
                SkipWs();
                d[key] = ReadValue(depth + 1);
                SkipWs();
                if (_i >= _s.Length) throw new FormatException("unexpected end of text");
                if (_s[_i] == ',') { _i++; continue; }
                if (_s[_i] == '}') { _i++; return d; }
                throw new FormatException("',' or '}' expected");
            }
        }

        private List<object> ReadArray(int depth)
        {
            var l = new List<object>();
            _i++;
            SkipWs();
            if (_i < _s.Length && _s[_i] == ']') { _i++; return l; }
            while (true)
            {
                SkipWs();
                l.Add(ReadValue(depth + 1));
                SkipWs();
                if (_i >= _s.Length) throw new FormatException("unexpected end of text");
                if (_s[_i] == ',') { _i++; continue; }
                if (_s[_i] == ']') { _i++; return l; }
                throw new FormatException("',' or ']' expected");
            }
        }

        private string ReadString()
        {
            var sb = new StringBuilder();
            _i++;
            while (true)
            {
                if (_i >= _s.Length) throw new FormatException("unterminated string");
                char c = _s[_i++];
                if (c == '"') return sb.ToString();
                if (c < ' ') throw new FormatException("control character in string");
                if (c != '\\') { sb.Append(c); continue; }
                if (_i >= _s.Length) throw new FormatException("unterminated string");
                char e = _s[_i++];
                switch (e)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u':
                        if (_i + 4 > _s.Length) throw new FormatException("bad \\u escape");
                        if (!int.TryParse(_s.Substring(_i, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int code)) throw new FormatException("bad \\u escape");
                        sb.Append((char)code);
                        _i += 4;
                        break;
                    default: throw new FormatException("bad escape");
                }
            }
        }

        private double ReadNumber()
        {
            int start = _i;
            if (_s[_i] == '-') _i++;
            if (_i >= _s.Length) throw new FormatException("bad number");
            if (_s[_i] == '0') _i++;
            else if (_s[_i] >= '1' && _s[_i] <= '9') { while (_i < _s.Length && _s[_i] >= '0' && _s[_i] <= '9') _i++; }
            else throw new FormatException("bad number");
            if (_i < _s.Length && _s[_i] == '.')
            {
                _i++;
                int d = _i;
                while (_i < _s.Length && _s[_i] >= '0' && _s[_i] <= '9') _i++;
                if (_i == d) throw new FormatException("bad number");
            }
            if (_i < _s.Length && (_s[_i] == 'e' || _s[_i] == 'E'))
            {
                _i++;
                if (_i < _s.Length && (_s[_i] == '+' || _s[_i] == '-')) _i++;
                int d = _i;
                while (_i < _s.Length && _s[_i] >= '0' && _s[_i] <= '9') _i++;
                if (_i == d) throw new FormatException("bad number");
            }
            if (!double.TryParse(_s.Substring(start, _i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) || double.IsNaN(v) || double.IsInfinity(v))
                throw new FormatException("number out of range");
            return v;
        }
    }
}
