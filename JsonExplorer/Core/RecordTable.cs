using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace JsonExplorer.Core;

public readonly record struct Step(string? Name, int Index);

public sealed class Column
{
    public Column(string header, Step[] steps, bool isKey = false, bool isValue = false)
    {
        Header = header;
        Steps = steps;
        IsKey = isKey;
        IsValue = isValue;
    }

    public string Header { get; }
    public Step[] Steps { get; }
    public bool IsKey { get; }
    public bool IsValue { get; }
}

/// <summary>
/// Presents an array (or object) of records as a table. Nested objects can be flattened into dotted columns.
/// Rows are kept as <see cref="JsonElement"/> references, so the table costs ~16 bytes per row.
/// </summary>
public sealed class RecordTable
{
    public const int MaxColumns = 300;
    public const int MaxFlattenDepth = 3;
    private const int MaxSampleRows = 5000;

    private readonly JsonReaderOptions _ro;
    [ThreadStatic] private static char[]? t_buf;

    private RecordTable(JsonElement[] rows, string[]? keys, Column[] cols, bool capped, JsonReaderOptions ro)
    {
        Rows = rows;
        RowKeys = keys;
        Columns = cols;
        ColumnsCapped = capped;
        _ro = ro;
    }

    public JsonElement[] Rows { get; }
    public string[]? RowKeys { get; }
    public Column[] Columns { get; }
    public bool ColumnsCapped { get; }

    // ───────────────────────────── building ─────────────────────────────

    public static RecordTable Build(JsonElement source, bool flatten, JsonReaderOptions ro, CancellationToken ct)
    {
        JsonElement[] rows;
        string[]? keys = null;
        switch (source.ValueKind)
        {
            case JsonValueKind.Array:
                rows = new JsonElement[source.GetArrayLength()];
                int i = 0;
                foreach (var e in source.EnumerateArray())
                {
                    rows[i++] = e;
                    if ((i & 0xFFFF) == 0) ct.ThrowIfCancellationRequested();
                }
                break;
            case JsonValueKind.Object:
                rows = new JsonElement[source.GetPropertyCount()];
                keys = new string[rows.Length];
                int k = 0;
                foreach (var p in source.EnumerateObject())
                {
                    rows[k] = p.Value;
                    keys[k++] = p.Name;
                    if ((k & 0xFFFF) == 0) ct.ThrowIfCancellationRequested();
                }
                break;
            default:
                rows = new[] { source };
                break;
        }

        var cols = new List<Column>();
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        var st = new DiscoverState();
        if (keys is not null) cols.Add(new Column("Key", Array.Empty<Step>(), isKey: true));

        int stride = Math.Max(1, rows.Length / MaxSampleRows);
        for (int r = 0; r < rows.Length && !st.Capped; r += stride)
        {
            Discover(rows[r], flatten, cols, index, st);
            if ((r & 0x3FF) == 0) ct.ThrowIfCancellationRequested();
        }
        if (!st.Capped && rows.Length > 1 && (rows.Length - 1) % stride != 0)
            Discover(rows[^1], flatten, cols, index, st);

        if (cols.Count == 0) cols.Add(new Column("(value)", Array.Empty<Step>(), isValue: true));
        return new RecordTable(rows, keys, cols.ToArray(), st.Capped, ro);
    }

    private sealed class DiscoverState { public bool Capped; }

    private static void Discover(JsonElement row, bool flatten, List<Column> cols, Dictionary<string, int> index, DiscoverState st)
    {
        var steps = new List<Step>();
        switch (row.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var p in row.EnumerateObject())
                {
                    steps.Add(new Step(p.Name, 0));
                    AddLeaf(p.Value, 1);
                    steps.RemoveAt(steps.Count - 1);
                    if (st.Capped) return;
                }
                break;
            case JsonValueKind.Array when flatten:
            {
                int n = Math.Min(row.GetArrayLength(), MaxColumns);
                for (int i = 0; i < n && !st.Capped; i++)
                {
                    steps.Add(new Step(null, i));
                    AddLeaf(row[i], MaxFlattenDepth);
                    steps.RemoveAt(steps.Count - 1);
                }
                break;
            }
            default:
                AddColumn(Array.Empty<Step>(), isValue: true);
                break;
        }

        void AddLeaf(JsonElement v, int depth)
        {
            if (flatten && v.ValueKind == JsonValueKind.Object && depth < MaxFlattenDepth && v.GetPropertyCount() > 0)
            {
                foreach (var p in v.EnumerateObject())
                {
                    steps.Add(new Step(p.Name, 0));
                    AddLeaf(p.Value, depth + 1);
                    steps.RemoveAt(steps.Count - 1);
                    if (st.Capped) return;
                }
                return;
            }
            AddColumn(steps.ToArray(), isValue: false);
        }

        void AddColumn(Step[] colSteps, bool isValue)
        {
            var sb = new StringBuilder();
            foreach (var s in colSteps)
            {
                if (s.Name is not null) { if (sb.Length > 0) sb.Append('.'); sb.Append(s.Name); }
                else sb.Append('[').Append(s.Index).Append(']');
            }
            string header = isValue ? "(value)" : sb.ToString();
            string key = (isValue ? "v" : "c") + header;
            if (index.ContainsKey(key)) return;
            if (cols.Count >= MaxColumns) { st.Capped = true; return; }
            index[key] = cols.Count;
            cols.Add(new Column(header, colSteps, isValue: isValue));
        }
    }

    // ───────────────────────────── cells ─────────────────────────────

    public bool TryGetCell(int row, int col, out JsonElement value)
    {
        var c = Columns[col];
        var cur = Rows[row];
        if (c.IsValue) { value = cur; return true; }
        if (c.IsKey) { value = default; return false; }
        foreach (var s in c.Steps)
        {
            if (s.Name is not null)
            {
                if (cur.ValueKind != JsonValueKind.Object || !cur.TryGetProperty(s.Name, out cur)) { value = default; return false; }
            }
            else
            {
                if (cur.ValueKind != JsonValueKind.Array || s.Index >= cur.GetArrayLength()) { value = default; return false; }
                cur = cur[s.Index];
            }
        }
        value = cur;
        return true;
    }

    public string CellText(int row, int col)
    {
        if (Columns[col].IsKey) return RowKeys![row];
        if (!TryGetCell(row, col, out var e)) return "";
        return Display(e);
    }

    public static string Display(JsonElement e)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.String:
            {
                string s = e.GetString() ?? "";
                if (s.Length > 500) s = s[..500] + "\u2026";
                return Singleline(s);
            }
            case JsonValueKind.Number: return e.GetRawText();
            case JsonValueKind.True: return "true";
            case JsonValueKind.False: return "false";
            case JsonValueKind.Null: return "null";
            case JsonValueKind.Object: { int n = e.GetPropertyCount(); return n == 1 ? "{1 key}" : $"{{{n} keys}}"; }
            case JsonValueKind.Array: { int n = e.GetArrayLength(); return n == 1 ? "[1 item]" : $"[{n} items]"; }
            default: return "";
        }
    }

    public static string Singleline(string s)
    {
        if (s.AsSpan().IndexOfAny('\r', '\n', '\t') < 0) return s;
        return s.Replace("\r\n", "\\n").Replace("\n", "\\n").Replace("\r", "\\r").Replace("\t", "\\t");
    }

    /// <summary>Text used for CSV / TSV export: full strings, raw numbers, containers as compact JSON.</summary>
    public string CellExportText(int row, int col)
    {
        if (Columns[col].IsKey) return RowKeys![row];
        if (!TryGetCell(row, col, out var e)) return "";
        return e.ValueKind switch
        {
            JsonValueKind.String => e.GetString() ?? "",
            JsonValueKind.Number => e.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            JsonValueKind.Null => "",
            _ => Exporter.ToJsonText(e, indented: false, sortKeys: false, maxBytes: int.MaxValue, out _),
        };
    }

    // ───────────────────────────── sorting ─────────────────────────────

    private readonly struct SortKey
    {
        public readonly byte Rank;
        public readonly double Num;
        public readonly string? Str;
        public SortKey(byte rank, double num, string? str) { Rank = rank; Num = num; Str = str; }
    }

    private SortKey KeyOf(int row, int col)
    {
        if (Columns[col].IsKey) return new SortKey(4, 0, RowKeys![row]);
        if (!TryGetCell(row, col, out var e)) return new SortKey(0, 0, null);
        switch (e.ValueKind)
        {
            case JsonValueKind.Null: return new SortKey(1, 0, null);
            case JsonValueKind.False: return new SortKey(2, 0, null);
            case JsonValueKind.True: return new SortKey(2, 1, null);
            case JsonValueKind.Number: return new SortKey(3, e.TryGetDouble(out var d) ? d : double.PositiveInfinity, null);
            case JsonValueKind.String: return new SortKey(4, 0, e.GetString() ?? "");
            case JsonValueKind.Array: return new SortKey(5, e.GetArrayLength(), null);
            default: return new SortKey(6, e.GetPropertyCount(), null);
        }
    }

    /// <summary>Returns <paramref name="rows"/> ordered by a column (stable; values grouped by type).</summary>
    public int[] Sort(int[] rows, int col, bool descending, CancellationToken ct)
    {
        var keys = new SortKey[rows.Length];
        for (int i = 0; i < rows.Length; i++)
        {
            keys[i] = KeyOf(rows[i], col);
            if ((i & 0x3FFF) == 0) ct.ThrowIfCancellationRequested();
        }
        var order = new int[rows.Length];
        for (int i = 0; i < order.Length; i++) order[i] = i;

        int sign = descending ? -1 : 1;
        Array.Sort(order, (a, b) =>
        {
            ref readonly var x = ref keys[a];
            ref readonly var y = ref keys[b];
            int c = x.Rank.CompareTo(y.Rank);
            if (c == 0)
            {
                c = x.Rank is 4
                    ? CompareText(x.Str!, y.Str!)
                    : x.Num.CompareTo(y.Num);
            }
            return c != 0 ? c * sign : a.CompareTo(b);
        });

        var result = new int[rows.Length];
        for (int i = 0; i < result.Length; i++) result[i] = rows[order[i]];
        return result;
    }

    private static int CompareText(string a, string b)
    {
        int c = string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
        return c != 0 ? c : string.CompareOrdinal(a, b);
    }

    // ───────────────────────────── filtering ─────────────────────────────

    /// <summary>Rows whose values (in one column, or in any column when col &lt; 0) match.</summary>
    public int[] Filter(TextMatcher m, int col, CancellationToken ct)
    {
        var list = new List<int>();
        for (int r = 0; r < Rows.Length; r++)
        {
            bool hit;
            if (col < 0)
            {
                hit = RowKeys is not null && m.IsMatch(RowKeys[r]) || AnyValueMatches(Rows[r], m);
            }
            else if (Columns[col].IsKey) hit = m.IsMatch(RowKeys![r]);
            else hit = TryGetCell(r, col, out var e) && AnyValueMatches(e, m);
            if (hit) list.Add(r);
            if ((r & 0x3FFF) == 0) ct.ThrowIfCancellationRequested();
        }
        return list.ToArray();
    }

    private bool AnyValueMatches(JsonElement e, TextMatcher m)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.True: return m.IsMatch("true");
            case JsonValueKind.False: return m.IsMatch("false");
            case JsonValueKind.Null: return m.IsMatch("null");
        }
        var raw = JsonMarshal.GetRawUtf8Value(e);
        var r = new Utf8JsonReader(raw, true, new JsonReaderState(_ro));
        while (r.Read())
        {
            switch (r.TokenType)
            {
                case JsonTokenType.String:
                case JsonTokenType.Number:
                {
                    var vs = r.ValueSpan;
                    var buf = t_buf;
                    if (buf is null || buf.Length < vs.Length) t_buf = buf = new char[Math.Max(vs.Length, 1024)];
                    int n = r.TokenType == JsonTokenType.String ? r.CopyString(buf) : Encoding.UTF8.GetChars(vs, buf);
                    if (m.IsMatch(buf.AsSpan(0, n))) return true;
                    break;
                }
                case JsonTokenType.True: if (m.IsMatch("true")) return true; break;
                case JsonTokenType.False: if (m.IsMatch("false")) return true; break;
                case JsonTokenType.Null: if (m.IsMatch("null")) return true; break;
            }
        }
        return false;
    }

    /// <summary>Finds the most useful array to show as a table when a document is opened.</summary>
    public static (JsonElement Element, Seg[] Path) FindDefaultSource(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Array) return (root, Array.Empty<Seg>());
        if (root.ValueKind != JsonValueKind.Object) return (root, Array.Empty<Seg>());

        // Prefer the largest array of objects/arrays among the first two levels.
        JsonElement best = root;
        Seg[] bestPath = Array.Empty<Seg>();
        long bestScore = -1;
        int i = 0;
        foreach (var p in root.EnumerateObject())
        {
            Consider(p.Value, new[] { new Seg(i, p.Name) });
            if (p.Value.ValueKind == JsonValueKind.Object)
            {
                int j = 0;
                foreach (var q in p.Value.EnumerateObject())
                {
                    Consider(q.Value, new[] { new Seg(i, p.Name), new Seg(j, q.Name) });
                    if (++j > 200) break;
                }
            }
            if (++i > 200) break;
        }
        return (best, bestPath);

        void Consider(JsonElement v, Seg[] path)
        {
            if (v.ValueKind != JsonValueKind.Array) return;
            int len = v.GetArrayLength();
            if (len == 0) return;
            var first = v[0].ValueKind;
            long score = len * (first is JsonValueKind.Object or JsonValueKind.Array ? 1000L : 1L);
            if (score > bestScore) { bestScore = score; best = v; bestPath = path; }
        }
    }
}
