using System.Windows;
using Universal.Core;

namespace Universal;

public partial class App : Application
{
    Host? host; Mutex? single;
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        string? Arg(string n) { var i = Array.IndexOf(e.Args, n); return i >= 0 && i + 1 < e.Args.Length ? e.Args[i + 1] : null; }
        if (Arg("--data") is { } d) Paths.Use(d);
        if (Arg(Input.PadProbe.Flag) is { } seen) { Input.PadProbe.Write(seen); Shutdown(); return; }
        if (int.TryParse(Arg("--guard"), out var ward)) { await Shell.Taskbar.Guard(ward); Shutdown(); return; }
        if (e.Args.Contains("--run-pending")) { var code = await Task.Run(Library.SteamBridge.RunPending); Shutdown(code); return; }

        if (Arg("--scan-report") is { } report)
        {
            // Headless scan that writes what it found and exits. Useful in bug reports.
            var lib = new Library.LibraryService(Settings.Load()); await lib.Scan(!e.Args.Contains("--quick"));
            Json.Save(System.IO.Path.GetFullPath(report), lib.All.Select(x => new { x.Kind, x.Name, x.Source, x.System, target = x.Files?[0].Path ?? x.Launch.Target, versions = x.Files?.Count }), true);
            Shutdown(); return;
        }

        if (int.TryParse(Arg("--wait-for"), out var prev)) try { using var old = System.Diagnostics.Process.GetProcessById(prev); await old.WaitForExitAsync(); } catch (ArgumentException) { }
        if (Arg("--update-to") is { } target) { await Task.Run(() => Upkeep.FinishUpdate(System.IO.Path.GetFullPath(target))); Shutdown(); return; }
        Library.AddOns.Safe = e.Args.Contains("--safe"); var command = Host.ParseCommand(e.Args); var mail = System.IO.Path.Combine(Paths.Data, "command.txt");
        // Versions from before the new name use these too, so the two can't run on the same library at once.
        single = new Mutex(true, "Marquee.Instance." + Util.Hash(Paths.Data), out var first);
        var wake = new EventWaitHandle(false, EventResetMode.AutoReset, "Marquee.Wake." + Util.Hash(Paths.Data));
        if (!first) { if (command != null) System.IO.File.AppendAllText(mail, command + "\n"); wake.Set(); Shutdown(); return; }

        DispatcherUnhandledException += (_, x) => { Log.Error("ui thread", x.Exception); x.Handled = true; };
        TaskScheduler.UnobservedTaskException += (_, x) => { Log.Error("task", x.Exception); x.SetObserved(); };
        AppDomain.CurrentDomain.UnhandledException += (_, x) => { Log.Error("fatal", x.ExceptionObject as Exception); host?.RestoreDesktop(); Thread.Sleep(200); };
        SessionEnding += (_, _) => host?.RestoreDesktop();
        try
        {
            await Task.Run(Store.Swap.Recover); Upkeep.RestoreIfPlanned();
            host = new Host(int.TryParse(Arg("--test-port"), out var p) ? p : 0);
            await host.Start();
            ThreadPool.RegisterWaitForSingleObject(wake, (_, _) => { if (System.IO.File.Exists(mail)) { var c = System.IO.File.ReadAllText(mail); System.IO.File.Delete(mail); foreach (var one in c.Split('\n', StringSplitOptions.RemoveEmptyEntries)) host.Do(one); } else host.GoHome(); }, null, -1, false);
            if (command != null) { await Task.Delay(1500); host.Do(command); }
        }
        catch (Exception x) { Log.Error("startup", x); MessageBox.Show("Universal couldn't start.\n\n" + x.Message, "Universal"); Shutdown(1); }
    }
    protected override void OnExit(ExitEventArgs e) { host?.Dispose(); base.OnExit(e); }
}
