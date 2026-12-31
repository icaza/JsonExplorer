using JsonExplorer.Core;
using System.Text.Json;

namespace JsonExplorer.UI;

internal sealed class ChildCache
{
    public JsonElement[]? Items;
    public JsonProperty[]? Props;
}

internal sealed record RangeInfo(ChildCache Cache, int Start, int Count);

internal sealed class PlaceholderNode : TreeNode
{
    public PlaceholderNode() : base("…") { }
}

/// <summary>A tree node that points into the JSON document. Children are created only when the node is expanded.</summary>
internal sealed class JsonTreeNode : TreeNode
{
    public JsonElement Element;
    public int Ordinal = -1;
    public string? Key;
    public RangeInfo? Range;
    public bool Populated;
    public bool IsRoot;
}

internal static class TreeBuilder
{
    public const int PageSize = 500;

    private static readonly Color StringColor = Theme.ValString;
    private static readonly Color NumberColor = Theme.ValNumber;
    private static readonly Color BoolColor = Theme.ValBool;
    private static readonly Color NullColor = Theme.ValNull;

    public static int ChildCount(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Array => e.GetArrayLength(),
        JsonValueKind.Object => e.GetPropertyCount(),
        _ => 0,
    };

    public static JsonTreeNode Create(string? key, int ordinal, JsonElement e, bool isRoot = false)
    {
        var n = new JsonTreeNode { Key = key, Ordinal = ordinal, Element = e, IsRoot = isRoot };
        n.Text = Label(key, ordinal, e, isRoot);
        n.ForeColor = ColorFor(e.ValueKind);
        if (ChildCount(e) > 0) n.Nodes.Add(new PlaceholderNode());
        return n;
    }

    private static Color ColorFor(JsonValueKind k) => k switch
    {
        JsonValueKind.String => StringColor,
        JsonValueKind.Number => NumberColor,
        JsonValueKind.True or JsonValueKind.False => BoolColor,
        JsonValueKind.Null => NullColor,
        _ => Color.Empty,
    };

    public static string Label(string? key, int ordinal, JsonElement e, bool isRoot)
    {
        string name = isRoot ? "$" : key is null ? "[" + ordinal.ToString(System.Globalization.CultureInfo.InvariantCulture) + "]"
            : key.Length == 0 ? "\"\"" : RecordTable.Singleline(key.Length > 200 ? key[..200] + "…" : key);
        switch (e.ValueKind)
        {
            case JsonValueKind.Object: return $"{name}  {{{e.GetPropertyCount():N0}}}";
            case JsonValueKind.Array: return $"{name}  [{e.GetArrayLength():N0}]";
            case JsonValueKind.String:
                {
                    string s = e.GetString() ?? "";
                    if (s.Length > 120) s = s[..120] + "…";
                    return $"{name}: \"{RecordTable.Singleline(s)}\"";
                }
            case JsonValueKind.Number: return name + ": " + e.GetRawText();
            case JsonValueKind.True: return name + ": true";
            case JsonValueKind.False: return name + ": false";
            default: return name + ": null";
        }
    }

    /// <summary>Creates the children of a node (or of a page range) on demand.</summary>
    public static void Populate(JsonTreeNode n)
    {
        if (n.Populated) return;
        var tree = n.TreeView;
        tree?.BeginUpdate();
        try
        {
            n.Nodes.Clear();
            if (n.Range is { } r) AddRange(n, r.Cache, r.Start, r.Count);
            else
            {
                var e = n.Element;
                int count = ChildCount(e);
                if (count <= PageSize) AddDirect(n, e, count);
                else AddRange(n, Materialize(e, count), 0, count);
            }
            n.Populated = true;
        }
        finally { tree?.EndUpdate(); }
    }

    /// <summary>Forgets the children of a large collapsed node so memory stays low.</summary>
    public static void Reset(JsonTreeNode n)
    {
        n.Nodes.Clear();
        n.Nodes.Add(new PlaceholderNode());
        n.Populated = false;
    }

    private static void AddDirect(JsonTreeNode parent, JsonElement e, int count)
    {
        var nodes = new TreeNode[count];
        int i = 0;
        if (e.ValueKind == JsonValueKind.Array)
            foreach (var item in e.EnumerateArray()) { nodes[i] = Create(null, i, item); i++; }
        else
            foreach (var p in e.EnumerateObject()) { nodes[i] = Create(p.Name, i, p.Value); i++; }
        parent.Nodes.AddRange(nodes);
    }

    private static ChildCache Materialize(JsonElement e, int count)
    {
        var c = new ChildCache();
        int i = 0;
        if (e.ValueKind == JsonValueKind.Array)
        {
            c.Items = new JsonElement[count];
            foreach (var item in e.EnumerateArray()) c.Items[i++] = item;
        }
        else
        {
            c.Props = new JsonProperty[count];
            foreach (var p in e.EnumerateObject()) c.Props[i++] = p;
        }
        return c;
    }

    private static void AddRange(JsonTreeNode parent, ChildCache c, int start, int count)
    {
        int end = start + count;
        bool isArray = c.Items is not null;
        if (count <= PageSize)
        {
            var nodes = new TreeNode[count];
            for (int i = start; i < end; i++)
                nodes[i - start] = isArray ? Create(null, i, c.Items![i]) : Create(c.Props![i].Name, i, c.Props[i].Value);
            parent.Nodes.AddRange(nodes);
            return;
        }

        long group = PageSize;
        while (count > group * PageSize) group *= PageSize;
        for (int s = start; s < end; s += (int)group)
        {
            int len = (int)Math.Min(group, end - s);
            var rn = new JsonTreeNode
            {
                Element = parent.Element,
                Range = new RangeInfo(c, s, len),
                ForeColor = NullColor,
                Text = isArray ? $"[{s:N0} … {s + len - 1:N0}]" : $"{{{s:N0} … {s + len - 1:N0}}}",
            };
            rn.Nodes.Add(new PlaceholderNode());
            parent.Nodes.Add(rn);
        }
    }

    public static Seg[] PathOf(TreeNode? node)
    {
        var list = new List<Seg>();
        for (var n = node; n is JsonTreeNode j; n = n.Parent)
        {
            if (j.IsRoot) break;
            if (j.Range is null) list.Add(new Seg(j.Ordinal, j.Key));
        }
        list.Reverse();
        return list.ToArray();
    }

    /// <summary>Finds (creating pages as needed) the node for child <paramref name="ordinal"/> of <paramref name="parent"/>.</summary>
    public static JsonTreeNode? FindChild(JsonTreeNode parent, int ordinal)
    {
        var cur = parent;
        while (true)
        {
            Populate(cur);
            if (cur.Nodes.Count == 0) return null;
            if (cur.Nodes[0] is not JsonTreeNode first) return null;
            if (first.Range is null)
            {
                int idx = ordinal - first.Ordinal;
                if (idx >= 0 && idx < cur.Nodes.Count && cur.Nodes[idx] is JsonTreeNode hit && hit.Ordinal == ordinal) return hit;
                foreach (TreeNode t in cur.Nodes)
                    if (t is JsonTreeNode j && j.Ordinal == ordinal) return j;
                return null;
            }

            JsonTreeNode? next = null;
            foreach (TreeNode t in cur.Nodes)
            {
                if (t is JsonTreeNode j && j.Range is { } r && ordinal >= r.Start && ordinal < r.Start + r.Count) { next = j; break; }
            }
            if (next is null) return null;
            cur = next;
        }
    }

    /// <summary>Selects a document path in the tree, expanding along the way.</summary>
    public static JsonTreeNode? Navigate(JsonTreeNode root, ReadOnlySpan<Seg> path)
    {
        var cur = root;
        foreach (var seg in path)
        {
            var next = FindChild(cur, seg.Ordinal);
            if (next is null) return cur;
            cur = next;
        }
        return cur;
    }

    /// <summary>Expands a subtree, but never more than <paramref name="budget"/> nodes.</summary>
    public static void ExpandLimited(JsonTreeNode n, ref int budget, int maxDepth)
    {
        if (budget <= 0 || maxDepth < 0) return;
        Populate(n);
        n.Expand();
        budget -= n.Nodes.Count;
        foreach (TreeNode c in n.Nodes)
        {
            if (budget <= 0) return;
            if (c is JsonTreeNode j && (j.Range is not null || ChildCount(j.Element) > 0))
                ExpandLimited(j, ref budget, maxDepth - 1);
        }
    }
}
