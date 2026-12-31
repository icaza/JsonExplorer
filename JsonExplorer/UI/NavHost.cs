using System.ComponentModel;

namespace JsonExplorer.UI;

/// <summary>Flat navigation bar: brand on the left, tabs with an accent underline for the selected one.</summary>
internal sealed class NavBar : Control
{
    private readonly List<string> _titles = new();
    private readonly List<Rectangle> _rects = new();
    private int _selected;
    private int _hover = -1;

    public event EventHandler<int>? TabClicked;

    public NavBar()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                 | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        BackColor = Theme.Surface;
        Height = Theme.UiFontSemibold.Height + Theme.Scale(24);
    }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Selected
    {
        get => _selected;
        set
        {
            if (_selected == value) return;
            _selected = value;
            Invalidate();
        }
    }

    public void AddItem(string title)
    {
        _titles.Add(title);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Surface);
        const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
        int pad = Theme.Scale(16);
        int bodyHeight = Height - 1;

        // Brand
        var brandSize = TextRenderer.MeasureText(g, "{ }", Theme.BrandFont, Size.Empty, flags);
        TextRenderer.DrawText(g, "{ }", Theme.BrandFont, new Rectangle(pad, 0, brandSize.Width, bodyHeight), Theme.Accent, flags);
        int x = pad + brandSize.Width + Theme.Scale(8);
        var nameSize = TextRenderer.MeasureText(g, "JSON Explorer", Theme.UiFontSemibold, Size.Empty, flags);
        TextRenderer.DrawText(g, "JSON Explorer", Theme.UiFontSemibold, new Rectangle(x, 0, nameSize.Width, bodyHeight), Theme.Text, flags);
        x += nameSize.Width + Theme.Scale(32);

        // Tabs
        _rects.Clear();
        for (int i = 0; i < _titles.Count; i++)
        {
            bool selected = i == _selected;
            var font = selected ? Theme.UiFontSemibold : Theme.UiFont;
            var size = TextRenderer.MeasureText(g, _titles[i], font, Size.Empty, flags);
            int w = size.Width + Theme.Scale(32);
            var rect = new Rectangle(x, 0, w, bodyHeight);
            _rects.Add(rect);

            if (!selected && i == _hover)
            {
                using var hover = new SolidBrush(Theme.Hover);
                g.FillRectangle(hover, rect);
            }
            TextRenderer.DrawText(g, _titles[i], font, rect, selected ? Theme.Text : Theme.Muted, flags | TextFormatFlags.HorizontalCenter);
            if (selected)
            {
                int bar = Theme.Scale(3);
                using var accent = new SolidBrush(Theme.Accent);
                g.FillRectangle(accent, rect.Left + Theme.Scale(8), bodyHeight - bar, w - Theme.Scale(16), bar);
            }
            x += w + Theme.Scale(2);
        }

        using var line = new Pen(Theme.Border);
        g.DrawLine(line, 0, Height - 1, Width, Height - 1);
    }

    private int HitTest(Point p)
    {
        for (int i = 0; i < _rects.Count; i++)
            if (_rects[i].Contains(p)) return i;
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int h = HitTest(e.Location);
        if (h == _hover) return;
        _hover = h;
        Cursor = h >= 0 ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover == -1) return;
        _hover = -1;
        Cursor = Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button != MouseButtons.Left) return;
        int h = HitTest(e.Location);
        if (h >= 0) TabClicked?.Invoke(this, h);
    }
}

/// <summary>
/// Replacement for TabControl: a <see cref="NavBar"/> on top and one visible page below.
/// Exposes the small part of the TabControl API the window uses (SelectedTab, SelectedIndexChanged).
/// </summary>
internal sealed class NavHost : Panel
{
    private readonly NavBar _bar = new();
    private readonly Panel _body = new() { Dock = DockStyle.Fill };
    private readonly List<Panel> _pages = new();
    private int _selected = -1;

    public event EventHandler? SelectedIndexChanged;

    public NavHost()
    {
        BackColor = Theme.Bg;
        _body.BackColor = Theme.Bg;
        _bar.Dock = DockStyle.Top;
        _bar.TabClicked += (_, i) => SelectedIndex = i;
        // The last control added is docked first (top); the body then fills the rest.
        Controls.Add(_body);
        Controls.Add(_bar);
    }

    public void AddPage(string title, Panel page)
    {
        page.Dock = DockStyle.Fill;
        page.Visible = false;
        _body.Controls.Add(page);
        _pages.Add(page);
        _bar.AddItem(title);
        if (_pages.Count == 1) ShowPage(0, raise: false);
    }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int SelectedIndex
    {
        get => _selected;
        set => ShowPage(value, raise: true);
    }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Panel? SelectedTab
    {
        get => _selected >= 0 ? _pages[_selected] : null;
        set
        {
            int i = value is null ? -1 : _pages.IndexOf(value);
            if (i >= 0) ShowPage(i, raise: true);
        }
    }

    private void ShowPage(int index, bool raise)
    {
        if (index < 0 || index >= _pages.Count || index == _selected) return;
        if (_selected >= 0) _pages[_selected].Visible = false;
        _selected = index;
        _pages[index].Visible = true;
        _bar.Selected = index;
        if (raise) SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
    }
}
