using System.Text;
using System.Text.Json;
using System.Text.Unicode;

namespace JsonExplorer.Core;

/// <summary>
/// Loads any flavour of JSON: strict, JSONC, JSON5, JSON Lines / NDJSON, concatenated values, JSON text sequences,
/// anti-hijacking prefixes, JSONP wrappers, and UTF-8 / UTF-16 / UTF-32 / legacy ANSI encodings.
/// Everything is normalised into one <see cref="JsonDocument"/> (multi-record inputs become one array).
/// </summary>
public static class JsonLoader
{
    public const long MaxBytes = 2_000_000_000;
    public const int MaxDepth = 1024;

    private static readonly JsonDocumentOptions Strict = new() { MaxDepth = MaxDepth };

    private static readonly JsonDocumentOptions Lenient = new()
    {
        MaxDepth = MaxDepth,
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private static JsonReaderOptions ReaderOpts(bool lenient, bool multi = false) => new()
    {
        MaxDepth = MaxDepth,
        CommentHandling = lenient ? JsonCommentHandling.Skip : JsonCommentHandling.Disallow,
        AllowTrailingCommas = lenient,
        AllowMultipleValues = multi,
    };

    public static Task<JsonSource> LoadFileAsync(string path, IProgress<string>? progress, CancellationToken ct)
        => Task.Run(() => LoadFile(path, progress, ct), ct);

    public static JsonSource LoadFile(string path, IProgress<string>? progress, CancellationToken ct)
    {
        var fi = new FileInfo(path);
        if (!fi.Exists) throw new FileNotFoundException("The file does not exist.", path);
        if (fi.Length == 0) throw new InvalidDataException("The file is empty.");
        if (fi.Length > MaxBytes)
            throw new NotSupportedException($"The file is {fi.Length / 1048576:N0} MB. Files larger than about 1.9 GB are not supported.");

        progress?.Report("Reading file…");
        var bytes = new byte[fi.Length];
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                   1 << 16, FileOptions.SequentialScan))
        {
            int done = 0;
            while (done < bytes.Length)
            {
                ct.ThrowIfCancellationRequested();
                int n = fs.Read(bytes, done, Math.Min(4 << 20, bytes.Length - done));
                if (n <= 0) break;
                done += n;
            }
            if (done < bytes.Length) Array.Resize(ref bytes, done);
        }
        return Load(fi.Name, path, bytes, progress, ct);
    }

    public static JsonSource LoadText(string name, string text, CancellationToken ct = default)
        => Load(name, null, Encoding.UTF8.GetBytes(text), null, ct);

    public static JsonSource Load(string name, string? filePath, byte[] bytes, IProgress<string>? progress, CancellationToken ct)
    {
        if (bytes.Length == 0 || IsAllWhitespace(bytes)) throw new InvalidDataException("The file is empty.");
        long fileSize = bytes.Length;
        var notes = new List<string>();

        progress?.Report("Detecting encoding…");
        var (buf, off, len, encName) = DecodeToUtf8(bytes, notes);
        StripWrappers(buf, ref off, ref len, notes);

        progress?.Report("Parsing…");
        JsonException? strictErr = null, lenientErr = null;

        var mem = new ReadOnlyMemory<byte>(buf, off, len);
        try
        {
            var doc = JsonDocument.Parse(mem, Strict);
            return new JsonSource(name, filePath, fileSize, JsonFormat.Json, encName, doc, ReaderOpts(false), notes, 0);
        }
        catch (JsonException ex) { strictErr = ex; }
        ct.ThrowIfCancellationRequested();

        try
        {
            var doc = JsonDocument.Parse(mem, Lenient);
            notes.Add("Contains comments and/or trailing commas (accepted).");
            return new JsonSource(name, filePath, fileSize, JsonFormat.JsonWithComments, encName, doc, ReaderOpts(true), notes, 0);
        }
        catch (JsonException ex) { lenientErr = ex; }
        ct.ThrowIfCancellationRequested();

        // Several top-level values: NDJSON, concatenated objects, JSON text sequences (RFC 7464).
        progress?.Report("Looking for multiple records…");
        var seq = buf.AsSpan(off, len);
        if (seq.IndexOf((byte)0x1E) >= 0)
        {
            for (int i = 0; i < seq.Length; i++) if (seq[i] == 0x1E) seq[i] = (byte)' ';
            notes.Add("JSON text sequence separators (RS) were treated as whitespace.");
        }

        var records = ScanRecords(buf, off, len, ct, out bool oneLineEach);
        if (records is { Count: > 1 })
        {
            var (wb, wo, wl) = WrapRecords(buf, off, len, records);
            var doc = JsonDocument.Parse(new ReadOnlyMemory<byte>(wb, wo, wl), Lenient);
            var fmt = oneLineEach ? JsonFormat.JsonLines : JsonFormat.ConcatenatedJson;
            notes.Add($"{records.Count:N0} top-level records were wrapped into one array.");
            return new JsonSource(name, filePath, fileSize, fmt, encName, doc, ReaderOpts(true), notes, records.Count);
        }
        ct.ThrowIfCancellationRequested();

        // JSON5
        progress?.Report("Trying JSON5…");
        string text = Encoding.UTF8.GetString(buf, off, len);
        if (Json5Normalizer.TryNormalize(text, out string normalized, out int specials))
        {
            try
            {
                var doc = JsonDocument.Parse(Encoding.UTF8.GetBytes(normalized), Lenient);
                if (specials > 0) notes.Add($"{specials:N0} NaN/Infinity value(s) were converted to strings.");
                notes.Add("JSON5 syntax was normalised to standard JSON.");
                return new JsonSource(name, filePath, fileSize, JsonFormat.Json5, encName, doc, ReaderOpts(true), notes, 0);
            }
            catch (JsonException) { /* fall through */ }
        }
        ct.ThrowIfCancellationRequested();

        // Damaged NDJSON: keep the valid lines.
        progress?.Report("Recovering valid lines…");
        var recovered = RecoverLines(buf, off, len, ct, out int skipped, out string firstBad);
        if (recovered is { Count: >= 2 } && recovered.Count >= skipped)
        {
            var (wb, wo, wl) = WrapRecordsCopy(buf, off, recovered);
            var doc = JsonDocument.Parse(new ReadOnlyMemory<byte>(wb, wo, wl), Lenient);
            notes.Add($"{skipped:N0} invalid line(s) were skipped (first: {firstBad}).");
            notes.Add($"{recovered.Count:N0} valid records were wrapped into one array.");
            return new JsonSource(name, filePath, fileSize, JsonFormat.JsonLines, encName, doc, ReaderOpts(true), notes, recovered.Count);
        }

        var err = lenientErr ?? strictErr!;
        throw new InvalidDataException(
            $"Invalid JSON at line {err.LineNumber + 1}, column {err.BytePositionInLine + 1}: {FirstSentence(err.Message)}", err);
    }

    private static string FirstSentence(string m)
    {
        int i = m.IndexOf(" Path:", StringComparison.Ordinal);
        if (i > 0) m = m[..i];
        return m.Trim();
    }

    private static bool IsAllWhitespace(byte[] b)
    {
        foreach (byte x in b)
            if (x is not (0x20 or 0x09 or 0x0A or 0x0D or 0xEF or 0xBB or 0xBF or 0x00 or 0xFE or 0xFF)) return false;
        return true;
    }

    // ───────────────────────────── encoding ─────────────────────────────

    private static (byte[] Buf, int Off, int Len, string Enc) DecodeToUtf8(byte[] b, List<string> notes)
    {
        var s = b.AsSpan();
        Encoding? enc = null;
        int skip = 0;
        string label = "UTF-8";

        if (s.Length >= 3 && s[0] == 0xEF && s[1] == 0xBB && s[2] == 0xBF)
            return (b, 3, b.Length - 3, "UTF-8 (BOM)");
        if (s.Length >= 4 && s[0] == 0xFF && s[1] == 0xFE && s[2] == 0 && s[3] == 0) { enc = new UTF32Encoding(false, false); skip = 4; label = "UTF-32 LE (BOM)"; }
        else if (s.Length >= 4 && s[0] == 0 && s[1] == 0 && s[2] == 0xFE && s[3] == 0xFF) { enc = new UTF32Encoding(true, false); skip = 4; label = "UTF-32 BE (BOM)"; }
        else if (s.Length >= 2 && s[0] == 0xFF && s[1] == 0xFE) { enc = new UnicodeEncoding(false, false); skip = 2; label = "UTF-16 LE (BOM)"; }
        else if (s.Length >= 2 && s[0] == 0xFE && s[1] == 0xFF) { enc = new UnicodeEncoding(true, false); skip = 2; label = "UTF-16 BE (BOM)"; }
        else if (s.Length >= 4)
        {
            if (s[0] != 0 && s[1] == 0 && s[2] == 0 && s[3] == 0) { enc = new UTF32Encoding(false, false); label = "UTF-32 LE"; }
            else if (s[0] == 0 && s[1] == 0 && s[2] == 0 && s[3] != 0) { enc = new UTF32Encoding(true, false); label = "UTF-32 BE"; }
            else if (s[0] != 0 && s[1] == 0 && s[2] != 0 && s[3] == 0) { enc = new UnicodeEncoding(false, false); label = "UTF-16 LE"; }
            else if (s[0] == 0 && s[1] != 0 && s[2] == 0 && s[3] != 0) { enc = new UnicodeEncoding(true, false); label = "UTF-16 BE"; }
        }

        if (enc is null)
        {
            if (Utf8.IsValid(s)) return (b, 0, b.Length, "UTF-8");
            try
            {
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                enc = Encoding.GetEncoding(1252);
                label = "Windows-1252";
            }
            catch
            {
                enc = Encoding.Latin1;
                label = "ISO-8859-1";
            }
            notes.Add($"The file is not valid UTF-8; it was decoded as {label}.");
        }
        else notes.Add($"Transcoded from {label} to UTF-8 in memory.");

        var u8 = Encoding.UTF8.GetBytes(enc.GetString(b, skip, b.Length - skip));
        return (u8, 0, u8.Length, label);
    }

    // ───────────────────── anti-hijacking prefix / JSONP ─────────────────────

    private static void StripWrappers(byte[] buf, ref int off, ref int len, List<string> notes)
    {
        var s = buf.AsSpan(off, len);
        int i = 0;
        while (i < s.Length && s[i] is 0x20 or 0x09 or 0x0A or 0x0D) i++;
        if (i >= s.Length) return;

        if (s[i..].StartsWith(")]}'"u8))
        {
            i += 4;
            if (i < s.Length && s[i] == (byte)',') i++;
            off += i; len -= i;
            notes.Add("Anti-hijacking prefix )]}' was removed.");
            return;
        }

        int j = i;
        if (s[j..].StartsWith("/**/"u8)) j += 4;
        while (j < s.Length && s[j] is 0x20 or 0x09 or 0x0A or 0x0D) j++;
        if (j >= s.Length) return;
        byte c0 = s[j];
        if (!(char.IsAsciiLetter((char)c0) || c0 == '_' || c0 == '$')) return;

        int k = j;
        while (k < s.Length && (char.IsAsciiLetterOrDigit((char)s[k]) || s[k] is (byte)'_' or (byte)'$' or (byte)'.')) k++;
        int nameEnd = k;
        while (k < s.Length && s[k] is 0x20 or 0x09) k++;
        if (k >= s.Length || s[k] != (byte)'(') return;

        int end = s.Length;
        while (end > k && s[end - 1] is 0x20 or 0x09 or 0x0A or 0x0D or (byte)';') end--;
        if (end - 1 <= k || s[end - 1] != (byte)')') return;

        string fn = Encoding.ASCII.GetString(s.Slice(j, nameEnd - j));
        off += k + 1; len = end - 1 - (k + 1);
        notes.Add($"JSONP wrapper {fn}(…) was removed.");
    }

    // ───────────────────────── multiple top-level values ─────────────────────────

    private static List<(int Start, int End)>? ScanRecords(byte[] buf, int off, int len, CancellationToken ct, out bool oneLineEach)
    {
        oneLineEach = false;
        var span = buf.AsSpan(off, len);
        var list = new List<(int, int)>();
        bool single = true;
        try
        {
            var r = new Utf8JsonReader(span, true, new JsonReaderState(ReaderOpts(true, multi: true)));
            int prevEnd = -1;
            while (r.Read())
            {
                int start = (int)r.TokenStartIndex;
                if (r.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray) r.Skip();
                int end = (int)r.BytesConsumed;
                if (span.Slice(start, end - start).IndexOf((byte)'\n') >= 0) single = false;
                if (prevEnd >= 0 && span.Slice(prevEnd, start - prevEnd).IndexOf((byte)'\n') < 0) single = false;
                prevEnd = end;
                list.Add((start, end));
                if ((list.Count & 0x3FFF) == 0) ct.ThrowIfCancellationRequested();
            }
        }
        catch (JsonException) { return null; }
        if (list.Count == 0) return null;
        oneLineEach = single;
        return list;
    }

    private static bool IsPlainGap(ReadOnlySpan<byte> g)
    {
        if (g.IsEmpty) return false;
        foreach (byte b in g) if (b is not (0x20 or 0x09 or 0x0A or 0x0D)) return false;
        return true;
    }

    /// <summary>Wraps records into "[a,b,c]", in place when the gaps allow it (no second copy of the data).</summary>
    private static (byte[] Buf, int Off, int Len) WrapRecords(byte[] buf, int off, int len, List<(int Start, int End)> recs)
    {
        int first = recs[0].Start, last = recs[^1].End;
        var span = buf.AsSpan(off, len);
        bool inPlace = first >= 1 && len - last >= 1
                       && IsPlainGap(span[..first]) && IsPlainGap(span[last..]);
        for (int i = 0; inPlace && i + 1 < recs.Count; i++)
            inPlace = IsPlainGap(span.Slice(recs[i].End, recs[i + 1].Start - recs[i].End));

        if (!inPlace) return WrapRecordsCopy(buf, off, recs);

        for (int i = 0; i + 1 < recs.Count; i++) span[recs[i].End] = (byte)',';
        span[first - 1] = (byte)'[';
        span[last] = (byte)']';
        return (buf, off + first - 1, last - first + 2);
    }

    private static (byte[] Buf, int Off, int Len) WrapRecordsCopy(byte[] buf, int off, List<(int Start, int End)> recs)
    {
        long total = 2 + recs.Count - 1;
        foreach (var (s, e) in recs) total += e - s;
        if (total > Array.MaxLength) throw new NotSupportedException("The combined records are too large to load.");
        var dst = new byte[total];
        int p = 0;
        dst[p++] = (byte)'[';
        for (int i = 0; i < recs.Count; i++)
        {
            if (i > 0) dst[p++] = (byte)',';
            var (s, e) = recs[i];
            Buffer.BlockCopy(buf, off + s, dst, p, e - s);
            p += e - s;
        }
        dst[p++] = (byte)']';
        return (dst, 0, p);
    }

    private static List<(int Start, int End)>? RecoverLines(byte[] buf, int off, int len, CancellationToken ct,
        out int skipped, out string firstBad)
    {
        skipped = 0;
        firstBad = "";
        var span = buf.AsSpan(off, len);
        var list = new List<(int, int)>();
        int pos = 0, lineNo = 0;
        while (pos < span.Length)
        {
            int nl = span[pos..].IndexOf((byte)'\n');
            int end = nl < 0 ? span.Length : pos + nl;
            int s = pos, e = end;
            while (s < e && span[s] is 0x20 or 0x09 or 0x0D) s++;
            while (e > s && span[e - 1] is 0x20 or 0x09 or 0x0D) e--;
            lineNo++;
            if (e > s)
            {
                bool ok = true;
                try
                {
                    var r = new Utf8JsonReader(span[s..e], true, new JsonReaderState(ReaderOpts(true)));
                    while (r.Read()) { }
                }
                catch (JsonException) { ok = false; }
                if (ok) list.Add((s, e));
                else { skipped++; if (firstBad.Length == 0) firstBad = "line " + lineNo; }
            }
            pos = end + 1;
            if ((lineNo & 0x3FFF) == 0) ct.ThrowIfCancellationRequested();
        }
        return list.Count == 0 ? null : list;
    }
}
