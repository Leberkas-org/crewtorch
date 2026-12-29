using Avalonia;
using Avalonia.Threading;
using Crewtorch.Client;
using Crewtorch.Client.Server;
using Crewtorch.Desktop.Models;
using Crewtorch.Desktop.Platform;
using Crewtorch.Games;
using Velopack;

namespace Crewtorch.Desktop;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if (!OperatingSystem.IsWindows()) return 1;
        // Velopack starts the app for a moment while it installs or removes it. It must come first.
        VelopackApp.Build().SetAutoApplyOnStartup(false)
            .OnBeforeUninstallFastCallback(_ => { if (OperatingSystem.IsWindows()) new WindowsPc().StartsWithWindows = false; }).Run();

        var root = Environment.GetEnvironmentVariable("CREWTORCH_DATA") ?? ClientFolder.Default;
        using var one = new OneInstance(root);
        if (Open(root, one) is not { } folder) return 0;
        using (folder)
        {
            var pc = new WindowsPc();
            var updates = new VelopackUpdates(Build.UpdateFeed);
            // The player chose "at the next start", which is now.
            if (updates.IsReady && !(folder.SignedIn() is { } me && folder.For(me.Server, me.Player).IsWorking))
            {
                updates.InstallAfterExit();
                return 0;
            }
            App.StartInTray = args.Contains(WindowsPc.InTray);
            App.Create = () => new AppModel(new(folder, pc, updates, Game.All, TimeProvider.System, action => Dispatcher.UIThread.Post(action),
                (server, token) => new ServerApi(server, token), (api, player) => new CrewClient(folder, api, player)));
            one.Listen(() => Dispatcher.UIThread.Post(() => (Application.Current as App)?.BringUp()));
            return AppBuilder.Configure<App>().UsePlatformDetect().StartWithClassicDesktopLifetime([]);
        }
    }

    /// <returns>Null when another app uses the folder and has shown its window instead.</returns>
    static ClientFolder? Open(string root, OneInstance one)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return new(root);
            }
            catch (IOException) when (attempt < 10)
            {
                // It can also be an app that is just ending, for example for an update.
                if (one.ShowOther()) return null;
                Thread.Sleep(500);
            }
        }
    }
}
