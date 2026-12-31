using JsonExplorer.Core;
using JsonExplorer.UI;
using System.Globalization;

namespace JsonExplorer;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // The UI language is en-US; invariant culture gives the same number/date formats without loading ICU.
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;

        ApplicationConfiguration.Initialize();
#pragma warning disable WFO5001 // experimental in .NET 9/10: dark mode for system-drawn parts (scroll bars, menus, dialogs)
        Application.SetColorMode(SystemColorMode.Dark);
#pragma warning restore WFO5001
        Theme.Install();
        Application.ThreadException += (_, e) => Dialogs.Error(null, "Unexpected error: " + e.Exception.Message);

        var context = new FormsContext();
        string? path = args.Length > 0 && File.Exists(args[0]) ? args[0] : null;
        context.OpenWindow(path);
        Application.Run(context);
    }
}

/// <summary>Keeps the process alive while at least one window is open.</summary>
internal sealed class FormsContext : ApplicationContext
{
    private int _open;

    public MainForm OpenWindow(string? path)
    {
        var form = new MainForm(this);
        _open++;
        form.FormClosed += (_, _) =>
        {
            if (--_open == 0) ExitThread();
        };
        form.Show();
        if (path is not null) form.BeginOpenFile(path);
        return form;
    }

    public MainForm OpenWindow(JsonSource source)
    {
        var form = new MainForm(this);
        _open++;
        form.FormClosed += (_, _) =>
        {
            if (--_open == 0) ExitThread();
        };
        form.Show();
        form.SetDocument(source);
        return form;
    }
}
