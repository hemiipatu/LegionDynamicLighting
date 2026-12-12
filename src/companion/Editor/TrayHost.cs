using WinForms = System.Windows.Forms;

namespace LegionLightingProfiles.Editor;

/// <summary>
/// Stands in for the WinForms tray app: its message loop stays on the main thread, and
/// WinUI gets a thread of its own the first time the editor is opened.
/// </summary>
internal static class TrayHost
{
    private static App? _app;
    private static Thread? _thread;

    public static void Run(Options options)
    {
        using var context = new WinForms.ApplicationContext();
        WinForms.NotifyIcon? icon = null;
        if (options.HostTest)
        {
            Test(options, context);
        }
        else
        {
            var menu = new WinForms.ContextMenuStrip();
            menu.Items.Add("Edit profiles...", null, (_, _) => Open(options));
            menu.Items.Add("Exit", null, (_, _) => context.ExitThread());
            icon = new WinForms.NotifyIcon
            {
                Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!),
                Text = "Legion Lighting Profiles (editor prototype)",
                ContextMenuStrip = menu,
                Visible = true,
            };
            icon.DoubleClick += (_, _) => Open(options);
        }
        WinForms.Application.Run(context);
        icon?.Dispose();
        Stop();
    }

    private static void Open(Options options, Action<App>? started = null)
    {
        if (_app is { } app)
        {
            app.Queue.TryEnqueue(app.OpenEditor);
            return;
        }
        if (_thread is not null)
            return; // still starting
        _thread = new Thread(() => Program.RunWinUI(options, openNow: false, a =>
        {
            _app = a;
            started?.Invoke(a);
            a.OpenEditor();
        })) { Name = "Editor" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }

    private static void Stop()
    {
        _app?.Queue.TryEnqueue(() => _app.Exit());
        _thread?.Join(5000);
    }

    /// <summary>Opens and closes the editor three times while checking the WinForms loop keeps running.</summary>
    private static void Test(Options options, WinForms.ApplicationContext context)
    {
        const int Rounds = 3;
        var ticks = 0;
        var round = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var beat = new WinForms.Timer { Interval = 50 };
        beat.Tick += (_, _) => ticks++;
        beat.Start();

        var step = new WinForms.Timer { Interval = 2000 };
        var open = false;
        step.Tick += (_, _) =>
        {
            if (open)
            {
                _app!.Queue.TryEnqueue(_app.CloseEditor);
                open = false;
                return;
            }
            if (round == Rounds)
            {
                options.Write($"Host test: {Rounds} rounds done, {ticks} WinForms ticks in {clock.ElapsedMilliseconds} ms");
                step.Stop();
                context.ExitThread();
                return;
            }
            round++;
            var n = round;
            options.Write($"Host test: opening, round {n}");
            Open(options, app => app.EditorClosed += () => options.Write("Host test: editor closed"));
            open = true;
        };
        step.Start();
    }
}
