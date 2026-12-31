using System.Globalization;
using System.Numerics;
using System.Text;

namespace JsonExplorer.Core;

/// <summary>
/// Converts JSON5 text (comments, single quotes, unquoted keys, hex numbers, +/-/.5/5. numbers,
/// NaN/Infinity, line continuations, trailing commas) into text that System.Text.Json can parse.
/// </summary>
public static class Json5Normalizer
{
    private sealed class Ctx
    {
        public readonly string S;
        public int I;
        public readonly StringBuilder O;
        public readonly List<bool> Stack = new(); // true = object
        public bool ExpectKey;
        public int Specials;
        public Ctx(string s) { S = s; O = new StringBuilder(s.Length + 16); }
    }

    public static bool TryNormalize(string text, out string result, out int specialValues)
    {
        var c = new Ctx(text);
        result = "";
        specialValues = 0;
        try
        {
            while (true)
            {
                SkipTrivia(c, emit: true);
                if (c.I >= text.Length) break;
                if (!Token(c)) return false;
            }
        }
        catch (FormatException)
        {
            return false;
        }
        result = c.O.ToString();
        specialValues = c.Specials;
        return c.Stack.Count == 0;
    }

    private static bool IsWs(char ch) =>
        ch is ' ' or '\t' or '\r' or '\n' or '\v' or '\f' or '\u00A0' or '\uFEFF' or '\u2028' or '\u2029'
        || (ch > 127 && char.IsWhiteSpace(ch));

    private static void SkipTrivia(Ctx c, bool emit)
    {
        var s = c.S;
        while (c.I < s.Length)
        {
            char ch = s[c.I];
            if (IsWs(ch)) { if (emit) c.O.Append(' '); c.I++; }
            else if (ch == '/' && c.I + 1 < s.Length && s[c.I + 1] == '/')
            {
                c.I += 2;
                while (c.I < s.Length && s[c.I] != '\n' && s[c.I] != '\r' && s[c.I] != '\u2028' && s[c.I] != '\u2029') c.I++;
            }
            else if (ch == '/' && c.I + 1 < s.Length && s[c.I + 1] == '*')
            {
                int end = s.IndexOf("*/", c.I + 2, StringComparison.Ordinal);
                if (end < 0) throw new FormatException("Unterminated comment");
                c.I = end + 2;
            }
            else break;
        }
    }

    private static bool Token(Ctx c)
    {
        var s = c.S;
        char ch = s[c.I];
        switch (ch)
        {
            case '{': c.O.Append('{'); c.Stack.Add(true); c.ExpectKey = true; c.I++; return true;
            case '[': c.O.Append('['); c.Stack.Add(false); c.ExpectKey = false; c.I++; return true;
            case '}':
            case ']':
                if (c.Stack.Count == 0) return false;
                c.Stack.RemoveAt(c.Stack.Count - 1);
                c.O.Append(ch); c.I++; c.ExpectKey = false; return true;
            case ',':
                c.O.Append(','); c.I++;
                c.ExpectKey = c.Stack.Count > 0 && c.Stack[^1];
                return true;
            case ':': c.O.Append(':'); c.I++; c.ExpectKey = false; return true;
            case '"':
            case '\'':
                ReadString(c, ch);
                return true;
        }

        if (c.ExpectKey && c.Stack.Count > 0 && c.Stack[^1])
        {
            int start = c.I;
            while (c.I < s.Length && (char.IsLetterOrDigit(s[c.I]) || s[c.I] == '_' || s[c.I] == '$' || s[c.I] == '\\'
                   || (s[c.I] > 127 && !IsWs(s[c.I]))))
                c.I++;
            if (c.I == start) return false;
            string name = s.Substring(start, c.I - start);
            AppendQuoted(c.O, name.Contains('\\') ? DecodeUnicodeEscapes(name) : name);
            return true;
        }

        if (ch is '+' or '-' or '.' || char.IsAsciiDigit(ch)) return ReadNumber(c);

        if (char.IsAsciiLetter(ch))
        {
            int start = c.I;
            while (c.I < s.Length && char.IsAsciiLetterOrDigit(s[c.I])) c.I++;
            string word = s.Substring(start, c.I - start);
            switch (word)
            {
                case "true": case "false": case "null": c.O.Append(word); return true;
                case "NaN": case "Infinity": c.O.Append('"').Append(word).Append('"'); c.Specials++; return true;
                default: return false;
            }
        }
        return false;
    }

    private static string DecodeUnicodeEscapes(string name)
    {
        var sb = new StringBuilder(name.Length);
        for (int i = 0; i < name.Length; i++)
        {
            if (name[i] == '\\' && i + 5 < name.Length + 0 && name[i + 1] == 'u'
                && int.TryParse(name.AsSpan(i + 2, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int cp))
            {
                sb.Append((char)cp); i += 5;
            }
            else sb.Append(name[i]);
        }
        return sb.ToString();
    }

    private static bool ReadNumber(Ctx c)
    {
        var s = c.S;
        int start = c.I;
        bool neg = false;
        if (s[c.I] == '+' || s[c.I] == '-') { neg = s[c.I] == '-'; c.I++; }

        if (string.CompareOrdinal(s, c.I, "Infinity", 0, 8) == 0)
        {
            c.I += 8; c.Specials++;
            c.O.Append(neg ? "\"-Infinity\"" : "\"Infinity\"");
            return true;
        }
        if (string.CompareOrdinal(s, c.I, "NaN", 0, 3) == 0)
        {
            c.I += 3; c.Specials++;
            c.O.Append("\"NaN\"");
            return true;
        }

        if (c.I + 1 < s.Length && s[c.I] == '0' && (s[c.I + 1] == 'x' || s[c.I + 1] == 'X'))
        {
            int h = c.I + 2, e = h;
            while (e < s.Length && Uri.IsHexDigit(s[e])) e++;
            if (e == h) return false;
            var v = BigInteger.Parse("0" + s.AsSpan(h, e - h).ToString(), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
            c.O.Append(neg ? "-" : "").Append(v.ToString(CultureInfo.InvariantCulture));
            c.I = e;
            return true;
        }

        int p = c.I;
        int intStart = p;
        while (p < s.Length && char.IsAsciiDigit(s[p])) p++;
        string intPart = s.Substring(intStart, p - intStart);
        string frac = "";
        if (p < s.Length && s[p] == '.')
        {
            int f = ++p;
            while (p < s.Length && char.IsAsciiDigit(s[p])) p++;
            frac = s.Substring(f, p - f);
        }
        if (intPart.Length == 0 && frac.Length == 0) return false;
        string exp = "";
        if (p < s.Length && (s[p] == 'e' || s[p] == 'E'))
        {
            int q = p + 1;
            if (q < s.Length && (s[q] == '+' || s[q] == '-')) q++;
            int d = q;
            while (q < s.Length && char.IsAsciiDigit(s[q])) q++;
            if (q == d) return false;
            exp = s.Substring(p, q - p);
            p = q;
        }
        if (intPart.Length == 0) intPart = "0";
        c.O.Append(neg ? "-" : "").Append(intPart);
        if (frac.Length > 0) c.O.Append('.').Append(frac);
        c.O.Append(exp);
        c.I = p;
        return start < p;
    }

    private static void ReadString(Ctx c, char quote)
    {
        var s = c.S;
        c.I++;
        var sb = new StringBuilder();
        while (true)
        {
            if (c.I >= s.Length) throw new FormatException("Unterminated string");
            char ch = s[c.I++];
            if (ch == quote) break;
            if (ch == '\\')
            {
                if (c.I >= s.Length) throw new FormatException("Bad escape");
                char e = s[c.I++];
                switch (e)
                {
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'v': sb.Append('\v'); break;
                    case '0': sb.Append('\0'); break;
                    case '\r': if (c.I < s.Length && s[c.I] == '\n') c.I++; break; // line continuation
                    case '\n': case '\u2028': case '\u2029': break;
                    case 'x':
                        if (c.I + 2 > s.Length || !int.TryParse(s.AsSpan(c.I, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int x))
                            throw new FormatException("Bad \\x escape");
                        sb.Append((char)x); c.I += 2; break;
                    case 'u':
                        if (c.I + 4 > s.Length || !int.TryParse(s.AsSpan(c.I, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int u))
                            throw new FormatException("Bad \\u escape");
                        sb.Append((char)u); c.I += 4; break;
                    default: sb.Append(e); break;
                }
            }
            else sb.Append(ch);
        }
        AppendQuoted(c.O, sb.ToString());
    }

    private static void AppendQuoted(StringBuilder o, string value)
    {
        o.Append('"');
        foreach (char ch in value)
        {
            switch (ch)
            {
                case '"': o.Append("\\\""); break;
                case '\\': o.Append("\\\\"); break;
                case '\n': o.Append("\\n"); break;
                case '\r': o.Append("\\r"); break;
                case '\t': o.Append("\\t"); break;
                case '\b': o.Append("\\b"); break;
                case '\f': o.Append("\\f"); break;
                default:
                    if (ch < 0x20 || ch == '\u2028' || ch == '\u2029') o.Append("\\u").Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                    else o.Append(ch);
                    break;
            }
        }
        o.Append('"');
    }
}
