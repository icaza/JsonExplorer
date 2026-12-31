using JsonExplorer.Core;
using System.Text.Json;

namespace JsonExplorer.UI;

internal sealed partial class MainForm
{

    private RecordTable? _table;
    private Seg[] _tablePath = Array.Empty<Seg>();
    private JsonElement _tableElement;
    private int[] _view = Array.Empty<int>();
    private int _sortCol = -1;
    private bool _sortDesc;
    private bool _tableDirty;
    private bool _tableCustomSource;
    private int _menuRow = -1, _menuCol = -1;
    private CancellationTokenSource? _tableCts;

    // ───────────────────────────── lifecycle ─────────────────────────────

    private void ResetTable(JsonSource src)
    {
        CancelTableJob();
        _tableCustomSource = false;
        _tableDirty = true;
        ClearGrid();
        if (_tabs.SelectedTab == _tabTable) EnsureTable();
    }

    private void ClearTable()
    {
        CancelTableJob();
        _tableDirty = false;
        _tableCustomSource = false;
        ClearGrid();
    }

    private void ClearGrid()
    {
        _rowTimer.Stop();
        _grid.RowCount = 0;
        _grid.Columns.Clear();
        _cmbFilterCol.Items.Clear();
        _table = null;
        _view = Array.Empty<int>();
        _sortCol = -1;
        _sortDesc = false;
        _lblTableSource.Text = "";
        _lblRows.Text = "";
        _rowText.Text = "";
    }

    private void CancelTableJob()
    {
        _tableCts?.Cancel();
        _tableCts = null;
    }

    private CancellationToken NewTableJob()
    {
        _tableCts?.Cancel();
        _tableCts = CancellationTokenSource.CreateLinkedTokenSource(_docCts.Token);
        return _tableCts.Token;
    }

    private void EnsureTable()
    {
        if (_src is null || !_tableDirty) return;
        _tableDirty = false;
        var (el, path) = _tableCustomSource ? (_tableElement, _tablePath) : RecordTable.FindDefaultSource(_src.Root);
        _ = BuildTableAsync(path, el);
    }

    private void ShowAsTable(Seg[] path, JsonElement element)
    {
        _tableCustomSource = true;
        _tableDirty = false;
        _tabs.SelectedTab = _tabTable;
        _ = BuildTableAsync(path, element);
    }

    // ───────────────────────────── build / view ─────────────────────────────

    private async Task BuildTableAsync(Seg[] path, JsonElement element)
    {
        var src = _src;
        if (src is null) return;
        var ct = NewTableJob();
        bool flatten = _chkFlatten.Checked;
        SetBusy(true, "Building table…");
        try
        {
            var t = await Task.Run(() => RecordTable.Build(element, flatten, src.ReaderOptions, ct), ct);
            if (ct.IsCancellationRequested || !ReferenceEquals(_src, src)) return;

            _table = t;
            _tablePath = path;
            _tableElement = element;
            _sortCol = -1;
            _sortDesc = false;
            SetupGrid(t);
            _lblTableSource.Text = PathFormat.ToJsonPath(path) + "  (" + element.ValueKind.ToString().ToLowerInvariant() + ")";
            await ApplyViewAsync(ct);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Dialogs.Error(this, "Could not build the table.\n\n" + ex.Message); }
        finally { SetBusy(false); }
    }

    private void SetupGrid(RecordTable t)
    {
        _grid.SuspendLayout();
        try
        {
            _grid.RowCount = 0;
            _grid.Columns.Clear();
            _cmbFilterCol.Items.Clear();
            _cmbFilterCol.Items.Add("All columns");
            _grid.AddTextColumn("#", 70, right: true);
            foreach (var c in t.Columns)
            {
                int w = Math.Clamp(c.Header.Length * 8 + 28, 80, 220);
                _grid.AddTextColumn(c.Header, w);
                _cmbFilterCol.Items.Add(c.Header);
            }
            _cmbFilterCol.SelectedIndex = 0;
        }
        finally { _grid.ResumeLayout(); }
        if (t.ColumnsCapped)
            SetStatus($"Only the first {RecordTable.MaxColumns} columns are shown.");
    }

    private async void ApplyFilterClick()
    {
        if (_table is null) return;
        var ct = NewTableJob();
        SetBusy(true, "Filtering…");
        try { await ApplyViewAsync(ct); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Dialogs.Error(this, ex.Message); }
        finally { SetBusy(false); }
    }

    private async Task ApplyViewAsync(CancellationToken ct)
    {
        var t = _table;
        if (t is null) return;
        string filter = _txtFilter.Text;
        int col = _cmbFilterCol.SelectedIndex - 1; // -1 = all columns
        int sortCol = _sortCol;
        bool desc = _sortDesc;

        TextMatcher? matcher = null;
        if (filter.Length > 0)
        {
            try { matcher = TextMatcher.Create(filter, _chkFilterCase.Checked, false, _chkFilterRegex.Checked); }
            catch (ArgumentException ex) { SetStatus(ex.Message); return; }
        }

        int[] view = await Task.Run(() =>
        {
            int[] rows;
            if (matcher is null)
            {
                rows = new int[t.Rows.Length];
                for (int i = 0; i < rows.Length; i++) rows[i] = i;
            }
            else rows = t.Filter(matcher, col, ct);

            if (sortCol >= 0) rows = t.Sort(rows, sortCol, desc, ct);
            else if (desc) Array.Reverse(rows);
            return rows;
        }, ct);

        if (ct.IsCancellationRequested || !ReferenceEquals(_table, t)) return;
        _view = view;
        _grid.RowCount = 0;
        _grid.RowCount = view.Length;
        if (view.Length > 0)
        {
            try { _grid.FirstDisplayedScrollingRowIndex = 0; }
            catch (InvalidOperationException) { /* grid not laid out yet */ }
        }
        UpdateRowCountLabel();
        UpdateSortGlyphs();
        UpdateRowText();
    }

    private void UpdateRowCountLabel()
    {
        var t = _table;
        if (t is null) { _lblRows.Text = ""; return; }
        _lblRows.Text = _view.Length == t.Rows.Length
            ? t.Rows.Length.ToString("N0") + " rows  ·  " + t.Columns.Length + " columns"
            : _view.Length.ToString("N0") + " of " + t.Rows.Length.ToString("N0") + " rows";
    }

    private void UpdateSortGlyphs()
    {
        for (int i = 0; i < _grid.Columns.Count; i++)
        {
            var dir = SortOrder.None;
            if (i == _sortCol + 1 && _sortCol >= 0) dir = _sortDesc ? SortOrder.Descending : SortOrder.Ascending;
            else if (i == 0 && _sortCol < 0 && _sortDesc) dir = SortOrder.Descending;
            _grid.Columns[i].HeaderCell.SortGlyphDirection = dir;
        }
    }

    // ───────────────────────────── grid events ─────────────────────────────

    private void GridCellValueNeeded(object? sender, DataGridViewCellValueEventArgs e)
    {
        var t = _table;
        if (t is null || e.RowIndex < 0 || e.RowIndex >= _view.Length) { e.Value = ""; return; }
        int row = _view[e.RowIndex];
        e.Value = e.ColumnIndex == 0
            ? (row + 1).ToString("N0")
            : e.ColumnIndex - 1 < t.Columns.Length ? t.CellText(row, e.ColumnIndex - 1) : "";
    }

    private async void GridHeaderClick(object? sender, DataGridViewCellMouseEventArgs e)
    {
        if (_table is null || e.Button != MouseButtons.Left) return;
        int dataCol = e.ColumnIndex - 1; // -1 = the "#" column
        if (dataCol == _sortCol) _sortDesc = !_sortDesc;
        else { _sortCol = dataCol; _sortDesc = false; }

        var ct = NewTableJob();
        SetBusy(true, "Sorting…");
        try { await ApplyViewAsync(ct); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Dialogs.Error(this, ex.Message); }
        finally { SetBusy(false); }
    }

    private void GridCellMouseDown(object? sender, DataGridViewCellMouseEventArgs e)
    {
        if (e.Button != MouseButtons.Right || e.RowIndex < 0) return;
        _menuRow = e.RowIndex;
        _menuCol = e.ColumnIndex;
        if ((_grid.Rows.GetRowState(e.RowIndex) & DataGridViewElementStates.Selected) == 0)
        {
            _grid.ClearSelection();
            _grid.Rows[e.RowIndex].Selected = true;
        }
        if (e.ColumnIndex >= 0) _grid.CurrentCell = _grid.Rows[e.RowIndex].Cells[e.ColumnIndex];
    }

    private void UpdateRowText()
    {
        _rowTimer.Stop();
        var t = _table;
        int gi = _grid.CurrentCell?.RowIndex ?? -1;
        if (t is null || gi < 0 || gi >= _view.Length) { _rowText.Text = ""; return; }
        int row = _view[gi];
        string text = Exporter.ToJsonText(t.Rows[row], indented: true, sortKeys: false, maxBytes: 128 * 1024, out bool trunc);
        text = text.Replace("\r\n", "\n").Replace("\n", "\r\n");
        _rowText.Text = (t.RowKeys is not null ? "// key: " + t.RowKeys[row] + "\r\n" : "") + text + (trunc ? "\r\n… (truncated)" : "");
    }

    // ───────────────────────────── row / cell helpers ─────────────────────────────

    private int DataRow(int gridRow) => gridRow >= 0 && gridRow < _view.Length ? _view[gridRow] : -1;

    private Seg[] RowPath(int row)
    {
        var t = _table!;
        switch (_tableElement.ValueKind)
        {
            case JsonValueKind.Array: return PathFormat.Concat(_tablePath, new[] { new Seg(row, null) });
            case JsonValueKind.Object: return PathFormat.Concat(_tablePath, new[] { new Seg(row, t.RowKeys![row]) });
            default: return _tablePath;
        }
    }

    /// <summary>Document path of a cell (property ordinals are found by walking the row).</summary>
    private Seg[]? CellPath(int row, int col)
    {
        var t = _table!;
        var c = t.Columns[col];
        var path = new List<Seg>(RowPath(row));
        if (c.IsKey) return path.ToArray();
        if (c.IsValue) return path.ToArray();
        var cur = t.Rows[row];
        foreach (var s in c.Steps)
        {
            if (s.Name is not null)
            {
                if (cur.ValueKind != JsonValueKind.Object) return null;
                int i = 0;
                bool found = false;
                foreach (var p in cur.EnumerateObject())
                {
                    if (p.Name == s.Name) { path.Add(new Seg(i, p.Name)); cur = p.Value; found = true; break; }
                    i++;
                }
                if (!found) return null;
            }
            else
            {
                if (cur.ValueKind != JsonValueKind.Array || s.Index >= cur.GetArrayLength()) return null;
                path.Add(new Seg(s.Index, null));
                cur = cur[s.Index];
            }
        }
        return path.ToArray();
    }

    private void ShowRowInTree(int gridRow)
    {
        int row = DataRow(gridRow);
        if (_table is null || row < 0) return;
        ShowInTree(RowPath(row));
    }

    private void CopyCell()
    {
        var t = _table;
        int row = DataRow(_menuRow);
        if (t is null || row < 0 || _menuCol < 0) return;
        CopyText(_menuCol == 0 ? (row + 1).ToString() : t.CellExportText(row, _menuCol - 1));
    }

    private void CopyRowJson()
    {
        var t = _table;
        int row = DataRow(_menuRow);
        if (t is null || row < 0) return;
        CopyText(Exporter.ToJsonText(t.Rows[row], true, false, 16 * 1024 * 1024, out _));
    }

    private void CopySelectedRows()
    {
        var t = _table;
        if (t is null) return;
        var sel = _grid.SelectedRowIndexes();
        if (sel.Count == 0) return;
        if (sel.Count > 50_000) { Dialogs.Info(this, "Too many rows for the clipboard. Use Export instead."); return; }
        var rows = new List<int>(sel.Count);
        sel.Sort();
        foreach (int g in sel) rows.Add(_view[g]);
        var sw = new StringWriter();
        Exporter.WriteTable(sw, t, rows, '\t', header: true, rowNumber: false, CancellationToken.None);
        CopyText(sw.ToString());
    }

    private void DrillIntoCell()
    {
        var t = _table;
        int row = DataRow(_menuRow);
        if (t is null || row < 0 || _menuCol < 1) return;
        if (!t.TryGetCell(row, _menuCol - 1, out var el) || el.ValueKind is not (JsonValueKind.Array or JsonValueKind.Object))
        {
            Dialogs.Info(this, "This cell does not contain an object or an array.");
            return;
        }
        var path = CellPath(row, _menuCol - 1);
        if (path is null) return;
        ShowAsTable(path, el);
    }

    private void FilterOnCell()
    {
        var t = _table;
        int row = DataRow(_menuRow);
        if (t is null || row < 0 || _menuCol < 1) return;
        string text = t.CellExportText(row, _menuCol - 1);
        if (text.Length == 0) return;
        _cmbFilterCol.SelectedIndex = _menuCol;
        _txtFilter.Text = text;
        _chkFilterCase.Checked = true;
        _chkFilterRegex.Checked = false;
        ApplyFilterClick();
    }

    private void HideColumn()
    {
        if (_menuCol > 0 && _menuCol < _grid.Columns.Count) _grid.Columns[_menuCol].Visible = false;
    }

    private void ShowAllColumns()
    {
        foreach (DataGridViewColumn c in _grid.Columns) c.Visible = true;
    }

    // ───────────────────────────── export ─────────────────────────────

    private async void ExportTable(bool selectedOnly)
    {
        var t = _table;
        if (t is null) return;

        int[] rows;
        if (selectedOnly)
        {
            var sel = _grid.SelectedRowIndexes();
            sel.Sort();
            rows = new int[sel.Count];
            for (int i = 0; i < rows.Length; i++) rows[i] = _view[sel[i]];
            if (rows.Length == 0) { Dialogs.Info(this, "No rows are selected."); return; }
        }
        else rows = (int[])_view.Clone();

        using var dlg = new SaveFileDialog
        {
            Title = selectedOnly ? "Export selected rows" : "Export rows in view",
            Filter = "CSV (comma separated)|*.csv|TSV (tab separated)|*.tsv|JSON array|*.json|JSON Lines|*.jsonl",
            FileName = "export",
            OverwritePrompt = true,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        string path = dlg.FileName;
        int format = dlg.FilterIndex;
        var ct = NewTableJob();
        SetBusy(true, "Exporting " + rows.Length.ToString("N0") + " rows…");
        try
        {
            await Task.Run(() =>
            {
                switch (format)
                {
                    case 1: Exporter.WriteTableFile(path, t, rows, ',', bom: true, ct); break;
                    case 2: Exporter.WriteTableFile(path, t, rows, '\t', bom: true, ct); break;
                    case 3: Exporter.WriteJsonFile(rows.Select(r => t.Rows[r]), path, indented: true, sortKeys: false); break;
                    default: Exporter.WriteJsonLinesFile(rows.Select(r => t.Rows[r]), path, sortKeys: false); break;
                }
            }, ct);
            SetStatus("Exported " + rows.Length.ToString("N0") + " rows to " + Path.GetFileName(path));
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Dialogs.Error(this, "Could not export.\n\n" + ex.Message); }
        finally { SetBusy(false); }
    }
}
