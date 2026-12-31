using JsonExplorer.Core;
using System.Text;
using System.Text.Json;

namespace JsonExplorer.UI;

internal sealed partial class MainForm
{
    private JsonTreeNode? _treeRoot;


    // ───────────────────────────── lifecycle ─────────────────────────────

    private void LoadTree(JsonSource src)
    {
        _tree.BeginUpdate();
        try
        {
            _tree.Nodes.Clear();
            _treeRoot = TreeBuilder.Create(null, -1, src.Root, isRoot: true);
            _tree.Nodes.Add(_treeRoot);
            _treeRoot.Expand();
            _tree.SelectedNode = _treeRoot;
        }
        finally { _tree.EndUpdate(); }
        UpdateDetail();
    }

    private void ClearTree()
    {
        _detailTimer.Stop();
        _tree.Nodes.Clear();
        _treeRoot = null;
        _detailHeader.Text = "";
        _detailText.Text = "";
    }

    private void CollapseTree()
    {
        _tree.CollapseAll();
        _treeRoot?.Expand();
        if (_treeRoot is not null) _tree.SelectedNode = _treeRoot;
    }

    private void SelectTreePath(Seg[] path)
    {
        if (_treeRoot is null) return;
        var n = TreeBuilder.Navigate(_treeRoot, path);
        if (n is null) return;
        _tree.SelectedNode = n;
        n.EnsureVisible();
        _tree.Select();
    }

    /// <summary>The element and path currently selected in the tree (the container when a page range is selected).</summary>
    private (JsonElement Element, Seg[] Path)? SelectedTreeTarget()
    {
        if (_tree.SelectedNode is not JsonTreeNode n) return null;
        return (n.Element, TreeBuilder.PathOf(n));
    }

    // ───────────────────────────── detail pane ─────────────────────────────

    private void UpdateDetail()
    {
        _detailTimer.Stop();
        if (_tree.SelectedNode is not JsonTreeNode n)
        {
            _detailHeader.Text = "";
            _detailText.Text = "";
            return;
        }

        if (n.Range is { } r)
        {
            _detailHeader.Text = PathFormat.ToJsonPath(TreeBuilder.PathOf(n)) + "\r\nItems " + r.Start.ToString("N0") + " … " + (r.Start + r.Count - 1).ToString("N0");
            _detailText.Text = "";
            return;
        }

        var e = n.Element;
        string path = PathFormat.ToJsonPath(TreeBuilder.PathOf(n));
        _detailHeader.Text = path + "\r\n" + Describe(e) + "  ·  " + Dialogs.FormatBytes(JsonSource.Raw(e).Length);

        string text;
        if (e.ValueKind == JsonValueKind.String)
        {
            string s = e.GetString() ?? "";
            if (s.Length > 500_000) s = s[..500_000] + "\r\n… (text truncated)";
            text = s.Replace("\r\n", "\n").Replace("\n", "\r\n");
        }
        else
        {
            text = Exporter.ToJsonText(e, indented: true, sortKeys: false, maxBytes: 256 * 1024, out bool truncated);
            text = text.Replace("\r\n", "\n").Replace("\n", "\r\n");
            if (truncated) text += "\r\n… (preview truncated at 256 KB — use \"Save this node as JSON\" for the full value)";
        }
        _detailText.Text = text;
    }

    private static string Describe(JsonElement e)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Object: return "object  ·  " + e.GetPropertyCount().ToString("N0") + " properties";
            case JsonValueKind.Array: return "array  ·  " + e.GetArrayLength().ToString("N0") + " items";
            case JsonValueKind.String:
                {
                    string s = e.GetString() ?? "";
                    string d = "string  ·  " + s.Length.ToString("N0") + " characters";
                    if (s.Length <= 600)
                    {
                        var kind = StringClassifier.Classify(s);
                        if (kind is not (StringKind.Text or StringKind.Empty)) d += "  ·  " + StringClassifier.Labels[(int)kind];
                    }
                    return d;
                }
            case JsonValueKind.Number:
                {
                    string raw = e.GetRawText();
                    bool integer = raw.AsSpan().IndexOfAny('.', 'e', 'E') < 0;
                    return integer ? "integer" : "number";
                }
            case JsonValueKind.True:
            case JsonValueKind.False: return "boolean";
            default: return "null";
        }
    }

    // ───────────────────────────── node actions ─────────────────────────────

    private JsonTreeNode? SelectedItemNode() => _tree.SelectedNode as JsonTreeNode;

    private void CopyNodeValue()
    {
        if (SelectedItemNode() is not { } n) return;
        var e = n.Element;
        if (n.Range is null && e.ValueKind == JsonValueKind.String) { CopyText(e.GetString() ?? ""); return; }
        string text = Exporter.ToJsonText(e, indented: true, sortKeys: false, maxBytes: 32 * 1024 * 1024, out bool truncated);
        if (truncated) Dialogs.Info(this, "The value is larger than 32 MB; only the first 32 MB were copied. Use \"Save this node as JSON\" for the full value.");
        CopyText(text);
    }

    private void CopyNodeKey()
    {
        if (SelectedItemNode() is { Range: null, IsRoot: false } n) CopyText(n.Key ?? "[" + n.Ordinal + "]");
    }

    private void CopyNodePath(bool pointer)
    {
        if (SelectedItemNode() is not { } n) return;
        var path = TreeBuilder.PathOf(n);
        CopyText(pointer ? PathFormat.ToPointer(path) : PathFormat.ToJsonPath(path));
    }

    private void ShowSelectedAsTable()
    {
        if (SelectedItemNode() is not { } n) return;
        ShowAsTable(TreeBuilder.PathOf(n), n.Element);
    }

    private void SearchInSelectedNode()
    {
        if (SelectedItemNode() is null) return;
        UseSelectedNodeForSearch();
    }

    private async void SaveSelectedNode()
    {
        if (SelectedItemNode() is not { } n) return;
        var element = n.Element;
        using var dlg = new SaveFileDialog
        {
            Title = "Save node as JSON",
            Filter = "JSON|*.json|All files|*.*",
            FileName = (n.Key is { Length: > 0 } k ? SafeFileName(k) : "node") + ".json",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        string path = dlg.FileName;
        SetBusy(true, "Saving…");
        try
        {
            await Task.Run(() => Exporter.WriteJsonFile(element, path, indented: true, sortKeys: false));
            SetStatus("Saved " + Path.GetFileName(path));
        }
        catch (Exception ex) { Dialogs.Error(this, "Could not save the file.\n\n" + ex.Message); }
        finally { SetBusy(false); }
    }

    private static string SafeFileName(string s)
    {
        var bad = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(s.Length);
        foreach (char c in s) sb.Append(Array.IndexOf(bad, c) >= 0 ? '_' : c);
        return sb.Length > 80 ? sb.ToString(0, 80) : sb.ToString();
    }

    private static bool LooksLikeEmbeddedJson(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.String) return false;
        string s = e.GetString() ?? "";
        s = s.Trim();
        return s.Length >= 2 && ((s[0] == '{' && s[^1] == '}') || (s[0] == '[' && s[^1] == ']'));
    }

    private void OpenEmbeddedJson()
    {
        if (SelectedItemNode() is not { } n || !LooksLikeEmbeddedJson(n.Element)) return;
        try
        {
            string name = (n.Key ?? "embedded") + " (embedded JSON)";
            var el = n.Element;
            _ctx.OpenWindow(JsonLoader.LoadText(name, el.GetString() ?? ""));
        }
        catch (Exception ex) { Dialogs.Error(this, "The text is not valid JSON.\n\n" + ex.Message); }
    }

    private void ExpandSelected(int levels, int budget)
    {
        if (SelectedItemNode() is not { } n) return;
        _tree.BeginUpdate();
        try { TreeBuilder.ExpandLimited(n, ref budget, levels); }
        finally { _tree.EndUpdate(); }
        n.EnsureVisible();
    }
}
