using System.Diagnostics;
using System.Runtime.InteropServices;

namespace JsonExplorer.UI;

internal static class Native
{
    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hWnd, string? appName, string? idList);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hWnd, int attribute, ref int value, int size);

    [DllImport("kernel32.dll")]
    private static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr min, IntPtr max);

    /// <summary>Flicker-free tree view with the modern Explorer look.</summary>
    public static void StyleTree(TreeView tree)
    {
        const int TVM_SETEXTENDEDSTYLE = 0x1100 + 44;
        const int TVS_EX_DOUBLEBUFFER = 0x0004;
        try
        {
            SendMessage(tree.Handle, TVM_SETEXTENDEDSTYLE, TVS_EX_DOUBLEBUFFER, TVS_EX_DOUBLEBUFFER);
            SetWindowTheme(tree.Handle, "DarkMode_Explorer", null);
        }
        catch (Exception) { /* purely cosmetic */ }
    }

    /// <summary>Applies a visual-style class (for example "DarkMode_Explorer" or "DarkMode_CFD") to a control.</summary>
    public static void SetTheme(IntPtr handle, string theme)
    {
        try { SetWindowTheme(handle, theme, null); }
        catch (Exception) { /* purely cosmetic */ }
    }

    /// <summary>Dark (or light) title bar on Windows 10 20H1+ and Windows 11.</summary>
    public static void SetImmersiveDarkMode(IntPtr handle, bool dark)
    {
        try
        {
            int on = dark ? 1 : 0;
            // 20 = DWMWA_USE_IMMERSIVE_DARK_MODE (Windows 10 build 18985+); 19 was used by earlier insider builds.
            if (DwmSetWindowAttribute(handle, 20, ref on, sizeof(int)) != 0)
                DwmSetWindowAttribute(handle, 19, ref on, sizeof(int));
        }
        catch (Exception) { /* older Windows: keep the default title bar */ }
    }

    /// <summary>Hands unused pages back to the OS (used after loading, closing, and on minimise).</summary>
    public static void TrimWorkingSet()
    {
        try
        {
            using var p = Process.GetCurrentProcess();
            SetProcessWorkingSetSize(p.Handle, -1, -1);
        }
        catch (Exception) { /* not critical */ }
    }

    public static long WorkingSetBytes()
    {
        using var p = Process.GetCurrentProcess();
        return p.WorkingSet64;
    }
}

/// <summary>A DataGridView with double buffering (smooth scrolling in virtual mode).</summary>
internal sealed class BufferedGrid : DataGridView
{
    public BufferedGrid()
    {
        DoubleBuffered = true;
        AllowUserToAddRows = false;
        AllowUserToDeleteRows = false;
        AllowUserToResizeRows = false;
        ReadOnly = true;
        RowHeadersVisible = false;
        MultiSelect = true;
        SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        BackgroundColor = Theme.Bg;
        BorderStyle = BorderStyle.None;
        CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        VirtualMode = true;
        ShowCellToolTips = false;
        StandardTab = true;
    }

    /// <summary>Indexes of selected grid rows without materialising row objects.</summary>
    public List<int> SelectedRowIndexes()
    {
        var list = new List<int>();
        int n = RowCount;
        for (int i = 0; i < n; i++)
            if ((Rows.GetRowState(i) & DataGridViewElementStates.Selected) != 0) list.Add(i);
        return list;
    }

    public DataGridViewTextBoxColumn AddTextColumn(string header, int width, bool right = false, bool programmaticSort = true)
    {
        var c = new DataGridViewTextBoxColumn
        {
            HeaderText = header,
            Width = width,
            SortMode = programmaticSort ? DataGridViewColumnSortMode.Programmatic : DataGridViewColumnSortMode.NotSortable,
            MinimumWidth = 30,
            ReadOnly = true,
        };
        if (right)
        {
            c.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            c.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleRight;
        }
        Columns.Add(c);
        return c;
    }
}

internal static class SplitHelper
{
    /// <summary>
    /// Sets the splitter once the container has a real size (a SplitContainer starts at 50 px, and tab pages
    /// that were never shown are not laid out yet, so the first usable SizeChanged is the right moment).
    /// </summary>
    public static void SetupSplit(SplitContainer s, double fraction)
    {
        EventHandler? handler = null;
        handler = (_, _) =>
        {
            int total = s.Orientation == Orientation.Horizontal ? s.Height : s.Width;
            if (total < 240) return;
            s.SizeChanged -= handler;
            try { s.SplitterDistance = Math.Max(60, (int)(total * fraction)); }
            catch (ArgumentException) { /* window too small; keep the default */ }
            catch (InvalidOperationException) { }
        };
        s.SizeChanged += handler;
    }
}

internal static class Dialogs
{
    public static void Error(IWin32Window? owner, string message) =>
        Message(owner, message, "!", Theme.Error, yesNo: false);

    public static void Info(IWin32Window? owner, string message) =>
        Message(owner, message, "i", Theme.Accent, yesNo: false);

    public static bool Confirm(IWin32Window? owner, string message) =>
        Message(owner, message, "?", Theme.Accent, yesNo: true) == DialogResult.Yes;

    /// <summary>The standard MessageBox ignores the dark theme, so the app uses its own small dialog.</summary>
    private static DialogResult Message(IWin32Window? owner, string message, string glyph, Color glyphColor, bool yesNo)
    {
        using var f = NewDialog("JSON Explorer");
        f.MinimumSize = new Size(Theme.Scale(360), 0);

        var icon = new Label
        {
            Text = glyph,
            AutoSize = false,
            Size = new Size(Theme.Scale(36), Theme.Scale(36)),
            Location = new Point(Theme.Scale(20), Theme.Scale(20)),
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Segoe UI Semibold", 14f),
            ForeColor = glyphColor,
            BackColor = Theme.Raised,
        };
        // Measured explicitly: an AutoSize label has no reliable size before its handle exists.
        var measured = TextRenderer.MeasureText(message, f.Font, new Size(Theme.Scale(560), int.MaxValue),
            TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl);
        var text = new Label
        {
            Text = message,
            AutoSize = false,
            UseMnemonic = false,
            Size = new Size(measured.Width + Theme.Scale(8), measured.Height + Theme.Scale(8)),
            Location = new Point(Theme.Scale(72), Theme.Scale(22)),
            ForeColor = Theme.Text,
            BackColor = Color.Transparent,
        };
        f.Controls.Add(icon);
        f.Controls.Add(text);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            Height = Theme.Scale(54),
            Padding = new Padding(Theme.Scale(16), Theme.Scale(10), Theme.Scale(16), Theme.Scale(10)),
            BackColor = Theme.Surface,
        };
        Button Make(string caption, DialogResult result, bool primary)
        {
            var b = new Button { Text = caption, DialogResult = result, Size = new Size(Theme.Scale(88), Theme.Scale(32)) };
            Theme.StyleButton(b, primary);
            return b;
        }
        Button first, second = null!;
        if (yesNo) { first = Make("No", DialogResult.No, false); second = Make("Yes", DialogResult.Yes, true); }
        else first = Make("OK", DialogResult.OK, true);
        // Right-to-left flow: the first control added sits at the far right.
        if (yesNo) { buttons.Controls.Add(first); buttons.Controls.Add(second); f.AcceptButton = second; f.CancelButton = first; }
        else { buttons.Controls.Add(first); f.AcceptButton = first; f.CancelButton = first; }
        f.Controls.Add(buttons);

        int width = Math.Max(f.MinimumSize.Width, text.Right + Theme.Scale(28));
        int height = Math.Max(text.Bottom, icon.Bottom) + Theme.Scale(24) + buttons.Height;
        f.ClientSize = new Size(width, height);
        return f.ShowDialog(owner);
    }

    public static string? Prompt(IWin32Window? owner, string title, string label, string initial = "")
    {
        using var f = NewDialog(title);
        int w = Theme.Scale(560);
        f.ClientSize = new Size(w + Theme.Scale(40), Theme.Scale(150));

        var lbl = new Label
        {
            Text = label,
            AutoSize = false,
            UseMnemonic = false,
            ForeColor = Theme.Text,
            BackColor = Color.Transparent,
            Left = Theme.Scale(20),
            Top = Theme.Scale(16),
            Width = w,
            Height = Theme.Scale(34),
        };
        var box = new TextBox { Left = Theme.Scale(20), Top = Theme.Scale(54), Width = w, Text = initial };
        Theme.StyleInput(box);
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Left = w + Theme.Scale(20) - Theme.Scale(184), Top = Theme.Scale(98), Size = new Size(Theme.Scale(88), Theme.Scale(32)) };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Left = w + Theme.Scale(20) - Theme.Scale(88), Top = Theme.Scale(98), Size = new Size(Theme.Scale(88), Theme.Scale(32)) };
        Theme.StyleButton(ok, true);
        Theme.StyleButton(cancel, false);
        f.Controls.AddRange(new Control[] { lbl, box, ok, cancel });
        f.AcceptButton = ok;
        f.CancelButton = cancel;
        f.Shown += (_, _) => { box.Focus(); box.SelectAll(); };
        return f.ShowDialog(owner) == DialogResult.OK ? box.Text : null;
    }

    private static Form NewDialog(string title)
    {
        var f = new Form
        {
            Text = title,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            ShowInTaskbar = false,
            Font = Theme.UiFont,
            BackColor = Theme.Bg,
            ForeColor = Theme.Text,
        };
        f.HandleCreated += (_, _) => Native.SetImmersiveDarkMode(f.Handle, true);
        return f;
    }

    public static string FormatBytes(long b)
    {
        if (b < 1024) return b + " B";
        double v = b;
        string[] u = { "KB", "MB", "GB", "TB" };
        int i = -1;
        while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
        return v.ToString(v < 10 ? "0.00" : v < 100 ? "0.0" : "0", System.Globalization.CultureInfo.InvariantCulture) + " " + u[i];
    }
}
