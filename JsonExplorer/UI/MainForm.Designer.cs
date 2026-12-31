#nullable enable
using System.Text.Json;
using JsonExplorer.Core;

namespace JsonExplorer.UI;

/// <summary>
/// The whole user interface of the main window: control declarations and <see cref="InitializeComponent"/>.
/// Dark theme; colours, fonts and control styling come from <see cref="Theme"/>.
/// This file is written by hand (it uses lambdas and custom controls), so edit it as code rather than
/// through the Visual Studio designer.
/// </summary>
internal sealed partial class MainForm
{
    // ═════════════════════════════ shell ═════════════════════════════

    private readonly MenuStrip _menu = new();
    private readonly NavHost _tabs = new();
    private readonly Panel _tabTree = new();
    private readonly Panel _tabTable = new();
    private readonly Panel _tabSearch = new();
    private readonly Panel _tabOverview = new();
    private readonly StatusStrip _status = new();
    private readonly ToolStripStatusLabel _statusText = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly ToolStripStatusLabel _statusDoc = new();
    private readonly ToolStripStatusLabel _statusMem = new();
    private readonly ToolStripProgressBar _progress = new() { Style = ProgressBarStyle.Marquee, MarqueeAnimationSpeed = 0, Visible = false, Width = Theme.Scale(90) };

    // ═════════════════════════════ tree tab ═════════════════════════════

    private readonly SplitContainer _treeSplit = new();
    private readonly TreeView _tree = new();
    private readonly Label _detailHeader = new();
    private readonly TextBox _detailText = new();
    private readonly System.Windows.Forms.Timer _detailTimer = new() { Interval = 120 };
    private readonly ContextMenuStrip _treeMenu = new();
    private ToolStripMenuItem _miShowTable = null!, _miSearchIn = null!, _miSaveNode = null!, _miEmbedded = null!, _miCopyKey = null!;

    // ═════════════════════════════ table tab ═════════════════════════════

    private readonly BufferedGrid _grid = new();
    private readonly ToolStrip _tableBar = new();
    private readonly ToolStripLabel _lblTableSource = new("") { Overflow = ToolStripItemOverflow.Never };
    private readonly ToolStripButton _btnTableDefault = new("Main array");
    private readonly ToolStripButton _chkFlatten = new("Flatten") { CheckOnClick = true, Checked = true, ToolTipText = "Show nested objects as dotted columns (a.b.c)" };
    private readonly ToolStrip _filterBar = new();
    private readonly ToolStripComboBox _cmbFilterCol = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = Theme.Scale(160) };
    private readonly ToolStripTextBox _txtFilter = new() { Width = Theme.Scale(220), ToolTipText = "Filter rows (Enter to apply)" };
    private readonly ToolStripButton _chkFilterCase = new("Aa") { CheckOnClick = true, ToolTipText = "Match case" };
    private readonly ToolStripButton _chkFilterRegex = new(".*") { CheckOnClick = true, ToolTipText = "Regular expression" };
    private readonly ToolStripLabel _lblRows = new("") { Alignment = ToolStripItemAlignment.Right };
    private readonly SplitContainer _tableSplit = new();
    private readonly TextBox _rowText = new();
    private readonly System.Windows.Forms.Timer _rowTimer = new() { Interval = 150 };
    private readonly ContextMenuStrip _gridMenu = new();

    // ═════════════════════════════ search tab ═════════════════════════════

    private readonly ComboBox _cmbSearchMode = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = Theme.Scale(104) };
    private readonly TextBox _txtQuery = new();
    private readonly Button _btnSearch = new() { Text = "Search", AutoSize = true };
    private readonly CheckBox _chkCase = new() { Text = "Match case", AutoSize = true };
    private readonly CheckBox _chkWord = new() { Text = "Whole word", AutoSize = true };
    private readonly ComboBox _cmbSearchIn = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = Theme.Scale(140) };
    private readonly CheckBox _chkStr = new() { Text = "Strings", AutoSize = true, Checked = true };
    private readonly CheckBox _chkNum = new() { Text = "Numbers", AutoSize = true, Checked = true };
    private readonly CheckBox _chkBool = new() { Text = "Booleans", AutoSize = true, Checked = true };
    private readonly CheckBox _chkNull = new() { Text = "null", AutoSize = true, Checked = true };
    private readonly Label _lblScope = new() { AutoSize = true, Text = "Scope: entire document", Margin = new Padding(12, 6, 3, 3) };
    private readonly Button _btnResetScope = new() { Text = "Reset scope", AutoSize = true, Visible = false };
    private readonly Label _lblSearchInfo = new() { AutoSize = true, Text = "", Margin = new Padding(24, 6, 3, 3) };
    private readonly FlowLayoutPanel _searchOptions = new();
    private readonly BufferedGrid _resGrid = new();
    private readonly TextBox _resText = new();
    private readonly System.Windows.Forms.Timer _resTimer = new() { Interval = 150 };
    private readonly ContextMenuStrip _resMenu = new();

    // ═════════════════════════════ overview tab ═════════════════════════════

    private readonly Label _ovSummary = new();
    private readonly ToolStrip _pathBar = new();
    private readonly ToolStripComboBox _cmbPathKind = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = Theme.Scale(240) };
    private readonly ToolStripTextBox _txtPathFilter = new() { Width = Theme.Scale(220) };
    private readonly BufferedGrid _pathGrid = new();
    private readonly ToolStrip _valBar = new();
    private readonly ToolStripLabel _lblValHeader = new("Select a path above, then list its values.");
    private readonly ToolStripTextBox _txtValFilter = new() { Width = Theme.Scale(180) };
    private readonly BufferedGrid _valGrid = new();

    // ═════════════════════════════ construction ═════════════════════════════

    private void InitializeComponent()
    {
        SuspendLayout();

        Text = "JSON Explorer";
        // Sizes are scaled for the display DPI but never larger than the usable screen area.
        var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
        ClientSize = new Size(Math.Min(Theme.Scale(1280), area.Width * 92 / 100), Math.Min(Theme.Scale(800), area.Height * 86 / 100));
        MinimumSize = new Size(Math.Min(Theme.Scale(900), area.Width), Math.Min(Theme.Scale(560), area.Height));
        StartPosition = FormStartPosition.WindowsDefaultLocation;
        AllowDrop = true;
        Font = Theme.UiFont;
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;

        InitializeMenu();
        InitializeStatus();
        InitializeTreeTab();
        InitializeTableTab();
        InitializeSearchTab();
        InitializeOverviewTab();

        foreach (var page in new[] { _tabTree, _tabTable, _tabSearch, _tabOverview }) page.BackColor = Theme.Bg;
        _tabs.Dock = DockStyle.Fill;
        _tabs.AddPage("Tree", _tabTree);
        _tabs.AddPage("Table", _tabTable);
        _tabs.AddPage("Search", _tabSearch);
        _tabs.AddPage("Overview", _tabOverview);
        _tabs.SelectedIndexChanged += (_, _) => OnTabChanged();

        // Docking is resolved from the last added control backwards: fill first, then bottom, then top.
        Controls.Add(_tabs);
        Controls.Add(_status);
        Controls.Add(_menu);
        MainMenuStrip = _menu;

        ResumeLayout(true);
    }

    private static ToolStripMenuItem Item(ToolStripMenuItem? parent, string text, Keys keys, EventHandler? onClick)
    {
        var mi = new ToolStripMenuItem(text);
        if (keys != Keys.None) mi.ShortcutKeys = keys;
        if (onClick is not null) mi.Click += onClick;
        parent?.DropDownItems.Add(mi);
        return mi;
    }

    private static ToolStripMenuItem Item(ToolStripItemCollection parent, string text, Keys keys, EventHandler onClick)
    {
        var mi = new ToolStripMenuItem(text);
        if (keys != Keys.None) mi.ShortcutKeys = keys;
        mi.Click += onClick;
        parent.Add(mi);
        return mi;
    }

    // ───────────────────────────── menu and status bar ─────────────────────────────

    private void InitializeMenu()
    {
        var file = new ToolStripMenuItem("&File");
        Item(file, "&Open…", Keys.Control | Keys.O, (_, _) => OpenWithDialog());
        Item(file, "Open from &Clipboard", Keys.Control | Keys.Shift | Keys.V, (_, _) => OpenFromClipboard());
        Item(file, "&Reload", Keys.F5, (_, _) => Reload());
        file.DropDownItems.Add(new ToolStripSeparator());
        var save = new ToolStripMenuItem("&Save document as");
        Item(save, "Pretty-printed JSON…", Keys.Control | Keys.S, (_, _) => SaveDocument(indented: true, sortKeys: false, lines: false));
        Item(save, "Minified JSON…", Keys.None, (_, _) => SaveDocument(indented: false, sortKeys: false, lines: false));
        Item(save, "Pretty-printed JSON, keys sorted…", Keys.None, (_, _) => SaveDocument(indented: true, sortKeys: true, lines: false));
        Item(save, "JSON Lines (one record per line)…", Keys.None, (_, _) => SaveDocument(indented: false, sortKeys: false, lines: true));
        file.DropDownItems.Add(save);
        file.DropDownItems.Add(new ToolStripSeparator());
        Item(file, "&New window", Keys.Control | Keys.N, (_, _) => _ctx.OpenWindow((string?)null));
        Item(file, "&Close document", Keys.Control | Keys.W, (_, _) => CloseDocument());
        Item(file, "E&xit", Keys.Alt | Keys.F4, (_, _) => Close());

        var view = new ToolStripMenuItem("&View");
        Item(view, "&Tree", Keys.Control | Keys.D1, (_, _) => _tabs.SelectedTab = _tabTree);
        Item(view, "T&able", Keys.Control | Keys.D2, (_, _) => _tabs.SelectedTab = _tabTable);
        Item(view, "&Search", Keys.Control | Keys.D3, (_, _) => _tabs.SelectedTab = _tabSearch);
        Item(view, "&Overview", Keys.Control | Keys.D4, (_, _) => _tabs.SelectedTab = _tabOverview);
        view.DropDownItems.Add(new ToolStripSeparator());
        Item(view, "&Find…", Keys.Control | Keys.F, (_, _) => FocusSearch());
        Item(view, "&Go to path…", Keys.Control | Keys.G, (_, _) => GoToPath());
        view.DropDownItems.Add(new ToolStripSeparator());
        Item(view, "Collapse all tree nodes", Keys.None, (_, _) => CollapseTree());

        var help = new ToolStripMenuItem("&Help");
        Item(help, "Supported &formats", Keys.None, (_, _) => ShowFormats());
        Item(help, "&About", Keys.None, (_, _) => ShowAbout());

        _menu.Items.AddRange(new ToolStripItem[] { file, view, help });
        Theme.StyleMenu(_menu);
    }

    private void InitializeStatus()
    {
        _statusDoc.Padding = new Padding(Theme.Scale(14), 0, 0, 0);
        _statusMem.Padding = new Padding(Theme.Scale(14), 0, 0, 0);
        _status.Items.AddRange(new ToolStripItem[] { _statusText, _progress, _statusDoc, _statusMem });
        Theme.StyleStatus(_status);
    }

    // ───────────────────────────── tree tab ─────────────────────────────

    private void InitializeTreeTab()
    {
        _treeSplit.Dock = DockStyle.Fill;
        _treeSplit.Orientation = Orientation.Vertical;
        _treeSplit.FixedPanel = FixedPanel.None;
        SplitHelper.SetupSplit(_treeSplit, 0.42);
        Theme.StyleSplit(_treeSplit);

        _tree.Dock = DockStyle.Fill;
        _tree.HideSelection = false;
        Theme.StyleTree(_tree);
        _tree.BeforeExpand += (_, e) =>
        {
            if (e.Node is JsonTreeNode n && !n.Populated) TreeBuilder.Populate(n);
        };
        _tree.AfterCollapse += (_, e) =>
        {
            // Large collapsed branches give their nodes back; they are rebuilt on the next expand.
            if (e.Node is JsonTreeNode n && !n.IsRoot && n.Populated && n.Nodes.Count > 300) TreeBuilder.Reset(n);
        };
        _tree.AfterSelect += (_, _) => { _detailTimer.Stop(); _detailTimer.Start(); };
        _tree.NodeMouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Right) _tree.SelectedNode = e.Node;
        };
        _tree.KeyDown += (_, e) =>
        {
            if (e.Control && e.KeyCode == Keys.C)
            {
                CopyNodeValue();
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        };
        _tree.ContextMenuStrip = _treeMenu;
        InitializeTreeMenu();

        _detailTimer.Tick += (_, _) => UpdateDetail();

        _detailHeader.Dock = DockStyle.Top;
        _detailHeader.Height = _detailHeader.Font.Height * 2 + Theme.Scale(20);
        _detailHeader.AutoEllipsis = true;
        _detailHeader.Padding = new Padding(Theme.Scale(14), Theme.Scale(8), Theme.Scale(14), Theme.Scale(6));
        _detailHeader.BackColor = Theme.Surface;
        _detailHeader.ForeColor = Theme.Text;
        _detailHeader.Font = Theme.UiFont;

        _detailText.Dock = DockStyle.Fill;
        _detailText.Multiline = true;
        _detailText.ReadOnly = true;
        _detailText.WordWrap = false;
        _detailText.ScrollBars = ScrollBars.Both;
        _detailText.MaxLength = int.MaxValue;
        Theme.StyleViewer(_detailText);

        var viewerHost = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Editor,
            Padding = new Padding(Theme.Scale(14), Theme.Scale(10), Theme.Scale(6), Theme.Scale(10)),
        };
        viewerHost.Controls.Add(_detailText);

        var right = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg };
        right.Controls.Add(viewerHost);
        right.Controls.Add(_detailHeader);

        _treeSplit.Panel1.Controls.Add(_tree);
        _treeSplit.Panel2.Controls.Add(right);
        _tabTree.Controls.Add(_treeSplit);
    }

    private void InitializeTreeMenu()
    {
        Item(_treeMenu.Items, "Copy value", Keys.None, (_, _) => CopyNodeValue());
        _miCopyKey = Item(_treeMenu.Items, "Copy key / name", Keys.None, (_, _) => CopyNodeKey());
        Item(_treeMenu.Items, "Copy path (JSONPath)", Keys.None, (_, _) => CopyNodePath(pointer: false));
        Item(_treeMenu.Items, "Copy path (JSON Pointer)", Keys.None, (_, _) => CopyNodePath(pointer: true));
        _treeMenu.Items.Add(new ToolStripSeparator());
        _miShowTable = Item(_treeMenu.Items, "Show as table", Keys.None, (_, _) => ShowSelectedAsTable());
        _miSearchIn = Item(_treeMenu.Items, "Search in this node…", Keys.None, (_, _) => SearchInSelectedNode());
        _miSaveNode = Item(_treeMenu.Items, "Save this node as JSON…", Keys.None, (_, _) => SaveSelectedNode());
        _miEmbedded = Item(_treeMenu.Items, "Open embedded JSON in a new window", Keys.None, (_, _) => OpenEmbeddedJson());
        _treeMenu.Items.Add(new ToolStripSeparator());
        Item(_treeMenu.Items, "Expand children", Keys.None, (_, _) => ExpandSelected(levels: 0, budget: 5_000));
        Item(_treeMenu.Items, "Expand subtree (up to 2,000 nodes)", Keys.None, (_, _) => ExpandSelected(levels: 64, budget: 2_000));
        Item(_treeMenu.Items, "Collapse all", Keys.None, (_, _) => CollapseTree());

        _treeMenu.Opening += (_, e) =>
        {
            var n = _tree.SelectedNode as JsonTreeNode;
            if (n is null) { e.Cancel = true; return; }
            var el = n.Element;
            bool container = TreeBuilder.ChildCount(el) > 0 || el.ValueKind is JsonValueKind.Object or JsonValueKind.Array;
            _miShowTable.Enabled = container;
            _miSearchIn.Enabled = container;
            _miCopyKey.Enabled = n.Range is null && !n.IsRoot;
            _miEmbedded.Enabled = n.Range is null && LooksLikeEmbeddedJson(el);
        };
        Theme.StyleContextMenu(_treeMenu);
    }

    // ───────────────────────────── table tab ─────────────────────────────

    private void InitializeTableTab()
    {
        // Source bar
        _tableBar.Dock = DockStyle.Top;
        _tableBar.Items.AddRange(new ToolStripItem[]
        {
            new ToolStripLabel("Source:"), _lblTableSource, _btnTableDefault, new ToolStripSeparator(), _chkFlatten,
        });
        _btnTableDefault.Click += (_, _) => { _tableCustomSource = false; _tableDirty = true; EnsureTable(); };
        _chkFlatten.Click += (_, _) => { if (_table is not null) _ = BuildTableAsync(_tablePath, _tableElement); };
        Theme.StyleToolStrip(_tableBar);
        _lblTableSource.ForeColor = Theme.Accent;

        // Filter bar
        _filterBar.Dock = DockStyle.Top;
        var btnApply = new ToolStripButton("Filter");
        var btnClear = new ToolStripButton("Clear");
        var btnExport = new ToolStripDropDownButton("Export");
        var miAll = new ToolStripMenuItem("All rows in view…");
        var miSel = new ToolStripMenuItem("Selected rows…");
        miAll.Click += (_, _) => ExportTable(selectedOnly: false);
        miSel.Click += (_, _) => ExportTable(selectedOnly: true);
        btnExport.DropDownItems.AddRange(new ToolStripItem[] { miAll, miSel });
        _filterBar.Items.AddRange(new ToolStripItem[]
        {
            new ToolStripLabel("Find in:"), _cmbFilterCol, _txtFilter, _chkFilterCase, _chkFilterRegex, btnApply, btnClear,
            new ToolStripSeparator(), btnExport, _lblRows,
        });
        btnApply.Click += (_, _) => ApplyFilterClick();
        btnClear.Click += (_, _) => { _txtFilter.Text = ""; ApplyFilterClick(); };
        _txtFilter.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; ApplyFilterClick(); }
        };
        Theme.StyleToolStrip(_filterBar);
        btnApply.ForeColor = Theme.Accent;
        Theme.StyleDropDown(btnExport);

        // Grid
        _grid.Dock = DockStyle.Fill;
        _grid.CellValueNeeded += GridCellValueNeeded;
        _grid.ColumnHeaderMouseClick += GridHeaderClick;
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) ShowRowInTree(e.RowIndex); };
        _grid.SelectionChanged += (_, _) => { _rowTimer.Stop(); _rowTimer.Start(); };
        _grid.CellMouseDown += GridCellMouseDown;
        _grid.KeyDown += (_, e) =>
        {
            if (e.Control && e.KeyCode == Keys.C) { CopySelectedRows(); e.Handled = true; e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Enter && _grid.CurrentCell is { } c) { ShowRowInTree(c.RowIndex); e.Handled = true; e.SuppressKeyPress = true; }
        };
        _grid.ContextMenuStrip = _gridMenu;
        InitializeGridMenu();
        Theme.StyleGrid(_grid);

        // Row viewer
        _rowTimer.Tick += (_, _) => UpdateRowText();
        _rowText.Dock = DockStyle.Fill;
        _rowText.Multiline = true;
        _rowText.ReadOnly = true;
        _rowText.WordWrap = false;
        _rowText.ScrollBars = ScrollBars.Both;
        Theme.StyleViewer(_rowText);
        var rowHost = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Editor,
            Padding = new Padding(Theme.Scale(14), Theme.Scale(8), Theme.Scale(6), Theme.Scale(8)),
        };
        rowHost.Controls.Add(_rowText);

        _tableSplit.Dock = DockStyle.Fill;
        _tableSplit.Orientation = Orientation.Horizontal;
        SplitHelper.SetupSplit(_tableSplit, 0.68);
        Theme.StyleSplit(_tableSplit);
        _tableSplit.Panel1.Controls.Add(_grid);
        _tableSplit.Panel2.Controls.Add(rowHost);

        // Added in reverse dock order: fill first, then the bars from the bottom to the top.
        _tabTable.Controls.Add(_tableSplit);
        _tabTable.Controls.Add(_filterBar);
        _tabTable.Controls.Add(_tableBar);
    }

    private void InitializeGridMenu()
    {
        Item(_gridMenu.Items, "Copy cell", Keys.None, (_, _) => CopyCell());
        Item(_gridMenu.Items, "Copy selected rows (with header)", Keys.None, (_, _) => CopySelectedRows());
        Item(_gridMenu.Items, "Copy row as JSON", Keys.None, (_, _) => CopyRowJson());
        _gridMenu.Items.Add(new ToolStripSeparator());
        Item(_gridMenu.Items, "Show row in tree", Keys.None, (_, _) => ShowRowInTree(_menuRow));
        Item(_gridMenu.Items, "Open cell as table", Keys.None, (_, _) => DrillIntoCell());
        _gridMenu.Items.Add(new ToolStripSeparator());
        Item(_gridMenu.Items, "Filter on this cell's value", Keys.None, (_, _) => FilterOnCell());
        Item(_gridMenu.Items, "Hide column", Keys.None, (_, _) => HideColumn());
        Item(_gridMenu.Items, "Show all columns", Keys.None, (_, _) => ShowAllColumns());
        _gridMenu.Opening += (_, e) =>
        {
            if (_table is null || _menuRow < 0) e.Cancel = true;
        };
        Theme.StyleContextMenu(_gridMenu);
    }

    // ───────────────────────────── search tab ─────────────────────────────

    private void InitializeSearchTab()
    {
        _cmbSearchMode.Items.AddRange(new object[] { "Text", "Regex", "JSONPath" });
        _cmbSearchMode.SelectedIndex = 0;
        _cmbSearchMode.SelectedIndexChanged += (_, _) => UpdateSearchOptions();
        _cmbSearchIn.Items.AddRange(new object[] { "Keys and values", "Values only", "Keys only" });
        _cmbSearchIn.SelectedIndex = 0;

        // Query row
        var top = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 3,
            RowCount = 3,
            BackColor = Theme.Surface,
            Padding = new Padding(Theme.Scale(14), Theme.Scale(12), Theme.Scale(14), Theme.Scale(8)),
        };
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        top.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        top.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        _cmbSearchMode.Anchor = AnchorStyles.Left;
        _cmbSearchMode.Margin = new Padding(0, 3, 8, 3);
        _txtQuery.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        _txtQuery.Margin = new Padding(0, 3, 8, 3);
        _btnSearch.Anchor = AnchorStyles.Left;
        top.Controls.Add(_cmbSearchMode, 0, 0);
        top.Controls.Add(_txtQuery, 1, 0);
        top.Controls.Add(_btnSearch, 2, 0);

        // Options row
        var lblIn = new Label { Text = "Search in:", AutoSize = true, Margin = new Padding(16, 6, 3, 3) };
        var lblTypes = new Label { Text = "Value types:", AutoSize = true, Margin = new Padding(16, 6, 3, 3) };
        _searchOptions.AutoSize = true;
        _searchOptions.Dock = DockStyle.Fill;
        _searchOptions.WrapContents = true;
        _searchOptions.Controls.AddRange(new Control[]
        {
            _chkCase, _chkWord, lblIn, _cmbSearchIn, lblTypes, _chkStr, _chkNum, _chkBool, _chkNull,
        });
        top.Controls.Add(_searchOptions, 0, 1);
        top.SetColumnSpan(_searchOptions, 3);

        // Scope / status row
        var scopeRow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true };
        scopeRow.Controls.AddRange(new Control[] { _btnResetScope, _lblScope, _lblSearchInfo });
        top.Controls.Add(scopeRow, 0, 2);
        top.SetColumnSpan(scopeRow, 3);

        _btnSearch.Click += (_, _) => RunSearch();
        _btnResetScope.Click += (_, _) => ResetScope();
        _txtQuery.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; RunSearch(); }
        };

        // Styling of the query area
        Theme.StyleCombo(_cmbSearchMode);
        Theme.StyleCombo(_cmbSearchIn);
        Theme.StyleInput(_txtQuery);
        Theme.StyleButton(_btnSearch, primary: true);
        Theme.StyleButton(_btnResetScope, primary: false);
        foreach (var c in new[] { _chkCase, _chkWord, _chkStr, _chkNum, _chkBool, _chkNull }) Theme.StyleCheck(c);
        foreach (var l in new[] { lblIn, lblTypes, _lblScope, _lblSearchInfo }) Theme.StyleLabel(l, muted: true);

        // Results grid
        _resGrid.Dock = DockStyle.Fill;
        _resGrid.AddTextColumn("#", 70, right: true, programmaticSort: false);
        _resGrid.AddTextColumn("Path", 380);
        _resGrid.AddTextColumn("Type", 110);
        _resGrid.AddTextColumn("Match", 420);
        _resGrid.CellValueNeeded += ResultCellValueNeeded;
        _resGrid.ColumnHeaderMouseClick += ResultHeaderClick;
        _resGrid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) ShowHitInTree(e.RowIndex); };
        _resGrid.SelectionChanged += (_, _) => { _resTimer.Stop(); _resTimer.Start(); };
        _resGrid.CellMouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Right || e.RowIndex < 0) return;
            _resMenuRow = e.RowIndex;
            if ((_resGrid.Rows.GetRowState(e.RowIndex) & DataGridViewElementStates.Selected) == 0)
            {
                _resGrid.ClearSelection();
                _resGrid.Rows[e.RowIndex].Selected = true;
            }
        };
        _resGrid.KeyDown += (_, e) =>
        {
            if (e.Control && e.KeyCode == Keys.C) { CopySelectedHits(); e.Handled = true; e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Enter && _resGrid.CurrentCell is { } c) { ShowHitInTree(c.RowIndex); e.Handled = true; e.SuppressKeyPress = true; }
        };
        _resGrid.ContextMenuStrip = _resMenu;
        Item(_resMenu.Items, "Show in tree", Keys.None, (_, _) => ShowHitInTree(_resMenuRow));
        Item(_resMenu.Items, "Copy path (JSONPath)", Keys.None, (_, _) => CopyHit(pointer: false, value: false));
        Item(_resMenu.Items, "Copy path (JSON Pointer)", Keys.None, (_, _) => CopyHit(pointer: true, value: false));
        Item(_resMenu.Items, "Copy value", Keys.None, (_, _) => CopyHit(pointer: false, value: true));
        Item(_resMenu.Items, "Copy selected results (path and value)", Keys.None, (_, _) => CopySelectedHits());
        _resMenu.Items.Add(new ToolStripSeparator());
        Item(_resMenu.Items, "Search inside this node", Keys.None, (_, _) => UseHitAsScope());
        Item(_resMenu.Items, "Export all results…", Keys.None, (_, _) => ExportHits());
        _resMenu.Opening += (_, e) =>
        {
            if (_resMenuRow < 0 || _resMenuRow >= _hitView.Length) e.Cancel = true;
        };
        Theme.StyleContextMenu(_resMenu);
        Theme.StyleGrid(_resGrid);

        // Result viewer
        _resTimer.Tick += (_, _) => UpdateResultText();
        _resText.Dock = DockStyle.Fill;
        _resText.Multiline = true;
        _resText.ReadOnly = true;
        _resText.WordWrap = false;
        _resText.ScrollBars = ScrollBars.Both;
        Theme.StyleViewer(_resText);
        var resHost = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Editor,
            Padding = new Padding(Theme.Scale(14), Theme.Scale(8), Theme.Scale(6), Theme.Scale(8)),
        };
        resHost.Controls.Add(_resText);

        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal };
        SplitHelper.SetupSplit(split, 0.62);
        Theme.StyleSplit(split);
        split.Panel1.Controls.Add(_resGrid);
        split.Panel2.Controls.Add(resHost);

        _tabSearch.Controls.Add(split);
        _tabSearch.Controls.Add(top);
    }

    // ───────────────────────────── overview tab ─────────────────────────────

    private void InitializeOverviewTab()
    {
        // Summary card
        _ovSummary.Dock = DockStyle.Top;
        _ovSummary.Height = Theme.UiFont.Height * 4 + Theme.Scale(26);
        _ovSummary.Padding = new Padding(Theme.Scale(14), Theme.Scale(10), Theme.Scale(14), Theme.Scale(6));
        _ovSummary.AutoEllipsis = true;
        _ovSummary.BackColor = Theme.Surface;
        _ovSummary.ForeColor = Theme.Text;

        // Paths bar
        _pathBar.Dock = DockStyle.Top;
        _cmbPathKind.Items.AddRange(PathKinds);
        _cmbPathKind.SelectedIndex = 0;
        var btnExport = new ToolStripButton("Export schema…");
        var btnSearchAll = new ToolStripButton("Show all values in Search");
        _pathBar.Items.AddRange(new ToolStripItem[]
        {
            new ToolStripLabel("Show:"), _cmbPathKind, new ToolStripLabel("  Filter:"), _txtPathFilter,
            new ToolStripSeparator(), btnSearchAll, btnExport,
        });
        _cmbPathKind.SelectedIndexChanged += (_, _) => ApplyPathView();
        _txtPathFilter.TextChanged += (_, _) => ApplyPathView();
        btnExport.Click += (_, _) => ExportPaths();
        btnSearchAll.Click += (_, _) => ShowPathInSearch();
        Theme.StyleToolStrip(_pathBar);

        // Paths grid
        _pathGrid.Dock = DockStyle.Fill;
        _pathGrid.AddTextColumn("Path", 340);
        _pathGrid.AddTextColumn("Types", 130);
        _pathGrid.AddTextColumn("Count", 90, right: true);
        _pathGrid.AddTextColumn("Present", 70, right: true);
        _pathGrid.AddTextColumn("Distinct", 80, right: true);
        _pathGrid.AddTextColumn("Min", 90, right: true);
        _pathGrid.AddTextColumn("Max", 90, right: true);
        _pathGrid.AddTextColumn("Size", 120, right: true);
        _pathGrid.AddTextColumn("Looks like", 170);
        _pathGrid.AddTextColumn("Example", 260);
        _pathGrid.CellValueNeeded += (_, e) =>
        {
            e.Value = e.RowIndex >= 0 && e.RowIndex < _pathView.Length ? PathCell(_pathView[e.RowIndex], e.ColumnIndex) : "";
        };
        _pathGrid.ColumnHeaderMouseClick += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            if (e.ColumnIndex == _pathSortCol) _pathSortDesc = !_pathSortDesc;
            else { _pathSortCol = e.ColumnIndex; _pathSortDesc = false; }
            ApplyPathView();
        };
        _pathGrid.SelectionChanged += (_, _) => OnPathSelected();
        _pathGrid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) CollectValues(); };
        Theme.StyleGrid(_pathGrid);

        // Values bar
        _valBar.Dock = DockStyle.Top;
        var btnList = new ToolStripButton("List values");
        var btnFind = new ToolStripButton("Find value in document");
        var btnExportVals = new ToolStripButton("Export…");
        _valBar.Items.AddRange(new ToolStripItem[]
        {
            btnList, new ToolStripSeparator(), new ToolStripLabel("Filter:"), _txtValFilter, btnFind, btnExportVals, new ToolStripSeparator(), _lblValHeader,
        });
        btnList.Click += (_, _) => CollectValues();
        btnFind.Click += (_, _) => FindSelectedValue();
        btnExportVals.Click += (_, _) => ExportValues();
        _txtValFilter.TextChanged += (_, _) => ApplyValueView();
        Theme.StyleToolStrip(_valBar);
        btnList.ForeColor = Theme.Accent;

        // Values grid
        _valGrid.Dock = DockStyle.Fill;
        _valGrid.AddTextColumn("Value", 460);
        _valGrid.AddTextColumn("Count", 100, right: true);
        _valGrid.AddTextColumn("Share", 80, right: true);
        _valGrid.CellValueNeeded += (_, e) =>
        {
            if (e.RowIndex < 0 || e.RowIndex >= _valView.Length) { e.Value = ""; return; }
            var kv = _valView[e.RowIndex];
            e.Value = e.ColumnIndex switch
            {
                0 => RecordTable.Singleline(kv.Key),
                1 => kv.Value.ToString("N0"),
                _ => _valTotal > 0 ? (100.0 * kv.Value / _valTotal).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "%" : "",
            };
        };
        _valGrid.ColumnHeaderMouseClick += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            if (e.ColumnIndex == _valSortCol) _valSortDesc = !_valSortDesc;
            else { _valSortCol = e.ColumnIndex; _valSortDesc = e.ColumnIndex != 0; }
            ApplyValueView();
        };
        _valGrid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) FindSelectedValue(); };
        _valGrid.KeyDown += (_, e) =>
        {
            if (e.Control && e.KeyCode == Keys.C && _valGrid.CurrentCell is { } c && c.RowIndex >= 0 && c.RowIndex < _valView.Length)
            {
                CopyText(_valView[c.RowIndex].Key);
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        };
        Theme.StyleGrid(_valGrid);

        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal };
        SplitHelper.SetupSplit(split, 0.55);
        Theme.StyleSplit(split);
        split.Panel1.Controls.Add(_pathGrid);
        split.Panel2.Controls.Add(_valGrid);
        split.Panel2.Controls.Add(_valBar);

        _tabOverview.Controls.Add(split);
        _tabOverview.Controls.Add(_pathBar);
        _tabOverview.Controls.Add(_ovSummary);
    }
}
