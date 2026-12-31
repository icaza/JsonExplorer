using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace JsonExplorer.Core;

/// <summary>Writes JSON (pretty, minified, sorted keys, JSON Lines) and delimited text.</summary>
public static class Exporter
{
    private sealed class LimitReachedException : Exception { }

    /// <summary>An IBufferWriter that stops the writer once a byte budget is spent.</summary>
    private sealed class LimitedWriter(int limit) : IBufferWriter<byte>
    {
        private byte[] _buf = new byte[1024];
        private int _len;
        public int Length => _len;
        public ReadOnlySpan<byte> Written => _buf.AsSpan(0, _len);

        public void Advance(int count)
        {
            _len += count;
            if (_len > limit) throw new LimitReachedException();
        }

        public Memory<byte> GetMemory(int sizeHint = 0)
        {
            Ensure(sizeHint);
            return _buf.AsMemory(_len);
        }

        public Span<byte> GetSpan(int sizeHint = 0)
        {
            Ensure(sizeHint);
            return _buf.AsSpan(_len);
        }

        private void Ensure(int hint)
        {
            int need = Math.Max(hint, 256);
            if (_buf.Length - _len < need)
                Array.Resize(ref _buf, Math.Max(_buf.Length * 2, _len + need));
        }
    }

    public static JsonWriterOptions WriterOptions(bool indented) => new()
    {
        Indented = indented,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        SkipValidation = true,
        MaxDepth = 0,
    };

    public static void WriteElement(Utf8JsonWriter w, JsonElement e, bool sortKeys)
    {
        if (!sortKeys) { e.WriteTo(w); return; }
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                w.WriteStartObject();
                var props = new List<JsonProperty>(e.GetPropertyCount());
                foreach (var p in e.EnumerateObject()) props.Add(p);
                props.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
                foreach (var p in props)
                {
                    w.WritePropertyName(p.Name);
                    WriteElement(w, p.Value, true);
                }
                w.WriteEndObject();
                break;
            case JsonValueKind.Array:
                w.WriteStartArray();
                foreach (var c in e.EnumerateArray()) WriteElement(w, c, true);
                w.WriteEndArray();
                break;
            default:
                e.WriteTo(w);
                break;
        }
    }

    /// <summary>Serialises an element to text; stops after <paramref name="maxBytes"/> (truncated = true).</summary>
    public static string ToJsonText(JsonElement e, bool indented, bool sortKeys, int maxBytes, out bool truncated)
    {
        truncated = false;
        var lw = new LimitedWriter(maxBytes);
        try
        {
            using var w = new Utf8JsonWriter(lw, WriterOptions(indented));
            WriteElement(w, e, sortKeys);
            w.Flush();
        }
        catch (LimitReachedException)
        {
            truncated = true;
        }

        var bytes = lw.Written;
        if (truncated && bytes.Length > maxBytes) bytes = bytes[..maxBytes];
        string s = Encoding.UTF8.GetString(bytes);
        if (truncated) s = s.TrimEnd('�');
        return s;
    }

    public static void WriteJsonFile(JsonElement e, string path, bool indented, bool sortKeys)
    {
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16);
        using var w = new Utf8JsonWriter(fs, WriterOptions(indented));
        WriteElement(w, e, sortKeys);
        w.Flush();
        if (indented) fs.WriteByte((byte)'\n');
    }

    public static void WriteJsonFile(IEnumerable<JsonElement> items, string path, bool indented, bool sortKeys)
    {
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16);
        using var w = new Utf8JsonWriter(fs, WriterOptions(indented));
        w.WriteStartArray();
        foreach (var e in items) WriteElement(w, e, sortKeys);
        w.WriteEndArray();
        w.Flush();
        if (indented) fs.WriteByte((byte)'\n');
    }

    public static void WriteJsonLinesFile(IEnumerable<JsonElement> items, string path, bool sortKeys)
    {
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16);
        using var w = new Utf8JsonWriter(fs, WriterOptions(false));
        foreach (var e in items)
        {
            WriteElement(w, e, sortKeys);
            w.Flush();
            w.Reset(fs);
            fs.WriteByte((byte)'\n');
        }
    }

    // ───────────────────────────── delimited text ─────────────────────────────

    public static string CsvField(string s, char delimiter)
    {
        ReadOnlySpan<char> specials = [delimiter, '"', '\r', '\n'];
        bool quote = s.Length > 0 && (s.AsSpan().IndexOfAny(specials) >= 0 || s[0] == ' ' || s[^1] == ' ');
        if (!quote) return s;
        return "\"" + s.Replace("\"", "\"\"") + "\"";
    }

    public static string TsvField(string s) =>
        s.AsSpan().IndexOfAny('\t', '\r', '\n') < 0 ? s : s.Replace("\t", " ").Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ');

    public static void WriteTable(TextWriter w, RecordTable t, IReadOnlyList<int> rows, char delimiter, bool header,
        bool rowNumber, CancellationToken ct)
    {
        string F(string s) => delimiter == '\t' ? TsvField(s) : CsvField(s, delimiter);
        if (header)
        {
            if (rowNumber) { w.Write("#"); w.Write(delimiter); }
            for (int c = 0; c < t.Columns.Length; c++)
            {
                if (c > 0) w.Write(delimiter);
                w.Write(F(t.Columns[c].Header));
            }
            w.Write("\r\n");
        }
        for (int i = 0; i < rows.Count; i++)
        {
            int r = rows[i];
            if (rowNumber) { w.Write(r + 1); w.Write(delimiter); }
            for (int c = 0; c < t.Columns.Length; c++)
            {
                if (c > 0) w.Write(delimiter);
                w.Write(F(t.CellExportText(r, c)));
            }
            w.Write("\r\n");
            if ((i & 0x3FFF) == 0) ct.ThrowIfCancellationRequested();
        }
    }

    public static void WriteTableFile(string path, RecordTable t, IReadOnlyList<int> rows, char delimiter, bool bom, CancellationToken ct)
    {
        using var sw = new StreamWriter(path, false, new UTF8Encoding(bom), 1 << 16);
        WriteTable(sw, t, rows, delimiter, header: true, rowNumber: false, ct);
    }

    public static void WriteRows(string path, IEnumerable<string[]> rows, char delimiter, bool bom)
    {
        using var sw = new StreamWriter(path, false, new UTF8Encoding(bom), 1 << 16);
        foreach (var row in rows)
        {
            for (int i = 0; i < row.Length; i++)
            {
                if (i > 0) sw.Write(delimiter);
                sw.Write(delimiter == '\t' ? TsvField(row[i]) : CsvField(row[i], delimiter));
            }
            sw.Write("\r\n");
        }
    }
}
