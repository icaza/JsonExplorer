using System.Text;
using System.Text.Json;

namespace JsonExplorer.Core;

/// <summary>
/// Tracks the path of the token being read by a <see cref="Utf8JsonReader"/> without allocating per token.
/// </summary>
public sealed class PathTracker
{
    private struct Frame
    {
        public bool IsArray;
        public int Count;
        public int Ordinal;
        public byte[]? Name;
        public int NameLen;
        public string? NameStr;
    }

    private Frame[] _f = new Frame[64];
    private int _d;

    /// <summary>Number of enclosing containers.</summary>
    public int Depth => _d;

    public bool InArray => _d > 0 && _f[_d - 1].IsArray;

    /// <summary>Number of children seen so far in the innermost container.</summary>
    public int Count => _d > 0 ? _f[_d - 1].Count : 0;

    public void Reset() => _d = 0;

    internal void Push(bool isArray)
    {
        if (_d == _f.Length) Array.Resize(ref _f, _d * 2);
        ref var f = ref _f[_d++];
        f.IsArray = isArray;
        f.Count = 0;
        f.Ordinal = -1;
        f.NameLen = 0;
        f.NameStr = null;
    }

    internal void Pop() => _d--;

    internal void BeforeValue()
    {
        if (_d > 0 && _f[_d - 1].IsArray)
        {
            ref var f = ref _f[_d - 1];
            f.Ordinal = f.Count++;
        }
    }

    internal void SetName(ref Utf8JsonReader r)
    {
        ref var f = ref _f[_d - 1];
        f.Ordinal = f.Count++;
        if (r.ValueIsEscaped)
        {
            f.NameStr = r.GetString();
            f.NameLen = 0;
        }
        else
        {
            var s = r.ValueSpan;
            if (f.Name is null || f.Name.Length < s.Length) f.Name = new byte[Math.Max(16, s.Length)];
            s.CopyTo(f.Name);
            f.NameLen = s.Length;
            f.NameStr = null;
        }
    }

    /// <summary>The name of the property currently being read in the innermost object.</summary>
    public string CurrentName()
    {
        ref var f = ref _f[_d - 1];
        return f.NameStr ?? Encoding.UTF8.GetString(f.Name!, 0, f.NameLen);
    }

    /// <summary>Path of the token being visited (all enclosing containers).</summary>
    public Seg[] ToSegs() => ToSegs(_d);

    public Seg[] ToSegs(int count)
    {
        var a = new Seg[count];
        for (int i = 0; i < count; i++)
        {
            ref var f = ref _f[i];
            a[i] = f.IsArray ? new Seg(f.Ordinal, null) : new Seg(f.Ordinal, f.NameStr ?? Encoding.UTF8.GetString(f.Name!, 0, f.NameLen));
        }
        return a;
    }
}

public interface IScanVisitor
{
    /// <summary>A property name was read. Return false to stop scanning.</summary>
    bool OnProperty(ref Utf8JsonReader r, PathTracker path);

    /// <summary>A value was read (scalar, or the start of an object/array). Return false to stop scanning.</summary>
    bool OnValue(ref Utf8JsonReader r, PathTracker path);

    /// <summary>An object/array is about to be closed; path.Count is its number of children.</summary>
    void OnEnd(ref Utf8JsonReader r, PathTracker path);
}

public static class JsonScanner
{
    public static void Scan(ReadOnlySpan<byte> data, JsonReaderOptions options, IScanVisitor v, PathTracker t, CancellationToken ct)
    {
        t.Reset();
        var r = new Utf8JsonReader(data, true, new JsonReaderState(options));
        int n = 0;
        while (r.Read())
        {
            switch (r.TokenType)
            {
                case JsonTokenType.PropertyName:
                    t.SetName(ref r);
                    if (!v.OnProperty(ref r, t)) return;
                    break;
                case JsonTokenType.StartObject:
                case JsonTokenType.StartArray:
                    t.BeforeValue();
                    if (!v.OnValue(ref r, t)) return;
                    t.Push(r.TokenType == JsonTokenType.StartArray);
                    break;
                case JsonTokenType.EndObject:
                case JsonTokenType.EndArray:
                    v.OnEnd(ref r, t);
                    t.Pop();
                    break;
                case JsonTokenType.Comment:
                    break;
                default:
                    t.BeforeValue();
                    if (!v.OnValue(ref r, t)) return;
                    break;
            }
            if ((++n & 0xFFFF) == 0) ct.ThrowIfCancellationRequested();
        }
    }
}
