using System.Drawing;
using System.Windows.Forms;

namespace DexPanel.Companion;

internal static class Program
{
    private const string ShowSignal = @"Local\DexPanel.Companion.Show";

    /// <param name="args">"--background": start without the window (sign-in autostart).</param>
    [STAThread]
    private static int Main(string[] args)
    {
        var background = args.Contains("--background", StringComparer.OrdinalIgnoreCase);

        // One per user session; starting it again just brings the running window up.
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSignal, out var isFirst);
        if (!isFirst)
        {
            if (!background) show.Set();
            return 0;
        }

#pragma warning disable WFO5001 // dark like the phone (also dialogs, menus and scrollbars)
        Application.SetColorMode(SystemColorMode.Dark);
#pragma warning restore WFO5001
        ApplicationConfiguration.Initialize();
        using var app = new CompanionApp(show, startHidden: background);
        Application.Run(app);
        return 0;
    }
}

/// <summary>
/// The window plus an icon next to the clock (the app keeps running when the window is closed,
/// because the phone's media, volume and Stream Deck pages need it). The work runs on the thread
/// pool (<see cref="AgentLink"/>).
/// </summary>
internal sealed class CompanionApp : ApplicationContext
{
    private readonly NotifyIcon _tray;
    private readonly ContextMenuStrip _menu;
    private readonly Icon _appIcon;
    private readonly MainForm _window;
    private readonly CompanionState _state = new();
    private readonly System.Windows.Forms.Timer _enforce;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _work;
    private readonly AgentLink _link;
    private readonly RegisteredWaitHandle _showWait;
    private bool _hintShown;

    public CompanionApp(EventWaitHandle showSignal, bool startHidden)
    {
        using (var stream = typeof(CompanionApp).Assembly.GetManifestResourceStream("DexPanel.Companion.app.ico"))
            _appIcon = stream is null ? (Icon)SystemIcons.Application.Clone() : new Icon(stream);

        _window = new MainForm(_state, _appIcon);
        _window.VisibleChanged += (_, _) =>
        {
            if (_window.Visible || _window.Exiting || _hintShown) return;
            _hintShown = true;
            _tray!.ShowBalloonTip(4000, "DexPanel keeps running", "The phone still gets music, volume and buttons. Open DexPanel from here or the Start menu.", ToolTipIcon.Info);
        };
        _ = _window.Handle; // create it now so BeginInvoke works while it's hidden

        _menu = new ContextMenuStrip();
        _menu.Items.Add(new ToolStripMenuItem("Open DexPanel", null, (_, _) => _window.ShowOnTop()) { Font = new Font(Control.DefaultFont, FontStyle.Bold) });
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add("Exit", null, (_, _) => ExitThread());
        _tray = new NotifyIcon { Icon = _appIcon, Text = "DexPanel", ContextMenuStrip = _menu, Visible = true };
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) _window.ShowOnTop(); };

        _showWait = ThreadPool.RegisterWaitForSingleObject(showSignal,
            (_, _) => _window.BeginInvoke(_window.ShowOnTop), null, Timeout.Infinite, executeOnlyOnce: false);

        // Keep the panel off if the user turned it off (also after a restart of the PC).
        _enforce = new System.Windows.Forms.Timer { Interval = 20_000 };
        _enforce.Tick += (_, _) => Task.Run(PanelControl.Enforce);
        _enforce.Start();
        Task.Run(PanelControl.Enforce);

        CompanionLog.Write("Started.");
        _link = new AgentLink(
            connected => _window.BeginInvoke(() => SetConnected(connected)),
            info => _window.BeginInvoke(() => _state.SetAgent(info)),
            report => _window.BeginInvoke(() => _state.SetHardware(report)));
        _state.RequestHardware = _link.RequestHardware;
        _work = Task.Run(() => _link.RunAsync(_cts.Token));

        if (!startHidden) _window.Show();
    }

    private void SetConnected(bool connected)
    {
        _state.SetConnected(connected);
        _tray.Text = connected ? "DexPanel: connected" : "DexPanel: waiting for the panel";
    }

    protected override void ExitThreadCore()
    {
        _window.Exiting = true;
        _window.Close();
        _enforce.Stop();
        _showWait.Unregister(null);
        _cts.Cancel();
        try { _work.Wait(TimeSpan.FromSeconds(2)); }
        catch (AggregateException) { }
        _tray.Visible = false;
        base.ExitThreadCore();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tray.Dispose();
            _menu.Dispose();
            _enforce.Dispose();
            _window.Dispose();
            _appIcon.Dispose();
            _cts.Dispose();
            if (_work.IsCompleted) _link.Dispose();
        }
        base.Dispose(disposing);
    }
}
