using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace JsonExplorer.Core;

/// <summary>Plain / whole-word / regular-expression matcher working on spans (no allocation per test).</summary>
public sealed class TextMatcher
{
    private readonly string _needle;
    private readonly StringComparison _cmp;
    private readonly Regex? _regex;

    private TextMatcher(string needle, StringComparison cmp, Regex? regex)
    {
        _needle = needle;
        _cmp = cmp;
        _regex = regex;
    }

    public static TextMatcher Create(string query, bool matchCase, bool wholeWord, bool useRegex)
    {
        if (query.Length == 0) throw new ArgumentException("The search text is empty.");
        var cmp = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        if (!useRegex && !wholeWord) return new TextMatcher(query, cmp, null);

        string pattern = useRegex ? query : Regex.Escape(query);
        if (wholeWord) pattern = @"(?<![\p{L}\p{N}_])(?:" + pattern + @")(?![\p{L}\p{N}_])";
        var opts = RegexOptions.CultureInvariant | (matchCase ? RegexOptions.None : RegexOptions.IgnoreCase);
        try
        {
            return new TextMatcher(query, cmp, new Regex(pattern, opts | RegexOptions.NonBacktracking));
        }
        catch (NotSupportedException)
        {
            // Lookarounds / back-references need the backtracking engine; protect it with a timeout.
        }
        try
        {
            return new TextMatcher(query, cmp, new Regex(pattern, opts, TimeSpan.FromSeconds(2)));
        }
        catch (ArgumentException ex)
        {
            throw new ArgumentException("Invalid regular expression: " + ex.Message);
        }
    }

    public bool IsMatch(ReadOnlySpan<char> text)
    {
        if (_regex is null) return text.Contains(_needle, _cmp);
        try { return _regex.IsMatch(text); }
        catch (RegexMatchTimeoutException) { return false; }
    }
}

[Flags]
public enum SearchScope { Keys = 1, Values = 2, Both = 3 }

[Flags]
public enum ValueTypes { String = 1, Number = 2, Boolean = 4, Null = 8, All = 15 }

public sealed class SearchHit
{
    public SearchHit(Seg[] path, bool isKey, JsonValueKind kind, string preview)
    {
        Path = path;
        IsKey = isKey;
        Kind = kind;
        Preview = preview;
    }

    public Seg[] Path { get; }
    public bool IsKey { get; }
    public JsonValueKind Kind { get; set; }
    public string Preview { get; set; }

    public string PathText => PathFormat.ToJsonPath(Path);
}

public sealed class SearchResult
{
    public List<SearchHit> Hits { get; } = new();
    public bool Truncated { get; set; }
}

/// <summary>Streams over the raw JSON text and reports matching keys / values with their paths.</summary>
public sealed class TextSearch : IScanVisitor
{
    private readonly TextMatcher _m;
    private readonly SearchScope _scope;
    private readonly ValueTypes _types;
    private readonly int _max;
    private readonly Seg[]? _prefix;
    private readonly SearchResult _res = new();
    private char[] _buf = new char[1024];
    private SearchHit? _pendingKey;

    private TextSearch(TextMatcher m, SearchScope scope, ValueTypes types, int max, Seg[]? prefix)
    {
        _m = m;
        _scope = scope;
        _types = types;
        _max = max;
        _prefix = prefix;
    }

    public static SearchResult Run(JsonElement start, Seg[]? prefix, JsonReaderOptions ro, TextMatcher matcher,
        SearchScope scope, ValueTypes types, int maxHits, CancellationToken ct)
    {
        var s = new TextSearch(matcher, scope, types, maxHits, prefix);
        JsonScanner.Scan(JsonSource.Raw(start), ro, s, new PathTracker(), ct);
        return s._res;
    }

    private Seg[] FullPath(PathTracker t) => PathFormat.Concat(_prefix, t.ToSegs());

    private ReadOnlySpan<char> Text(ref Utf8JsonReader r)
    {
        var raw = r.ValueSpan;
        if (_buf.Length < raw.Length) _buf = new char[Math.Max(raw.Length, _buf.Length * 2)];
        if (r.TokenType is JsonTokenType.String or JsonTokenType.PropertyName)
        {
            int n = r.CopyString(_buf);
            return _buf.AsSpan(0, n);
        }
        int c = Encoding.UTF8.GetChars(raw, _buf);
        return _buf.AsSpan(0, c);
    }

    private static string Clip(ReadOnlySpan<char> s)
    {
        var sb = s.Length <= 200 ? s.ToString() : s[..200].ToString() + "\u2026";
        return sb.Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t");
    }

    public bool OnProperty(ref Utf8JsonReader r, PathTracker t)
    {
        if ((_scope & SearchScope.Keys) == 0) return true;
        var text = Text(ref r);
        if (_m.IsMatch(text))
        {
            if (_res.Hits.Count >= _max) { _res.Truncated = true; return false; }
            _pendingKey = new SearchHit(FullPath(t), true, JsonValueKind.Undefined, "");
            _res.Hits.Add(_pendingKey);
        }
        return true;
    }

    public bool OnValue(ref Utf8JsonReader r, PathTracker t)
    {
        var tok = r.TokenType;
        bool container = tok is JsonTokenType.StartObject or JsonTokenType.StartArray;

        if (_pendingKey is { } pk)
        {
            _pendingKey = null;
            switch (tok)
            {
                case JsonTokenType.StartObject: pk.Kind = JsonValueKind.Object; pk.Preview = "{\u2026}"; break;
                case JsonTokenType.StartArray: pk.Kind = JsonValueKind.Array; pk.Preview = "[\u2026]"; break;
                case JsonTokenType.String: pk.Kind = JsonValueKind.String; pk.Preview = Clip(Text(ref r)); break;
                case JsonTokenType.Number: pk.Kind = JsonValueKind.Number; pk.Preview = Clip(Text(ref r)); break;
                case JsonTokenType.True: pk.Kind = JsonValueKind.True; pk.Preview = "true"; break;
                case JsonTokenType.False: pk.Kind = JsonValueKind.False; pk.Preview = "false"; break;
                default: pk.Kind = JsonValueKind.Null; pk.Preview = "null"; break;
            }
        }

        if (container || (_scope & SearchScope.Values) == 0) return true;

        JsonValueKind kind;
        switch (tok)
        {
            case JsonTokenType.String: if ((_types & ValueTypes.String) == 0) return true; kind = JsonValueKind.String; break;
            case JsonTokenType.Number: if ((_types & ValueTypes.Number) == 0) return true; kind = JsonValueKind.Number; break;
            case JsonTokenType.True: if ((_types & ValueTypes.Boolean) == 0) return true; kind = JsonValueKind.True; break;
            case JsonTokenType.False: if ((_types & ValueTypes.Boolean) == 0) return true; kind = JsonValueKind.False; break;
            default: if ((_types & ValueTypes.Null) == 0) return true; kind = JsonValueKind.Null; break;
        }

        ReadOnlySpan<char> text = tok switch
        {
            JsonTokenType.String or JsonTokenType.Number => Text(ref r),
            JsonTokenType.True => "true",
            JsonTokenType.False => "false",
            _ => "null",
        };
        if (!_m.IsMatch(text)) return true;
        if (_res.Hits.Count >= _max) { _res.Truncated = true; return false; }
        _res.Hits.Add(new SearchHit(FullPath(t), false, kind, Clip(text)));
        return true;
    }

    public void OnEnd(ref Utf8JsonReader r, PathTracker t) { }
}
