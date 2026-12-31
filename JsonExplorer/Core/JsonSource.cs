using System.Runtime.InteropServices;
using System.Text.Json;

namespace JsonExplorer.Core;

public enum JsonFormat
{
    Json,
    JsonWithComments,
    Json5,
    JsonLines,
    ConcatenatedJson,
}

public static class JsonFormatInfo
{
    public static string Describe(JsonFormat f) => f switch
    {
        JsonFormat.Json => "JSON",
        JsonFormat.JsonWithComments => "JSON with comments / trailing commas (JSONC)",
        JsonFormat.Json5 => "JSON5 (normalized)",
        JsonFormat.JsonLines => "JSON Lines (NDJSON)",
        JsonFormat.ConcatenatedJson => "Concatenated JSON values",
        _ => f.ToString(),
    };
}

/// <summary>A loaded, parsed JSON document plus everything we learned about how it was stored.</summary>
public sealed class JsonSource : IDisposable
{
    public JsonSource(string name, string? filePath, long fileSize, JsonFormat format, string encoding,
        JsonDocument document, JsonReaderOptions readerOptions, IReadOnlyList<string> notes, int recordCount)
    {
        Name = name;
        FilePath = filePath;
        FileSize = fileSize;
        Format = format;
        Encoding = encoding;
        Document = document;
        ReaderOptions = readerOptions;
        Notes = notes;
        RecordCount = recordCount;
    }

    public string Name { get; }
    public string? FilePath { get; }
    public long FileSize { get; }
    public JsonFormat Format { get; }
    public string Encoding { get; }
    public JsonDocument Document { get; }
    public JsonReaderOptions ReaderOptions { get; }
    public IReadOnlyList<string> Notes { get; }

    /// <summary>Number of top-level records for JSON Lines / concatenated input, otherwise 0.</summary>
    public int RecordCount { get; }

    public JsonElement Root => Document.RootElement;

    public bool IsWrappedRecords => Format is JsonFormat.JsonLines or JsonFormat.ConcatenatedJson;

    /// <summary>Raw UTF-8 text of an element, without allocating.</summary>
    public static ReadOnlySpan<byte> Raw(JsonElement e) => JsonMarshal.GetRawUtf8Value(e);

    public void Dispose() => Document.Dispose();
}
