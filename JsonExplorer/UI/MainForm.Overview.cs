using JsonExplorer.Core;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace JsonExplorer.UI;

internal sealed partial class MainForm
{
    private static readonly string[] PathKinds =
    {
        "All paths", "Strings", "Numbers", "Booleans", "Objects", "Arrays", "Contain null", "Mixed types",
        "Optional (not always present)", "Recognized formats (date, email, URL, …)",
    };


    private PathStat[] _pathView = Array.Empty<PathStat>();
    private int _pathSortCol = -1;
    private bool _pathSortDesc;
    private object? _schemaFor;

    private PathStat? _valPath;
    private KeyValuePair<string, long>[] _values = Array.Empty<KeyValuePair<string, long>>();
    private KeyValuePair<string, long>[] _valView = Array.Empty<KeyValuePair<string, long>>();
    private long _valTotal;
    private int _valSortCol = -1;
    private bool _valSortDesc;
    private CancellationTokenSource? _valCts;

    // ───────────────────────────── lifecycle ─────────────────────────────

    private void ResetOverview()
    {
        _valCts?.Cancel();
        _valCts = null;
        _schema = null;
        _schemaFor = null;
        _pathView = Array.Empty<PathStat>();
        _pathSortCol = -1;
        _pathSortDesc = false;
        _pathGrid.RowCount = 0;
        ClearValues();
        _ovSummary.Text = _src is null ? "No document is open." : "Analyzing…";
    }

    private void ClearValues()
    {
        _valPath = null;
        _values = Array.Empty<KeyValuePair<string, long>>();
        _valView = _values;
        _valTotal = 0;
        _valGrid.RowCount = 0;
        _lblValHeader.Text = "Select a path above, then list its values.";
    }

    private async Task EnsureSchemaAsync()
    {
        var src = _src;
        if (src is null || ReferenceEquals(_schemaFor, src)) return;
        _schemaFor = src;
        var ct = _docCts.Token;
        _ovSummary.Text = "Analyzing the structure…";
        SetBusy(true, "Analyzing the structure…");
        try
        {
            var result = await Task.Run(() => SchemaAnalyzer.Analyze(src, ct), ct);
            if (ct.IsCancellationRequested || !ReferenceEquals(_src, src)) return;
            _schema = result;
            _ovSummary.Text = SummaryText(src, result);
            ApplyPathView();
            if (_pathGrid.RowCount > 0) _pathGrid.CurrentCell = _pathGrid.Rows[0].Cells[0];
        }
        catch (OperationCanceledException) { _schemaFor = null; }
        catch (Exception ex)
        {
            _schemaFor = null;
            _ovSummary.Text = "The analysis failed: " + ex.Message;
        }
        finally { SetBusy(false); }
    }

    private static string SummaryText(JsonSource src, SchemaResult r)
    {
        var s = r.Summary;
        var sb = new StringBuilder();
        sb.Append("Format: ").Append(JsonFormatInfo.Describe(src.Format)).Append("   ·   Encoding: ").Append(src.Encoding)
          .Append("   ·   Size: ").Append(Dialogs.FormatBytes(src.FileSize)).Append("\r\n");
        sb.Append("Values: ").Append(s.Values.ToString("N0")).Append("  (objects ").Append(s.Objects.ToString("N0"))
          .Append(", arrays ").Append(s.Arrays.ToString("N0")).Append(", strings ").Append(s.Strings.ToString("N0"))
          .Append(", numbers ").Append(s.Numbers.ToString("N0")).Append(", booleans ").Append(s.Booleans.ToString("N0"))
          .Append(", nulls ").Append(s.Nulls.ToString("N0")).Append(")\r\n");
        sb.Append("Properties: ").Append(s.Properties.ToString("N0")).Append("   ·   Distinct paths: ").Append(s.DistinctPaths.ToString("N0"))
          .Append("   ·   Maximum depth: ").Append(s.MaxDepth.ToString("N0")).Append("\r\n");
        if (src.Notes.Count > 0) sb.Append("Notes: ").Append(string.Join("  |  ", src.Notes));
        return sb.ToString();
    }

    // ───────────────────────────── paths grid ─────────────────────────────

    private static int KindCount(PathStat s)
    {
        int n = 0;
        if (s.Objects > 0) n++;
        if (s.Arrays > 0) n++;
        if (s.Strings > 0) n++;
        if (s.Numbers > 0) n++;
        if (s.Booleans > 0) n++;
        if (s.Nulls > 0) n++;
        return n;
    }

    private static bool PathPasses(PathStat s, int kind, string text)
    {
        bool ok = kind switch
        {
            1 => s.Strings > 0,
            2 => s.Numbers > 0,
            3 => s.Booleans > 0,
            4 => s.Objects > 0,
            5 => s.Arrays > 0,
            6 => s.Nulls > 0,
            7 => KindCount(s) > 1,
            8 => s.Coverage is < 99.9999,
            9 => s.Semantic.Length > 0,
            _ => true,
        };
        if (!ok) return false;
        if (text.Length == 0) return true;
        return s.FullPath.Contains(text, StringComparison.OrdinalIgnoreCase)
               || s.Semantic.Contains(text, StringComparison.OrdinalIgnoreCase)
               || s.TypesText.Contains(text, StringComparison.OrdinalIgnoreCase)
               || s.Example.Contains(text, StringComparison.OrdinalIgnoreCase);
    }

    private static string SizeText(PathStat s)
    {
        var parts = new List<string>(2);
        if (s.Strings > 0 && s.MaxLen >= 0) parts.Add(s.MinLen == s.MaxLen ? s.MaxLen + " chars" : s.MinLen + "–" + s.MaxLen + " chars");
        if (s.Arrays > 0 && s.MaxItems >= 0) parts.Add(s.MinItems == s.MaxItems ? s.MaxItems + " items" : s.MinItems + "–" + s.MaxItems + " items");
        if (s.Objects > 0 && s.MaxKeys >= 0) parts.Add(s.MinKeys == s.MaxKeys ? s.MaxKeys + " keys" : s.MinKeys + "–" + s.MaxKeys + " keys");
        return string.Join(", ", parts);
    }

    private static string PathCell(PathStat s, int col)
    {
        switch (col)
        {
            case 0: return s.FullPath;
            case 1: return s.TypesText;
            case 2: return s.Count.ToString("N0");
            case 3: return s.Coverage is { } c ? c.ToString("0.#", CultureInfo.InvariantCulture) + "%" : "";
            case 4:
                return s.Distinct is null ? "" : (s.DistinctCapped ? "≥" : "") + s.DistinctCount.ToString("N0");
            case 5: return s.Numbers > 0 ? s.MinText : "";
            case 6: return s.Numbers > 0 ? s.MaxText : "";
            case 7: return SizeText(s);
            case 8: return s.Semantic;
            default: return s.Example;
        }
    }

    private static int ComparePaths(PathStat a, PathStat b, int col)
    {
        switch (col)
        {
            case 0: return string.Compare(a.FullPath, b.FullPath, StringComparison.OrdinalIgnoreCase);
            case 1: return string.CompareOrdinal(a.TypesText, b.TypesText);
            case 2: return a.Count.CompareTo(b.Count);
            case 3: return (a.Coverage ?? -1).CompareTo(b.Coverage ?? -1);
            case 4: return a.DistinctCount.CompareTo(b.DistinctCount);
            case 5: return (a.Numbers > 0 ? a.Min : double.NegativeInfinity).CompareTo(b.Numbers > 0 ? b.Min : double.NegativeInfinity);
            case 6: return (a.Numbers > 0 ? a.Max : double.NegativeInfinity).CompareTo(b.Numbers > 0 ? b.Max : double.NegativeInfinity);
            case 7: return Math.Max(a.MaxLen, Math.Max(a.MaxItems, a.MaxKeys)).CompareTo(Math.Max(b.MaxLen, Math.Max(b.MaxItems, b.MaxKeys)));
            case 8: return string.CompareOrdinal(a.Semantic, b.Semantic);
            default: return string.Compare(a.Example, b.Example, StringComparison.OrdinalIgnoreCase);
        }
    }

    private void ApplyPathView()
    {
        var schema = _schema;
        if (schema is null) return;
        string text = _txtPathFilter.Text;
        int kind = _cmbPathKind.SelectedIndex;
        IEnumerable<PathStat> q = schema.Flat.Where(s => PathPasses(s, kind, text));
        if (_pathSortCol >= 0)
        {
            int col = _pathSortCol;
            var cmp = Comparer<PathStat>.Create((a, b) => ComparePaths(a, b, col));
            q = _pathSortDesc ? q.OrderByDescending(x => x, cmp) : q.OrderBy(x => x, cmp);
        }
        _pathView = q.ToArray();
        _pathGrid.RowCount = 0;
        _pathGrid.RowCount = _pathView.Length;
        for (int i = 0; i < _pathGrid.Columns.Count; i++)
        {
            _pathGrid.Columns[i].HeaderCell.SortGlyphDirection = i == _pathSortCol
                ? (_pathSortDesc ? SortOrder.Descending : SortOrder.Ascending)
                : SortOrder.None;
        }
        SetStatus(_pathView.Length.ToString("N0") + " of " + schema.Flat.Count.ToString("N0") + " paths");
    }

    private PathStat? SelectedPath()
    {
        int r = _pathGrid.CurrentCell?.RowIndex ?? -1;
        return r >= 0 && r < _pathView.Length ? _pathView[r] : null;
    }

    private void OnPathSelected()
    {
        var p = SelectedPath();
        if (p is null || ReferenceEquals(p, _valPath)) return;
        _valCts?.Cancel();
        ClearValues();
        _lblValHeader.Text = p.FullPath + "  —  press \"List values\" (or double-click the path)";
    }

    // ───────────────────────────── values ─────────────────────────────

    private async void CollectValues()
    {
        var src = _src;
        var schema = _schema;
        var stat = SelectedPath();
        if (src is null || schema is null || stat is null) return;

        _valCts?.Cancel();
        _valCts = CancellationTokenSource.CreateLinkedTokenSource(_docCts.Token);
        var ct = _valCts.Token;
        SetBusy(true, "Collecting values…");
        try
        {
            var (collector, list) = await Task.Run(() =>
            {
                var c = ValueCollector.Collect(src, schema, stat, ct);
                return (c, c.Results().ToArray());
            }, ct);
            if (ct.IsCancellationRequested || !ReferenceEquals(_src, src)) return;

            _valPath = stat;
            _values = list;
            _valTotal = collector.Total;
            _valSortCol = -1;
            _valSortDesc = false;
            string header = stat.FullPath + "  —  " + collector.Total.ToString("N0") + " values, " + list.Length.ToString("N0") + " distinct";
            if (collector.Capped)
                header += "  (the list is limited to " + ValueCollector.MaxDistinctValues.ToString("N0") + " distinct values; "
                          + collector.NotRecorded.ToString("N0") + " values were not counted)";
            _lblValHeader.Text = header;
            ApplyValueView();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Dialogs.Error(this, "Could not collect the values.\n\n" + ex.Message); }
        finally { SetBusy(false); }
    }

    private void ApplyValueView()
    {
        IEnumerable<KeyValuePair<string, long>> q = _values;
        string text = _txtValFilter.Text;
        if (text.Length > 0) q = q.Where(kv => kv.Key.Contains(text, StringComparison.OrdinalIgnoreCase));
        if (_valSortCol >= 0)
        {
            int col = _valSortCol;
            q = col switch
            {
                0 => _valSortDesc
                    ? q.OrderByDescending(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
                    : q.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase),
                _ => _valSortDesc ? q.OrderByDescending(kv => kv.Value) : q.OrderBy(kv => kv.Value),
            };
        }
        _valView = q.ToArray();
        _valGrid.RowCount = 0;
        _valGrid.RowCount = _valView.Length;
        for (int i = 0; i < _valGrid.Columns.Count; i++)
        {
            _valGrid.Columns[i].HeaderCell.SortGlyphDirection = i == _valSortCol || (i == 2 && _valSortCol == 1)
                ? (_valSortDesc ? SortOrder.Descending : SortOrder.Ascending)
                : SortOrder.None;
        }
    }

    private void FindSelectedValue()
    {
        int r = _valGrid.CurrentCell?.RowIndex ?? -1;
        if (r < 0 || r >= _valView.Length) return;
        string value = _valView[r].Key;
        _cmbSearchMode.SelectedIndex = 1; // Regex
        _txtQuery.Text = "^" + Regex.Escape(value) + "$";
        _chkCase.Checked = true;
        _chkWord.Checked = false;
        _cmbSearchIn.SelectedIndex = 1; // values only
        _chkStr.Checked = _chkNum.Checked = _chkBool.Checked = _chkNull.Checked = true;
        ResetScope();
        _tabs.SelectedTab = _tabSearch;
        RunSearch();
    }

    private void ShowPathInSearch()
    {
        var p = SelectedPath();
        if (p is null) return;
        _cmbSearchMode.SelectedIndex = 2; // JSONPath
        _txtQuery.Text = p.FullPath.Replace("[]", "[*]");
        ResetScope();
        _tabs.SelectedTab = _tabSearch;
        RunSearch();
    }

    // ───────────────────────────── export ─────────────────────────────

    private async void ExportPaths()
    {
        if (_pathView.Length == 0) { Dialogs.Info(this, "There is nothing to export."); return; }
        using var dlg = new SaveFileDialog
        {
            Title = "Export schema",
            Filter = "CSV (comma separated)|*.csv|TSV (tab separated)|*.tsv",
            FileName = "schema",
            OverwritePrompt = true,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        string path = dlg.FileName;
        char delimiter = dlg.FilterIndex == 2 ? '\t' : ',';
        var rows = _pathView;
        try
        {
            await Task.Run(() => Exporter.WriteRows(path, SchemaRows(rows), delimiter, bom: true));
            SetStatus("Exported " + rows.Length.ToString("N0") + " paths to " + Path.GetFileName(path));
        }
        catch (Exception ex) { Dialogs.Error(this, "Could not export.\n\n" + ex.Message); }
    }

    private static IEnumerable<string[]> SchemaRows(PathStat[] rows)
    {
        yield return new[] { "Path", "Types", "Count", "Present", "Distinct", "Min", "Max", "Size", "Looks like", "Example" };
        foreach (var s in rows)
        {
            var cells = new string[10];
            for (int i = 0; i < cells.Length; i++) cells[i] = PathCell(s, i);
            yield return cells;
        }
    }

    private async void ExportValues()
    {
        if (_valView.Length == 0) { Dialogs.Info(this, "List the values of a path first."); return; }
        using var dlg = new SaveFileDialog
        {
            Title = "Export values",
            Filter = "CSV (comma separated)|*.csv|TSV (tab separated)|*.tsv",
            FileName = "values",
            OverwritePrompt = true,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        string path = dlg.FileName;
        char delimiter = dlg.FilterIndex == 2 ? '\t' : ',';
        var rows = _valView;
        long total = _valTotal;
        try
        {
            await Task.Run(() => Exporter.WriteRows(path, ValueRows(rows, total), delimiter, bom: true));
            SetStatus("Exported " + rows.Length.ToString("N0") + " values to " + Path.GetFileName(path));
        }
        catch (Exception ex) { Dialogs.Error(this, "Could not export.\n\n" + ex.Message); }
    }

    private static IEnumerable<string[]> ValueRows(KeyValuePair<string, long>[] rows, long total)
    {
        yield return new[] { "Value", "Count", "Share (%)" };
        foreach (var kv in rows)
            yield return new[]
            {
                kv.Key, kv.Value.ToString(CultureInfo.InvariantCulture),
                total > 0 ? (100.0 * kv.Value / total).ToString("0.####", CultureInfo.InvariantCulture) : "",
            };
    }
}
