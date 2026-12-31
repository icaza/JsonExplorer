using JsonExplorer.Core;
using System.Runtime;
using System.Text.Json;

namespace JsonExplorer.UI;

/// <summary>
/// Main window. Split into partial files: this one owns the window, menu, status bar and document lifecycle;
/// Tree / Table / Search / Overview partials own one tab each.
/// </summary>
internal sealed partial class MainForm : Form
{
    private const int MaxResults = 100_000;

    private readonly FormsContext _ctx;
    private JsonSource? _src;
    private SchemaResult? _schema;
    private CancellationTokenSource _docCts = new();
    private int _busy;

    public MainForm(FormsContext ctx)
    {
        _ctx = ctx;
        InitializeComponent();

        DragEnter += (_, e) =>
        {
            if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true) e.Effect = DragDropEffects.Copy;
        };
        DragDrop += (_, e) =>
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0) BeginOpenFile(files[0]);
        };
        ResetOverview();
        UpdateSearchOptions();
        UpdateMemory();
        SetStatus("Ready. Open a JSON file (Ctrl+O) or drop one here.");
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Native.SetImmersiveDarkMode(Handle, true);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (WindowState == FormWindowState.Minimized) Native.TrimWorkingSet();
    }

    private void ShowFormats() => Dialogs.Info(this,
        "JSON Explorer opens:\n\n" +
        "• Standard JSON (any top-level value: object, array, string, number, true/false/null)\n" +
        "• JSON with comments and trailing commas (JSONC)\n" +
        "• JSON5 (single quotes, unquoted keys, hex numbers, NaN/Infinity, …)\n" +
        "• JSON Lines / NDJSON, concatenated values, JSON text sequences (RFC 7464)\n" +
        "• Damaged JSON Lines (invalid lines are skipped and reported)\n" +
        "• Anti-hijacking prefixes (\")]}'\") and JSONP wrappers (callback(...))\n" +
        "• UTF-8, UTF-8 BOM, UTF-16 LE/BE, UTF-32, and legacy ANSI (Windows-1252) files\n" +
        "• Big numbers are kept exactly as written; duplicate keys are preserved.\n\n" +
        "Files up to about 1.9 GB are supported; memory use is roughly 3–4 times the file size.");

    private void ShowAbout() => Dialogs.Info(this,
        "JSON Explorer 1.0\n\nA lightweight viewer to collect, classify, sort, search and select data in any JSON file.\n\n" +
        "Tree: lazy, paged tree view.   Table: sortable, filterable records.\n" +
        "Search: text / regex / JSONPath.   Overview: schema and value classification.");

    // ───────────────────────────── status ─────────────────────────────

    private void SetStatus(string text) => _statusText.Text = text;

    private void UpdateMemory() => _statusMem.Text = "Memory: " + Dialogs.FormatBytes(Native.WorkingSetBytes());

    private void SetBusy(bool on, string? text = null)
    {
        _busy = Math.Max(0, _busy + (on ? 1 : -1));
        bool busy = _busy > 0;
        _progress.Visible = busy;
        _progress.MarqueeAnimationSpeed = busy ? 30 : 0;
        if (text is not null) SetStatus(text);
        else if (!busy) SetStatus("Ready");
    }

    /// <summary>Cancels every background job that belongs to the current document.</summary>
    private void CancelBackground()
    {
        _docCts.Cancel();
        _docCts = new CancellationTokenSource();
    }

    private static void ReleaseMemory()
    {
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        Native.TrimWorkingSet();
    }

    // ───────────────────────────── documents ─────────────────────────────

    private void OpenWithDialog()
    {
        using var dlg = new OpenFileDialog
        {
            Title = "Open JSON file",
            Filter = "JSON files|*.json;*.jsonl;*.ndjson;*.jsonc;*.json5;*.geojson;*.har;*.ipynb;*.webmanifest;*.map|All files|*.*",
            CheckFileExists = true,
        };
        if (dlg.ShowDialog(this) == DialogResult.OK) BeginOpenFile(dlg.FileName);
    }

    public async void BeginOpenFile(string path)
    {
        try { await OpenFileAsync(path); }
        catch (Exception ex) { Dialogs.Error(this, ex.Message); }
    }

    private async Task OpenFileAsync(string path)
    {
        CancelBackground();
        var ct = _docCts.Token;
        SetBusy(true, "Loading " + Path.GetFileName(path) + "…");
        try
        {
            var progress = new Progress<string>(m => { if (!ct.IsCancellationRequested) SetStatus(m); });
            var src = await JsonLoader.LoadFileAsync(path, progress, ct);
            if (ct.IsCancellationRequested) return;
            SetDocument(src);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested) Dialogs.Error(this, "Could not open \"" + Path.GetFileName(path) + "\".\n\n" + ex.Message);
        }
        finally { SetBusy(false); }
    }

    private void OpenFromClipboard()
    {
        string text = Clipboard.ContainsText() ? Clipboard.GetText() : "";
        if (string.IsNullOrWhiteSpace(text)) { Dialogs.Info(this, "The clipboard does not contain any text."); return; }
        try { SetDocument(JsonLoader.LoadText("(clipboard)", text)); }
        catch (Exception ex) { Dialogs.Error(this, "The clipboard content is not valid JSON.\n\n" + ex.Message); }
    }

    private void Reload()
    {
        if (_src?.FilePath is { } p) BeginOpenFile(p);
    }

    /// <remarks>
    /// The previous document is deliberately not disposed: background jobs may still be reading it, and the GC
    /// reclaims its buffers anyway (without handing huge arrays back to the shared array pool).
    /// </remarks>
    public void SetDocument(JsonSource src)
    {
        CancelBackground();
        _src = src;
        _schema = null;
        Text = src.Name + " - JSON Explorer";
        _statusDoc.Text = JsonFormatInfo.Describe(src.Format) + "  ·  " + src.Encoding + "  ·  " + Dialogs.FormatBytes(src.FileSize)
                          + (src.RecordCount > 0 ? "  ·  " + src.RecordCount.ToString("N0") + " records" : "");

        LoadTree(src);
        ResetTable(src);
        ClearSearch();
        ResetOverview();
        _tabs.SelectedTab = _tabTree;

        ReleaseMemory();
        UpdateMemory();
        SetStatus("Loaded " + src.Name);
    }

    private void CloseDocument()
    {
        CancelBackground();
        _src = null;
        _schema = null;
        Text = "JSON Explorer";
        _statusDoc.Text = "";
        ClearTree();
        ClearTable();
        ClearSearch();
        ResetOverview();
        ReleaseMemory();
        UpdateMemory();
        SetStatus("Ready");
    }

    private void OnTabChanged()
    {
        if (_src is not null)
        {
            if (_tabs.SelectedTab == _tabTable) EnsureTable();
            else if (_tabs.SelectedTab == _tabOverview) _ = EnsureSchemaAsync();
        }
        UpdateMemory();
    }

    private async void SaveDocument(bool indented, bool sortKeys, bool lines)
    {
        if (_src is null) return;
        var src = _src;
        if (lines && src.Root.ValueKind != JsonValueKind.Array)
        {
            Dialogs.Info(this, "JSON Lines needs an array at the top level.");
            return;
        }
        using var dlg = new SaveFileDialog
        {
            Title = "Save document",
            Filter = lines ? "JSON Lines|*.jsonl;*.ndjson|All files|*.*" : "JSON|*.json|All files|*.*",
            FileName = Path.GetFileNameWithoutExtension(src.Name) + (lines ? ".jsonl" : indented ? ".pretty.json" : ".min.json"),
            OverwritePrompt = true,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        string path = dlg.FileName;
        SetBusy(true, "Saving…");
        try
        {
            await Task.Run(() =>
            {
                if (lines) Exporter.WriteJsonLinesFile(src.Root.EnumerateArray(), path, sortKeys);
                else Exporter.WriteJsonFile(src.Root, path, indented, sortKeys);
            });
            SetStatus("Saved " + Path.GetFileName(path));
        }
        catch (Exception ex) { Dialogs.Error(this, "Could not save the file.\n\n" + ex.Message); }
        finally { SetBusy(false); }
    }

    // ───────────────────────────── navigation helpers ─────────────────────────────

    private void GoToPath()
    {
        if (_src is null) return;
        string? text = Dialogs.Prompt(this, "Go to path",
            "Enter a JSONPath (e.g. $.users[3].name or users[0]) or a JSON Pointer (e.g. /users/3/name):");
        if (string.IsNullOrWhiteSpace(text)) return;
        text = text.Trim();
        try
        {
            Seg[]? path;
            if (text.StartsWith('/'))
            {
                if (!TryResolvePointer(_src.Root, text, out path)) { Dialogs.Info(this, "Nothing was found at that pointer."); return; }
            }
            else
            {
                var (matches, _) = JsonPathQuery.Parse(text).Evaluate(_src.Root, null, 1, CancellationToken.None);
                if (matches.Count == 0) { Dialogs.Info(this, "Nothing was found at that path."); return; }
                path = matches[0].Path;
            }
            ShowInTree(path);
        }
        catch (FormatException ex) { Dialogs.Error(this, ex.Message); }
    }

    private static bool TryResolvePointer(JsonElement root, string pointer, out Seg[] path)
    {
        var segs = new List<Seg>();
        var cur = root;
        foreach (string raw in pointer.Split('/').Skip(1))
        {
            string token = raw.Replace("~1", "/").Replace("~0", "~");
            if (cur.ValueKind == JsonValueKind.Array)
            {
                if (!int.TryParse(token, out int idx) || idx < 0 || idx >= cur.GetArrayLength()) { path = Array.Empty<Seg>(); return false; }
                segs.Add(new Seg(idx, null));
                cur = cur[idx];
            }
            else if (cur.ValueKind == JsonValueKind.Object)
            {
                int i = 0;
                bool found = false;
                foreach (var p in cur.EnumerateObject())
                {
                    if (p.Name == token) { segs.Add(new Seg(i, p.Name)); cur = p.Value; found = true; break; }
                    i++;
                }
                if (!found) { path = Array.Empty<Seg>(); return false; }
            }
            else { path = Array.Empty<Seg>(); return false; }
        }
        path = segs.ToArray();
        return true;
    }

    /// <summary>Switches to the tree and selects the node at <paramref name="path"/>.</summary>
    private void ShowInTree(Seg[] path)
    {
        _tabs.SelectedTab = _tabTree;
        SelectTreePath(path);
    }

    private static void CopyText(string text)
    {
        try { if (text.Length > 0) Clipboard.SetText(text); }
        catch (System.Runtime.InteropServices.ExternalException) { /* clipboard busy */ }
    }
}
