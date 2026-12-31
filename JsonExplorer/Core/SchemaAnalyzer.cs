using System.Buffers.Text;
using System.Text;
using System.Text.Json;

namespace JsonExplorer.Core;

/// <summary>Statistics for one normalised path (array indexes are collapsed to "[]").</summary>
public sealed class PathStat
{
    internal static readonly PathStat Dead = new("?", null, null);

    internal PathStat(string name, byte[]? nameUtf8, PathStat? parent, bool isItems = false, bool isOverflow = false)
    {
        Name = name;
        NameUtf8 = nameUtf8;
        Parent = parent;
        IsItems = isItems;
        IsOverflow = isOverflow;
    }

    public string Name { get; }
    internal byte[]? NameUtf8 { get; }
    public PathStat? Parent { get; }
    public bool IsItems { get; }
    public bool IsOverflow { get; }
    public List<PathStat> Children { get; } = new();
    internal Dictionary<ulong, PathStat>? Index;
    internal PathStat? Items;
    internal PathStat? Overflow;
    internal int PropCount;

    public string FullPath { get; internal set; } = "$";
    public int Level { get; internal set; }

    public long Count, Objects, Arrays, Strings, Integers, Floats, Booleans, TrueCount, Nulls, BigInts;
    public double Min = double.PositiveInfinity, Max = double.NegativeInfinity;
    internal byte[]? MinRaw, MaxRaw;
    internal int MinRawLen, MaxRawLen;
    public int MinLen = int.MaxValue, MaxLen = -1;
    public int MinItems = int.MaxValue, MaxItems = -1;
    public int MinKeys = int.MaxValue, MaxKeys = -1;
    internal HashSet<ulong>? Distinct;
    public bool DistinctCapped;
    internal int[]? KindCounts;
    internal int Sampled;
    public string Example { get; internal set; } = "";
    public string Semantic { get; internal set; } = "";

    public long Numbers => Integers + Floats;
    public int DistinctCount => Distinct?.Count ?? 0;

    public string MinText => MinRaw is null ? "" : Encoding.UTF8.GetString(MinRaw, 0, MinRawLen);
    public string MaxText => MaxRaw is null ? "" : Encoding.UTF8.GetString(MaxRaw, 0, MaxRawLen);

    public string TypesText
    {
        get
        {
            var parts = new List<string>(6);
            if (Objects > 0) parts.Add("object");
            if (Arrays > 0) parts.Add("array");
            if (Strings > 0) parts.Add("string");
            if (Integers > 0) parts.Add("integer");
            if (Floats > 0) parts.Add("number");
            if (Booleans > 0) parts.Add("boolean");
            if (Nulls > 0) parts.Add("null");
            return string.Join(" | ", parts);
        }
    }

    /// <summary>Percentage of the parent objects that contain this property (null when not applicable).</summary>
    public double? Coverage
    {
        get
        {
            if (Parent is null || IsItems || IsOverflow || Parent.IsOverflow || Parent.Objects == 0) return null;
            return Math.Min(100.0, 100.0 * Count / Parent.Objects);
        }
    }
}

internal static class SchemaTrie
{
    public const int MaxPropsPerNode = 2000;
    private const ulong Prime = 1099511628211UL;

    public static ulong Hash(ReadOnlySpan<byte> b)
    {
        ulong h = 14695981039346656037UL;
        foreach (byte x in b) { h ^= x; h *= Prime; }
        return h;
    }

    public static PathStat Child(PathStat parent, ReadOnlySpan<byte> name, bool create)
    {
        if (ReferenceEquals(parent, PathStat.Dead)) return PathStat.Dead;
        ulong h = Hash(name);
        var idx = parent.Index;
        if (idx is not null)
        {
            while (idx.TryGetValue(h, out var n))
            {
                if (name.SequenceEqual(n.NameUtf8)) return n;
                h = h * Prime + 1;
            }
        }
        if (!create) return parent.Overflow ?? PathStat.Dead;
        if (parent.PropCount >= MaxPropsPerNode)
        {
            if (parent.Overflow is null)
            {
                parent.Overflow = new PathStat("*", null, parent, isOverflow: true);
                parent.Children.Add(parent.Overflow);
            }
            return parent.Overflow;
        }
        idx = parent.Index ??= new Dictionary<ulong, PathStat>();
        var node = new PathStat(Encoding.UTF8.GetString(name), name.ToArray(), parent);
        idx[h] = node;
        parent.Children.Add(node);
        parent.PropCount++;
        return node;
    }

    public static PathStat Items(PathStat parent, bool create)
    {
        if (ReferenceEquals(parent, PathStat.Dead)) return PathStat.Dead;
        if (parent.Items is not null) return parent.Items;
        if (!create) return PathStat.Dead;
        parent.Items = new PathStat("[]", null, parent, isItems: true);
        parent.Children.Add(parent.Items);
        return parent.Items;
    }
}

/// <summary>Walks a document while following the normalised path trie.</summary>
public abstract class SchemaWalker : IScanVisitor
{
    private readonly PathStat _root;
    private readonly bool _create;
    private PathStat[] _container = new PathStat[64];
    private PathStat[] _prop = new PathStat[64];

    protected SchemaWalker(PathStat root, bool create)
    {
        _root = root;
        _create = create;
    }

    private void Ensure(int d)
    {
        if (d < _container.Length) return;
        int n = Math.Max(d + 1, _container.Length * 2);
        Array.Resize(ref _container, n);
        Array.Resize(ref _prop, n);
    }

    protected abstract bool Visit(PathStat node, ref Utf8JsonReader r, PathTracker t);
    protected virtual void End(PathStat node, bool isArray, int count) { }

    public bool OnProperty(ref Utf8JsonReader r, PathTracker t)
    {
        int d = t.Depth - 1;
        Ensure(d);
        if (r.ValueIsEscaped) _prop[d] = SchemaTrie.Child(_container[d], Encoding.UTF8.GetBytes(r.GetString()!), _create);
        else _prop[d] = SchemaTrie.Child(_container[d], r.ValueSpan, _create);
        return true;
    }

    public bool OnValue(ref Utf8JsonReader r, PathTracker t)
    {
        int d = t.Depth;
        PathStat node = d == 0 ? _root : t.InArray ? SchemaTrie.Items(_container[d - 1], _create) : _prop[d - 1];
        if (r.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
        {
            Ensure(d);
            _container[d] = node;
        }
        return Visit(node, ref r, t);
    }

    public void OnEnd(ref Utf8JsonReader r, PathTracker t)
        => End(_container[t.Depth - 1], r.TokenType == JsonTokenType.EndArray, t.Count);
}

public sealed class DocSummary
{
    public long Values, Objects, Arrays, Strings, Numbers, Booleans, Nulls, Properties;
    public int MaxDepth;
    public int DistinctPaths;
    public long BigNumbers;
}

public sealed class SchemaResult
{
    public SchemaResult(PathStat root, DocSummary summary, List<PathStat> flat)
    {
        Root = root;
        Summary = summary;
        Flat = flat;
    }

    public PathStat Root { get; }
    public DocSummary Summary { get; }
    public List<PathStat> Flat { get; }
}

public sealed class SchemaAnalyzer : SchemaWalker
{
    private const int MaxDistinct = 20_000;
    private const int MaxSample = 300;
    private readonly DocSummary _s = new();
    private readonly char[] _buf = new char[601];

    private SchemaAnalyzer(PathStat root) : base(root, create: true) { }

    public static SchemaResult Analyze(JsonSource src, CancellationToken ct)
    {
        var root = new PathStat("$", null, null);
        var a = new SchemaAnalyzer(root);
        JsonScanner.Scan(JsonSource.Raw(src.Root), src.ReaderOptions, a, new PathTracker(), ct);

        var flat = new List<PathStat>();
        Finish(root, "$", 0, flat);
        a._s.DistinctPaths = flat.Count;
        return new SchemaResult(root, a._s, flat);
    }

    private static void Finish(PathStat n, string path, int level, List<PathStat> flat)
    {
        n.FullPath = path;
        n.Level = level;
        n.Semantic = Semantic(n);
        if (n.Count > 0) flat.Add(n);
        foreach (var c in n.Children)
        {
            string p;
            if (c.IsItems) p = path + "[]";
            else if (c.IsOverflow) p = path + ".*";
            else
            {
                var sb = new StringBuilder(path);
                PathFormat.AppendMember(sb, c.Name);
                p = sb.ToString();
            }
            Finish(c, p, level + 1, flat);
        }
    }

    private static string Semantic(PathStat n)
    {
        if (n.Strings > 0 && n.KindCounts is { } kc)
        {
            int nonEmpty = n.Sampled - kc[(int)StringKind.Empty];
            if (nonEmpty > 0)
            {
                int best = -1, bestCount = 0;
                for (int i = 0; i < kc.Length; i++)
                {
                    if (i is (int)StringKind.Text or (int)StringKind.Empty) continue;
                    if (kc[i] > bestCount) { best = i; bestCount = kc[i]; }
                }
                if (best >= 0 && bestCount >= 0.9 * nonEmpty) return StringClassifier.Labels[best];
            }
            return n.Sampled > 0 && kc[(int)StringKind.Empty] == n.Sampled ? "Empty string" : "Text";
        }
        if (n.Numbers > 0 && n.Strings == 0 && n.Floats == 0 && n.Integers > 0)
        {
            if (n.Min >= 946684800 && n.Max <= 4102444800) return "Unix time (seconds)?";
            if (n.Min >= 946684800000 && n.Max <= 4102444800000) return "Unix time (milliseconds)?";
        }
        return "";
    }

    protected override bool Visit(PathStat n, ref Utf8JsonReader r, PathTracker t)
    {
        n.Count++;
        _s.Values++;
        if (t.Depth > _s.MaxDepth) _s.MaxDepth = t.Depth;

        switch (r.TokenType)
        {
            case JsonTokenType.StartObject:
                n.Objects++; _s.Objects++;
                break;
            case JsonTokenType.StartArray:
                n.Arrays++; _s.Arrays++;
                break;
            case JsonTokenType.String:
                n.Strings++; _s.Strings++;
                VisitString(n, ref r);
                break;
            case JsonTokenType.Number:
                _s.Numbers++;
                VisitNumber(n, ref r);
                break;
            case JsonTokenType.True:
            case JsonTokenType.False:
                n.Booleans++; _s.Booleans++;
                if (r.TokenType == JsonTokenType.True) n.TrueCount++;
                AddDistinct(n, (ulong)r.TokenType, default);
                if (n.Example.Length == 0) n.Example = r.TokenType == JsonTokenType.True ? "true" : "false";
                break;
            case JsonTokenType.Null:
                n.Nulls++; _s.Nulls++;
                break;
        }
        return true;
    }

    protected override void End(PathStat n, bool isArray, int count)
    {
        if (isArray)
        {
            if (count < n.MinItems) n.MinItems = count;
            if (count > n.MaxItems) n.MaxItems = count;
        }
        else
        {
            _s.Properties += count;
            if (count < n.MinKeys) n.MinKeys = count;
            if (count > n.MaxKeys) n.MaxKeys = count;
        }
    }

    private static void AddDistinct(PathStat n, ulong seed, ReadOnlySpan<byte> raw)
    {
        if (n.DistinctCapped) return;
        var set = n.Distinct ??= new HashSet<ulong>();
        set.Add(SchemaTrie.Hash(raw) ^ (seed * 0x9E3779B97F4A7C15UL));
        if (set.Count >= MaxDistinct) n.DistinctCapped = true;
    }

    private void VisitString(PathStat n, ref Utf8JsonReader r)
    {
        var raw = r.ValueSpan;
        int chars = Encoding.UTF8.GetCharCount(raw);
        if (chars < n.MinLen) n.MinLen = chars;
        if (chars > n.MaxLen) n.MaxLen = chars;
        AddDistinct(n, (ulong)JsonTokenType.String, raw);

        if (n.Sampled < MaxSample || n.Example.Length == 0)
        {
            Span<char> buf = _buf;
            ReadOnlySpan<char> text = default;
            if (raw.Length <= 600)
            {
                int c = r.CopyString(buf);
                text = buf[..c];
            }
            if (n.Example.Length == 0 && raw.Length > 0)
                n.Example = raw.Length <= 600 ? Truncate(text.ToString()) : Truncate(Encoding.UTF8.GetString(raw[..200])) ;
            if (n.Sampled < MaxSample)
            {
                n.Sampled++;
                var kind = raw.Length <= 600
                    ? StringClassifier.Classify(text)
                    : ClassifyLong(ref r);
                (n.KindCounts ??= new int[StringClassifier.Labels.Length])[(int)kind]++;
            }
        }
    }

    private static StringKind ClassifyLong(ref Utf8JsonReader r)
    {
        var raw = r.ValueSpan;
        if (raw.Length >= 2 && ((raw[0] == '{' && raw[^1] == '}') || (raw[0] == '[' && raw[^1] == ']')))
            return StringKind.Json;
        return StringKind.Text;
    }

    private static string Truncate(string s) => s.Length <= 80 ? s : s[..80] + "…";

    private static void VisitNumber(PathStat n, ref Utf8JsonReader r)
    {
        var raw = r.ValueSpan;
        bool isInt = true;
        foreach (byte b in raw)
            if (b is (byte)'.' or (byte)'e' or (byte)'E') { isInt = false; break; }
        if (isInt)
        {
            n.Integers++;
            if (!Utf8Parser.TryParse(raw, out long _, out int _)) n.BigInts++;
        }
        else n.Floats++;

        AddDistinct(n, (ulong)JsonTokenType.Number, raw);
        if (n.Example.Length == 0) n.Example = Encoding.UTF8.GetString(raw);

        if (Utf8Parser.TryParse(raw, out double d, out _) && !double.IsInfinity(d))
        {
            if (d < n.Min) { n.Min = d; Store(ref n.MinRaw, ref n.MinRawLen, raw); }
            if (d > n.Max) { n.Max = d; Store(ref n.MaxRaw, ref n.MaxRawLen, raw); }
        }
    }

    private static void Store(ref byte[]? buf, ref int len, ReadOnlySpan<byte> raw)
    {
        if (buf is null || buf.Length < raw.Length) buf = new byte[Math.Max(32, raw.Length)];
        raw.CopyTo(buf);
        len = raw.Length;
    }
}

/// <summary>Collects every value found at one normalised path, with occurrence counts.</summary>
public sealed class ValueCollector : SchemaWalker
{
    public const int MaxDistinctValues = 200_000;
    private const int MaxTextLength = 500;

    private readonly PathStat _target;
    private readonly char[] _buf = new char[MaxTextLength + 1];
    private readonly Dictionary<string, long> _counts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long>.AlternateLookup<ReadOnlySpan<char>> _lookup;

    private ValueCollector(PathStat root, PathStat target) : base(root, create: false)
    {
        _target = target;
        _lookup = _counts.GetAlternateLookup<ReadOnlySpan<char>>();
    }

    public long Total { get; private set; }
    public long NotRecorded { get; private set; }
    public bool Capped { get; private set; }

    public static ValueCollector Collect(JsonSource src, SchemaResult schema, PathStat target, CancellationToken ct)
    {
        var c = new ValueCollector(schema.Root, target);
        JsonScanner.Scan(JsonSource.Raw(src.Root), src.ReaderOptions, c, new PathTracker(), ct);
        return c;
    }

    /// <summary>Values sorted by descending count, then alphabetically.</summary>
    public List<KeyValuePair<string, long>> Results()
    {
        var list = new List<KeyValuePair<string, long>>(_counts);
        list.Sort((a, b) =>
        {
            int c = b.Value.CompareTo(a.Value);
            return c != 0 ? c : string.Compare(a.Key, b.Key, StringComparison.OrdinalIgnoreCase);
        });
        return list;
    }

    protected override bool Visit(PathStat node, ref Utf8JsonReader r, PathTracker t)
    {
        if (!ReferenceEquals(node, _target)) return true;
        Total++;

        Span<char> buf = _buf;
        ReadOnlySpan<char> text;
        switch (r.TokenType)
        {
            case JsonTokenType.String:
                var raw = r.ValueSpan;
                if (raw.Length <= MaxTextLength)
                {
                    int c = r.CopyString(buf);
                    text = buf[..c];
                }
                else
                {
                    int c = Encoding.UTF8.GetChars(raw[..MaxTextLength], buf);
                    buf[c - 1] = '…';
                    text = buf[..c];
                }
                break;
            case JsonTokenType.Number:
                text = buf[..Encoding.UTF8.GetChars(r.ValueSpan[..Math.Min(r.ValueSpan.Length, MaxTextLength)], buf)];
                break;
            case JsonTokenType.True: text = "true"; break;
            case JsonTokenType.False: text = "false"; break;
            case JsonTokenType.Null: text = "null"; break;
            case JsonTokenType.StartObject: text = "{object}"; break;
            default: text = "[array]"; break;
        }

        if (_lookup.TryGetValue(text, out long n)) _lookup[text] = n + 1;
        else if (_counts.Count < MaxDistinctValues) _lookup[text] = 1;
        else { Capped = true; NotRecorded++; }
        return true;
    }
}
