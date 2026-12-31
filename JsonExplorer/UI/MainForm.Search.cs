using JsonExplorer.Core;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace JsonExplorer.UI;

internal sealed partial class MainForm
{
    private sealed record SearchOutcome(SearchHit[] Hits, string[] Paths, bool Truncated);


    private SearchHit[] _hits = Array.Empty<SearchHit>();
    private string[] _hitPaths = Array.Empty<string>();
    private int[] _hitView = Array.Empty<int>();
    private int _hitSortCol = -1;
    private bool _hitSortDesc;
    private Seg[]? _scopePath;
    private CancellationTokenSource? _searchCts;
    private int _resMenuRow = -1;

    private void UpdateSearchOptions()
    {
        bool path = _cmbSearchMode.SelectedIndex == 2;
        _chkCase.Enabled = !path;
        _chkWord.Enabled = !path;
        _cmbSearchIn.Enabled = !path;
        _chkStr.Enabled = _chkNum.Enabled = _chkBool.Enabled = _chkNull.Enabled = !path;
    }

    private void SetSearchInfo(string text, bool error)
    {
        _lblSearchInfo.Text = text;
        _lblSearchInfo.ForeColor = error ? Theme.Error : Theme.Muted;
    }

    // ───────────────────────────── lifecycle ─────────────────────────────

    private void ClearSearch()
    {
        _searchCts?.Cancel();
        _searchCts = null;
        _resTimer.Stop();
        _resGrid.RowCount = 0;
        _hits = Array.Empty<SearchHit>();
        _hitPaths = Array.Empty<string>();
        _hitView = Array.Empty<int>();
        _hitSortCol = -1;
        _hitSortDesc = false;
        _resText.Text = "";
        SetSearchInfo("", false);
        ResetScope();
    }

    private void ResetScope()
    {
        _scopePath = null;
        _lblScope.Text = "Scope: entire document";
        _btnResetScope.Visible = false;
    }

    private void SetScope(Seg[] path)
    {
        if (path.Length == 0) { ResetScope(); return; }
        _scopePath = path;
        _lblScope.Text = "Scope: " + PathFormat.ToJsonPath(path);
        _btnResetScope.Visible = true;
    }

    private void FocusSearch()
    {
        _tabs.SelectedTab = _tabSearch;
        _txtQuery.Focus();
        _txtQuery.SelectAll();
    }

    private void UseSelectedNodeForSearch()
    {
        if (SelectedTreeTarget() is not { } target) return;
        SetScope(target.Path);
        FocusSearch();
    }

    private void UseHitAsScope()
    {
        int h = HitIndex(_resMenuRow);
        if (h < 0) return;
        var hit = _hits[h];
        if (_src is null || !PathFormat.TryResolve(_src.Root, hit.Path, out var el) ||
            el.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array))
        {
            Dialogs.Info(this, "This result is not an object or an array.");
            return;
        }
        SetScope(hit.Path);
        _txtQuery.Focus();
    }

    // ───────────────────────────── running a search ─────────────────────────────

    private async void RunSearch()
    {
        var src = _src;
        if (src is null) { SetSearchInfo("Open a JSON file first.", true); return; }
        string query = _txtQuery.Text;
        int mode = _cmbSearchMode.SelectedIndex;
        if (mode == 2) query = query.Trim();
        if (query.Length == 0) { SetSearchInfo("Enter something to search for.", true); return; }

        JsonElement scopeEl = src.Root;
        var prefix = _scopePath;
        if (prefix is { Length: > 0 } && !PathFormat.TryResolve(src.Root, prefix, out scopeEl))
        {
            ResetScope();
            SetSearchInfo("The previous search scope no longer exists; searching the entire document.", true);
            scopeEl = src.Root;
            prefix = null;
        }

        TextMatcher? matcher = null;
        JsonPathQuery? pathQuery = null;
        try
        {
            if (mode == 2) pathQuery = JsonPathQuery.Parse(query);
            else matcher = TextMatcher.Create(query, _chkCase.Checked, _chkWord.Checked, mode == 1);
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException)
        {
            SetSearchInfo(ex.Message, true);
            return;
        }

        var scope = _cmbSearchIn.SelectedIndex switch { 1 => SearchScope.Values, 2 => SearchScope.Keys, _ => SearchScope.Both };
        var types = (_chkStr.Checked ? ValueTypes.String : 0) | (_chkNum.Checked ? ValueTypes.Number : 0)
                    | (_chkBool.Checked ? ValueTypes.Boolean : 0) | (_chkNull.Checked ? ValueTypes.Null : 0);
        if (mode != 2 && types == 0) { SetSearchInfo("Select at least one value type.", true); return; }

        _searchCts?.Cancel();
        _searchCts = CancellationTokenSource.CreateLinkedTokenSource(_docCts.Token);
        var ct = _searchCts.Token;
        var ro = src.ReaderOptions;
        var clock = Stopwatch.StartNew();
        SetBusy(true, "Searching…");
        SetSearchInfo("Searching…", false);
        try
        {
            var outcome = await Task.Run(() =>
            {
                SearchHit[] hits;
                bool truncated;
                if (pathQuery is not null)
                {
                    var (matches, trunc) = pathQuery.Evaluate(scopeEl, prefix, MaxResults, ct);
                    hits = new SearchHit[matches.Count];
                    for (int i = 0; i < hits.Length; i++)
                        hits[i] = new SearchHit(matches[i].Path, false, matches[i].Value.ValueKind, RecordTable.Display(matches[i].Value));
                    truncated = trunc;
                }
                else
                {
                    var r = TextSearch.Run(scopeEl, prefix, ro, matcher!, scope, types, MaxResults, ct);
                    hits = r.Hits.ToArray();
                    truncated = r.Truncated;
                }
                var paths = new string[hits.Length];
                for (int i = 0; i < paths.Length; i++) paths[i] = PathFormat.ToJsonPath(hits[i].Path);
                return new SearchOutcome(hits, paths, truncated);
            }, ct);

            if (ct.IsCancellationRequested || !ReferenceEquals(_src, src)) return;
            _hits = outcome.Hits;
            _hitPaths = outcome.Paths;
            _hitSortCol = -1;
            _hitSortDesc = false;
            RebuildHitView();
            clock.Stop();
            string info = _hits.Length.ToString("N0") + (_hits.Length == 1 ? " result" : " results") + " in " + clock.ElapsedMilliseconds.ToString("N0") + " ms";
            if (outcome.Truncated) info += "  —  only the first " + MaxResults.ToString("N0") + " are shown";
            SetSearchInfo(info, false);
            if (_hits.Length > 0) _resGrid.Focus();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            SetSearchInfo(ex is FormatException or ArgumentException ? ex.Message : "Search failed: " + ex.Message, true);
        }
        finally { SetBusy(false); }
    }

    private void RebuildHitView()
    {
        int n = _hits.Length;
        var view = new int[n];
        for (int i = 0; i < n; i++) view[i] = i;
        if (_hitSortCol >= 0)
        {
            var hits = _hits;
            var paths = _hitPaths;
            int col = _hitSortCol;
            int sign = _hitSortDesc ? -1 : 1;
            Array.Sort(view, (a, b) =>
            {
                int c = col switch
                {
                    1 => CompareSegs(hits[a].Path, hits[b].Path),
                    2 => string.CompareOrdinal(TypeText(hits[a]), TypeText(hits[b])),
                    _ => string.Compare(hits[a].Preview, hits[b].Preview, StringComparison.OrdinalIgnoreCase),
                };
                return c != 0 ? c * sign : a.CompareTo(b);
            });
        }
        else if (_hitSortDesc) Array.Reverse(view);

        _hitView = view;
        _resGrid.RowCount = 0;
        _resGrid.RowCount = n;
        for (int i = 0; i < _resGrid.Columns.Count; i++)
        {
            var dir = SortOrder.None;
            if (i == _hitSortCol && _hitSortCol >= 1) dir = _hitSortDesc ? SortOrder.Descending : SortOrder.Ascending;
            _resGrid.Columns[i].HeaderCell.SortGlyphDirection = dir;
        }
        UpdateResultText();
    }

    private static int CompareSegs(Seg[] a, Seg[] b)
    {
        int n = Math.Min(a.Length, b.Length);
        for (int i = 0; i < n; i++)
        {
            int c = a[i].Ordinal.CompareTo(b[i].Ordinal);
            if (c != 0) return c;
        }
        return a.Length.CompareTo(b.Length);
    }

    // ───────────────────────────── grid ─────────────────────────────

    private static string KindName(JsonValueKind k) => k switch
    {
        JsonValueKind.String => "string",
        JsonValueKind.Number => "number",
        JsonValueKind.True or JsonValueKind.False => "boolean",
        JsonValueKind.Null => "null",
        JsonValueKind.Object => "object",
        JsonValueKind.Array => "array",
        _ => "",
    };

    private static string TypeText(SearchHit h) => h.IsKey ? "key → " + KindName(h.Kind) : KindName(h.Kind);

    private static string LastName(SearchHit h)
    {
        if (h.Path.Length == 0) return "$";
        var s = h.Path[^1];
        return s.Name ?? "[" + s.Ordinal + "]";
    }

    private void ResultCellValueNeeded(object? sender, DataGridViewCellValueEventArgs e)
    {
        int h = HitIndex(e.RowIndex);
        if (h < 0) { e.Value = ""; return; }
        var hit = _hits[h];
        switch (e.ColumnIndex)
        {
            case 0: e.Value = (e.RowIndex + 1).ToString("N0"); break;
            case 1: e.Value = _hitPaths[h]; break;
            case 2: e.Value = TypeText(hit); break;
            default:
                e.Value = hit.IsKey ? RecordTable.Singleline(LastName(hit)) + "  :  " + hit.Preview : hit.Preview;
                break;
        }
    }

    private int HitIndex(int gridRow) => gridRow >= 0 && gridRow < _hitView.Length ? _hitView[gridRow] : -1;

    private void ResultHeaderClick(object? sender, DataGridViewCellMouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || _hits.Length == 0) return;
        if (e.ColumnIndex == 0)
        {
            _hitSortCol = -1;
            _hitSortDesc = false;
        }
        else if (e.ColumnIndex == _hitSortCol) _hitSortDesc = !_hitSortDesc;
        else { _hitSortCol = e.ColumnIndex; _hitSortDesc = false; }
        RebuildHitView();
    }

    private void UpdateResultText()
    {
        _resTimer.Stop();
        int h = HitIndex(_resGrid.CurrentCell?.RowIndex ?? -1);
        var src = _src;
        if (h < 0 || src is null) { _resText.Text = ""; return; }
        var hit = _hits[h];
        if (!PathFormat.TryResolve(src.Root, hit.Path, out var el)) { _resText.Text = ""; return; }
        string body;
        if (el.ValueKind == JsonValueKind.String)
        {
            string s = el.GetString() ?? "";
            body = s.Length > 200_000 ? s[..200_000] + "…" : s;
        }
        else
        {
            body = Exporter.ToJsonText(el, indented: true, sortKeys: false, maxBytes: 128 * 1024, out bool trunc);
            if (trunc) body += "\r\n… (truncated)";
        }
        _resText.Text = _hitPaths[h] + "\r\n\r\n" + body.Replace("\r\n", "\n").Replace("\n", "\r\n");
    }

    // ───────────────────────────── actions ─────────────────────────────

    private void ShowHitInTree(int gridRow)
    {
        int h = HitIndex(gridRow);
        if (h >= 0) ShowInTree(_hits[h].Path);
    }

    private string HitValueText(SearchHit hit)
    {
        if (_src is null || !PathFormat.TryResolve(_src.Root, hit.Path, out var el)) return hit.Preview;
        return el.ValueKind switch
        {
            JsonValueKind.String => el.GetString() ?? "",
            JsonValueKind.Number => el.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            JsonValueKind.Null => "null",
            _ => Exporter.ToJsonText(el, indented: false, sortKeys: false, maxBytes: 8 * 1024 * 1024, out _),
        };
    }

    private void CopyHit(bool pointer, bool value)
    {
        int h = HitIndex(_resMenuRow);
        if (h < 0) return;
        var hit = _hits[h];
        CopyText(value ? HitValueText(hit) : pointer ? PathFormat.ToPointer(hit.Path) : _hitPaths[h]);
    }

    private void CopySelectedHits()
    {
        var sel = _resGrid.SelectedRowIndexes();
        if (sel.Count == 0) return;
        sel.Sort();
        if (sel.Count > 20_000) { Dialogs.Info(this, "Too many results for the clipboard. Use Export instead."); return; }
        var sb = new StringBuilder();
        foreach (int g in sel)
        {
            int h = _hitView[g];
            sb.Append(_hitPaths[h]).Append('\t').Append(Exporter.TsvField(HitValueText(_hits[h]))).Append("\r\n");
        }
        CopyText(sb.ToString());
    }

    private async void ExportHits()
    {
        var src = _src;
        if (src is null || _hits.Length == 0) { Dialogs.Info(this, "There are no results to export."); return; }
        using var dlg = new SaveFileDialog
        {
            Title = "Export search results",
            Filter = "CSV (comma separated)|*.csv|TSV (tab separated)|*.tsv",
            FileName = "results",
            OverwritePrompt = true,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        string path = dlg.FileName;
        char delimiter = dlg.FilterIndex == 2 ? '\t' : ',';
        var hits = _hits;
        var paths = _hitPaths;
        var order = (int[])_hitView.Clone();
        SetBusy(true, "Exporting…");
        try
        {
            await Task.Run(() => Exporter.WriteRows(path, ResultRows(src, hits, paths, order), delimiter, bom: true));
            SetStatus("Exported " + order.Length.ToString("N0") + " results to " + Path.GetFileName(path));
        }
        catch (Exception ex) { Dialogs.Error(this, "Could not export.\n\n" + ex.Message); }
        finally { SetBusy(false); }
    }

    private static IEnumerable<string[]> ResultRows(JsonSource src, SearchHit[] hits, string[] paths, int[] order)
    {
        yield return new[] { "Path", "Type", "Value" };
        foreach (int h in order)
        {
            var hit = hits[h];
            string value = hit.Preview;
            if (PathFormat.TryResolve(src.Root, hit.Path, out var el))
            {
                value = el.ValueKind switch
                {
                    JsonValueKind.String => el.GetString() ?? "",
                    JsonValueKind.Number => el.GetRawText(),
                    JsonValueKind.True => "true",
                    JsonValueKind.False => "false",
                    JsonValueKind.Null => "null",
                    _ => Exporter.ToJsonText(el, indented: false, sortKeys: false, maxBytes: int.MaxValue, out _),
                };
            }
            yield return new[] { paths[h], TypeText(hit), value };
        }
    }
}
