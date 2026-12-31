using System.Text;
using System.Text.Json;

namespace JsonExplorer.Core;

/// <summary>
/// One step of a path inside a JSON document. <see cref="Ordinal"/> is the position of the child inside its
/// parent (array index, or property position, which keeps duplicate keys addressable).
/// </summary>
public readonly record struct Seg(int Ordinal, string? Name)
{
    public bool IsProperty => Name is not null;
}

public static class PathFormat
{
    public static string ToJsonPath(ReadOnlySpan<Seg> path)
    {
        var sb = new StringBuilder("$", 32);
        foreach (var s in path)
        {
            if (s.Name is null) sb.Append('[').Append(s.Ordinal).Append(']');
            else AppendMember(sb, s.Name);
        }
        return sb.ToString();
    }

    public static void AppendMember(StringBuilder sb, string name)
    {
        if (IsIdentifier(name))
        {
            sb.Append('.').Append(name);
            return;
        }
        sb.Append("['");
        foreach (char c in name)
        {
            if (c == '\\' || c == '\'') sb.Append('\\');
            if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
            else sb.Append(c);
        }
        sb.Append("']");
    }

    public static string ToPointer(ReadOnlySpan<Seg> path)
    {
        if (path.IsEmpty) return "";
        var sb = new StringBuilder(32);
        foreach (var s in path)
        {
            sb.Append('/');
            if (s.Name is null) sb.Append(s.Ordinal);
            else sb.Append(s.Name.Replace("~", "~0").Replace("/", "~1"));
        }
        return sb.ToString();
    }

    public static bool IsIdentifier(string name)
    {
        if (name.Length == 0) return false;
        char c0 = name[0];
        if (!(char.IsAsciiLetter(c0) || c0 == '_' || c0 == '$')) return false;
        for (int i = 1; i < name.Length; i++)
        {
            char c = name[i];
            if (!(char.IsAsciiLetterOrDigit(c) || c == '_' || c == '$')) return false;
        }
        return true;
    }

    /// <summary>Follows <paramref name="path"/> from <paramref name="root"/>.</summary>
    public static bool TryResolve(JsonElement root, ReadOnlySpan<Seg> path, out JsonElement result)
    {
        var cur = root;
        foreach (var s in path)
        {
            if (s.Name is not null)
            {
                if (cur.ValueKind != JsonValueKind.Object) { result = default; return false; }
                int i = 0;
                bool found = false;
                foreach (var p in cur.EnumerateObject())
                {
                    if (i++ == s.Ordinal) { cur = p.Value; found = true; break; }
                }
                if (!found) { result = default; return false; }
            }
            else
            {
                if (cur.ValueKind != JsonValueKind.Array || s.Ordinal < 0 || s.Ordinal >= cur.GetArrayLength())
                {
                    result = default;
                    return false;
                }
                cur = cur[s.Ordinal];
            }
        }
        result = cur;
        return true;
    }

    public static Seg[] Concat(Seg[]? prefix, Seg[] tail)
    {
        if (prefix is null || prefix.Length == 0) return tail;
        var r = new Seg[prefix.Length + tail.Length];
        prefix.CopyTo(r, 0);
        tail.CopyTo(r, prefix.Length);
        return r;
    }
}
