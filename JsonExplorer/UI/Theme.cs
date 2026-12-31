namespace JsonExplorer.UI;

/// <summary>Dark palette, fonts, and the helpers that apply them to WinForms controls.</summary>
internal static class Theme
{
    // ───────────────────────────── palette ─────────────────────────────

    public static readonly Color Bg = Color.FromArgb(0x1A, 0x1C, 0x20);
    public static readonly Color Editor = Color.FromArgb(0x15, 0x17, 0x1A);
    public static readonly Color Surface = Color.FromArgb(0x22, 0x25, 0x2A);
    public static readonly Color Raised = Color.FromArgb(0x2C, 0x30, 0x37);
    public static readonly Color Hover = Color.FromArgb(0x35, 0x3A, 0x43);
    public static readonly Color Border = Color.FromArgb(0x3A, 0x3F, 0x48);
    public static readonly Color GridLine = Color.FromArgb(0x2A, 0x2E, 0x34);
    public static readonly Color RowAlt = Color.FromArgb(0x1E, 0x20, 0x25);
    public static readonly Color Selection = Color.FromArgb(0x2A, 0x4A, 0x75);
    public static readonly Color Accent = Color.FromArgb(0x4C, 0x9A, 0xFF);
    public static readonly Color AccentHover = Color.FromArgb(0x6B, 0xAE, 0xFF);
    public static readonly Color OnAccent = Color.FromArgb(0x0B, 0x16, 0x26);
    public static readonly Color Text = Color.FromArgb(0xE6, 0xE8, 0xEB);
    public static readonly Color Muted = Color.FromArgb(0x9A, 0xA1, 0xAB);
    public static readonly Color Disabled = Color.FromArgb(0x6A, 0x70, 0x79);
    public static readonly Color Error = Color.FromArgb(0xFF, 0x7B, 0x72);

    // Colours for JSON value types in the tree.
    public static readonly Color ValString = Color.FromArgb(0x7E, 0xD6, 0x9B);
    public static readonly Color ValNumber = Color.FromArgb(0x6C, 0xB6, 0xFF);
    public static readonly Color ValBool = Color.FromArgb(0xC7, 0x92, 0xEA);
    public static readonly Color ValNull = Color.FromArgb(0x8B, 0x94, 0x9E);

    // ───────────────────────────── fonts and scale ─────────────────────────────

    public static readonly Font UiFont = new("Segoe UI", 9.5f);
    public static readonly Font UiFontSemibold = new("Segoe UI Semibold", 9.5f);
    public static readonly Font InputFont = new("Segoe UI", 10.5f);
    public static readonly Font MonoFont = CreateMono(10f, FontStyle.Regular);
    public static readonly Font BrandFont = CreateMono(11.5f, FontStyle.Bold);

    private static Font CreateMono(float size, FontStyle style)
    {
        foreach (string name in new[] { "Cascadia Mono", "Cascadia Code", "Consolas" })
        {
            using var probe = new Font(name, size, style);
            if (string.Equals(probe.Name, name, StringComparison.OrdinalIgnoreCase)) return new Font(name, size, style);
        }
        return new Font(FontFamily.GenericMonospace, size, style);
    }

    public static float DpiScale { get; } = QueryDpiScale();

    private static float QueryDpiScale()
    {
        try
        {
            using var g = Graphics.FromHwnd(IntPtr.Zero);
            return g.DpiX / 96f;
        }
        catch (Exception) { return 1f; }
    }

    /// <summary>Scales a pixel size designed for 96 DPI.</summary>
    public static int Scale(int px) => (int)Math.Round(px * DpiScale);

    // ───────────────────────────── installation ─────────────────────────────

    /// <summary>Makes every menu, toolbar and drop-down use the dark renderer by default.</summary>
    public static void Install() => ToolStripManager.Renderer = new DarkRenderer();

    // ───────────────────────────── containers ─────────────────────────────

    public static void StyleSplit(SplitContainer s)
    {
        s.BackColor = Border; // the splitter bar shows the container colour
        s.Panel1.BackColor = Bg;
        s.Panel2.BackColor = Bg;
        s.SplitterWidth = 3;
        s.BorderStyle = BorderStyle.None;
    }

    // ───────────────────────────── toolstrips ─────────────────────────────

    public static void StyleToolStrip(ToolStrip ts)
    {
        ts.Renderer = new DarkRenderer();
        ts.GripStyle = ToolStripGripStyle.Hidden;
        ts.BackColor = Surface;
        ts.ForeColor = Text;
        ts.Font = UiFont;
        ts.Padding = new Padding(Scale(8), Scale(5), Scale(8), Scale(5));
        foreach (ToolStripItem item in ts.Items) StyleItem(item);
    }

    private static void StyleItem(ToolStripItem item)
    {
        switch (item)
        {
            case ToolStripComboBox cb:
                cb.BackColor = Raised;
                cb.ForeColor = Text;
                cb.FlatStyle = FlatStyle.Flat;
                StyleCombo(cb.ComboBox);
                break;
            case ToolStripTextBox tb:
                tb.BackColor = Raised;
                tb.ForeColor = Text;
                tb.BorderStyle = BorderStyle.FixedSingle;
                break;
            case ToolStripLabel lb:
                lb.ForeColor = Muted;
                break;
            default:
                item.ForeColor = Text;
                break;
        }
        item.Margin = new Padding(Scale(2), item.Margin.Top, Scale(2), item.Margin.Bottom);
    }

    public static void StyleMenu(MenuStrip menu)
    {
        menu.Renderer = new DarkRenderer();
        menu.BackColor = Surface;
        menu.ForeColor = Text;
        menu.Font = UiFont;
        menu.Padding = new Padding(Scale(6), Scale(3), Scale(6), Scale(3));
        foreach (ToolStripItem item in menu.Items)
        {
            if (item is ToolStripMenuItem mi)
            {
                mi.Padding = new Padding(Scale(8), Scale(4), Scale(8), Scale(4));
                StyleDropDown(mi);
            }
        }
    }

    public static void StyleDropDown(ToolStripDropDownItem mi)
    {
        if (mi.DropDown is ToolStripDropDownMenu dm)
        {
            dm.ShowImageMargin = false;
            dm.BackColor = Surface;
            dm.ForeColor = Text;
            dm.Font = UiFont;
        }
        foreach (ToolStripItem child in mi.DropDownItems)
            if (child is ToolStripMenuItem cm) StyleDropDown(cm);
    }

    public static void StyleContextMenu(ContextMenuStrip menu)
    {
        menu.Renderer = new DarkRenderer();
        menu.ShowImageMargin = false;
        menu.BackColor = Surface;
        menu.ForeColor = Text;
        menu.Font = UiFont;
        foreach (ToolStripItem item in menu.Items)
            if (item is ToolStripMenuItem mi) StyleDropDown(mi);
    }

    public static void StyleStatus(StatusStrip status)
    {
        status.Renderer = new DarkRenderer();
        status.SizingGrip = false;
        status.BackColor = Surface;
        status.ForeColor = Muted;
        status.Font = UiFont;
        status.Padding = new Padding(Scale(6), 0, Scale(6), 0);
        foreach (ToolStripItem item in status.Items) item.ForeColor = Muted;
    }

    // ───────────────────────────── inputs ─────────────────────────────

    public static void StyleInput(TextBox t)
    {
        t.BorderStyle = BorderStyle.FixedSingle;
        t.BackColor = Raised;
        t.ForeColor = Text;
        t.Font = InputFont;
    }

    public static void StyleViewer(TextBox t)
    {
        t.BorderStyle = BorderStyle.None;
        t.BackColor = Editor;
        t.ForeColor = Text;
        t.Font = MonoFont;
        DarkScrollbars(t);
    }

    public static void StyleCombo(ComboBox c)
    {
        c.FlatStyle = FlatStyle.Flat;
        c.BackColor = Raised;
        c.ForeColor = Text;
        c.HandleCreated += (_, _) => Native.SetTheme(c.Handle, "DarkMode_CFD");
        if (c.IsHandleCreated) Native.SetTheme(c.Handle, "DarkMode_CFD");
    }

    public static void StyleButton(Button b, bool primary)
    {
        b.FlatStyle = FlatStyle.Flat;
        b.UseVisualStyleBackColor = false;
        b.FlatAppearance.BorderSize = 1;
        b.Padding = new Padding(Scale(10), Scale(3), Scale(10), Scale(3));
        b.Cursor = Cursors.Hand;
        b.Font = primary ? UiFontSemibold : UiFont;
        if (primary)
        {
            b.BackColor = Accent;
            b.ForeColor = OnAccent;
            b.FlatAppearance.BorderColor = Accent;
            b.FlatAppearance.MouseOverBackColor = AccentHover;
            b.FlatAppearance.MouseDownBackColor = Accent;
        }
        else
        {
            b.BackColor = Raised;
            b.ForeColor = Text;
            b.FlatAppearance.BorderColor = Border;
            b.FlatAppearance.MouseOverBackColor = Hover;
            b.FlatAppearance.MouseDownBackColor = Surface;
        }
    }

    public static void StyleCheck(CheckBox c)
    {
        c.FlatStyle = FlatStyle.Flat;
        c.ForeColor = Text;
        c.BackColor = Color.Transparent;
        c.FlatAppearance.BorderColor = Border;
        c.FlatAppearance.CheckedBackColor = Accent;
        c.FlatAppearance.MouseOverBackColor = Hover;
    }

    public static void StyleLabel(Label l, bool muted)
    {
        l.ForeColor = muted ? Muted : Text;
        l.BackColor = Color.Transparent;
    }

    // ───────────────────────────── data controls ─────────────────────────────

    public static void StyleGrid(DataGridView g)
    {
        g.BackgroundColor = Bg;
        g.GridColor = GridLine;
        g.BorderStyle = BorderStyle.None;
        g.EnableHeadersVisualStyles = false;
        g.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
        g.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        g.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        g.ColumnHeadersHeight = UiFont.Height + 16;
        g.RowTemplate.Height = UiFont.Height + 10;
        g.Font = UiFont;

        var head = g.ColumnHeadersDefaultCellStyle;
        head.BackColor = Surface;
        head.ForeColor = Muted;
        head.SelectionBackColor = Surface;
        head.SelectionForeColor = Text;
        head.Font = UiFontSemibold;
        head.Alignment = DataGridViewContentAlignment.MiddleLeft;
        head.Padding = new Padding(Scale(6), 0, Scale(6), 0);

        var cell = g.DefaultCellStyle;
        cell.BackColor = Bg;
        cell.ForeColor = Text;
        cell.SelectionBackColor = Selection;
        cell.SelectionForeColor = Text;
        cell.Padding = new Padding(Scale(6), 0, Scale(6), 0);

        g.AlternatingRowsDefaultCellStyle.BackColor = RowAlt;
        g.AlternatingRowsDefaultCellStyle.ForeColor = Text;
        g.AlternatingRowsDefaultCellStyle.SelectionBackColor = Selection;
        g.AlternatingRowsDefaultCellStyle.SelectionForeColor = Text;

        DarkScrollbars(g);
    }

    public static void StyleTree(TreeView t)
    {
        t.BackColor = Bg;
        t.ForeColor = Text;
        t.LineColor = Border;
        t.BorderStyle = BorderStyle.None;
        t.Font = UiFont;
        t.ItemHeight = UiFont.Height + 8;
        t.Indent = Scale(18);
        t.ShowLines = false;       // required for FullRowSelect
        t.ShowRootLines = true;
        t.FullRowSelect = true;
        t.HotTracking = true;
        t.HandleCreated += (_, _) => Native.StyleTree(t);
        if (t.IsHandleCreated) Native.StyleTree(t);
    }

    // ───────────────────────────── native look ─────────────────────────────

    /// <summary>Gives a control (and any scroll bars it creates later) the dark scroll bar theme.</summary>
    public static void DarkScrollbars(Control root)
    {
        if (root.IsHandleCreated) Native.SetTheme(root.Handle, "DarkMode_Explorer");
        root.HandleCreated += (_, _) => Native.SetTheme(root.Handle, "DarkMode_Explorer");
        root.ControlAdded += (_, e) =>
        {
            if (e.Control is { } child) DarkScrollbars(child);
        };
        foreach (Control child in root.Controls) DarkScrollbars(child);
    }
}

/// <summary>Colours for <see cref="ToolStripProfessionalRenderer"/>: menus, toolbars, status bar, drop-downs.</summary>
internal sealed class DarkColorTable : ProfessionalColorTable
{
    public DarkColorTable() => UseSystemColors = false;

    public override Color ToolStripDropDownBackground => Theme.Surface;
    public override Color MenuBorder => Theme.Border;
    public override Color MenuItemBorder => Theme.Hover;
    public override Color MenuItemSelected => Theme.Hover;
    public override Color MenuItemSelectedGradientBegin => Theme.Hover;
    public override Color MenuItemSelectedGradientEnd => Theme.Hover;
    public override Color MenuItemPressedGradientBegin => Theme.Raised;
    public override Color MenuItemPressedGradientMiddle => Theme.Raised;
    public override Color MenuItemPressedGradientEnd => Theme.Raised;
    public override Color MenuStripGradientBegin => Theme.Surface;
    public override Color MenuStripGradientEnd => Theme.Surface;

    public override Color ToolStripGradientBegin => Theme.Surface;
    public override Color ToolStripGradientMiddle => Theme.Surface;
    public override Color ToolStripGradientEnd => Theme.Surface;
    public override Color ToolStripBorder => Theme.Surface;
    public override Color ToolStripContentPanelGradientBegin => Theme.Bg;
    public override Color ToolStripContentPanelGradientEnd => Theme.Bg;
    public override Color ToolStripPanelGradientBegin => Theme.Bg;
    public override Color ToolStripPanelGradientEnd => Theme.Bg;
    public override Color StatusStripGradientBegin => Theme.Surface;
    public override Color StatusStripGradientEnd => Theme.Surface;

    public override Color ImageMarginGradientBegin => Theme.Surface;
    public override Color ImageMarginGradientMiddle => Theme.Surface;
    public override Color ImageMarginGradientEnd => Theme.Surface;
    public override Color ImageMarginRevealedGradientBegin => Theme.Surface;
    public override Color ImageMarginRevealedGradientMiddle => Theme.Surface;
    public override Color ImageMarginRevealedGradientEnd => Theme.Surface;

    public override Color SeparatorDark => Theme.Border;
    public override Color SeparatorLight => Theme.Border;
    public override Color GripDark => Theme.Border;
    public override Color GripLight => Theme.Border;

    public override Color ButtonSelectedHighlight => Theme.Hover;
    public override Color ButtonSelectedGradientBegin => Theme.Hover;
    public override Color ButtonSelectedGradientMiddle => Theme.Hover;
    public override Color ButtonSelectedGradientEnd => Theme.Hover;
    public override Color ButtonSelectedBorder => Theme.Border;
    public override Color ButtonSelectedHighlightBorder => Theme.Border;
    public override Color ButtonPressedHighlight => Theme.Raised;
    public override Color ButtonPressedGradientBegin => Theme.Raised;
    public override Color ButtonPressedGradientMiddle => Theme.Raised;
    public override Color ButtonPressedGradientEnd => Theme.Raised;
    public override Color ButtonPressedBorder => Theme.Border;
    public override Color ButtonPressedHighlightBorder => Theme.Border;
    public override Color ButtonCheckedHighlight => Theme.Selection;
    public override Color ButtonCheckedGradientBegin => Theme.Selection;
    public override Color ButtonCheckedGradientMiddle => Theme.Selection;
    public override Color ButtonCheckedGradientEnd => Theme.Selection;
    public override Color ButtonCheckedHighlightBorder => Theme.Accent;
    public override Color CheckBackground => Theme.Selection;
    public override Color CheckSelectedBackground => Theme.Selection;
    public override Color CheckPressedBackground => Theme.Selection;

    public override Color OverflowButtonGradientBegin => Theme.Surface;
    public override Color OverflowButtonGradientMiddle => Theme.Surface;
    public override Color OverflowButtonGradientEnd => Theme.Surface;
    public override Color RaftingContainerGradientBegin => Theme.Surface;
    public override Color RaftingContainerGradientEnd => Theme.Surface;
}

internal sealed class DarkRenderer : ToolStripProfessionalRenderer
{
    public DarkRenderer() : base(new DarkColorTable()) => RoundedEdges = false;

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = !e.Item.Enabled ? Theme.Disabled : e.Item.IsOnDropDown ? Theme.Text : e.Item.ForeColor;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = e.Item is { Enabled: false } ? Theme.Disabled : Theme.Muted;
        base.OnRenderArrow(e);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        var item = e.Item;
        if (!item.Enabled) return;
        Color fill = item.Pressed && !item.IsOnDropDown ? Theme.Raised : item.Selected ? Theme.Hover : Color.Empty;
        if (fill == Color.Empty) return;
        var rect = item.IsOnDropDown
            ? new Rectangle(Theme.Scale(3), 1, item.Width - Theme.Scale(6), item.Height - 2)
            : new Rectangle(0, 0, item.Width, item.Height);
        using var brush = new SolidBrush(fill);
        e.Graphics.FillRectangle(brush, rect);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        using var pen = new Pen(Theme.Border);
        var g = e.Graphics;
        if (e.Vertical)
        {
            int x = e.Item.Width / 2;
            g.DrawLine(pen, x, Theme.Scale(4), x, e.Item.Height - Theme.Scale(4));
        }
        else
        {
            int y = e.Item.Height / 2;
            g.DrawLine(pen, Theme.Scale(8), y, e.Item.Width - Theme.Scale(8), y);
        }
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        using var pen = new Pen(Theme.Border);
        var ts = e.ToolStrip;
        var g = e.Graphics;
        if (ts is ToolStripDropDown) g.DrawRectangle(pen, 0, 0, ts.Width - 1, ts.Height - 1);
        else if (ts is StatusStrip) g.DrawLine(pen, 0, 0, ts.Width, 0);
        else if (ts is not MenuStrip) g.DrawLine(pen, 0, ts.Height - 1, ts.Width, ts.Height - 1);
    }
}
