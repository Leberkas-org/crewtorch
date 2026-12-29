using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Threading;
using Crewtorch.Desktop.Models;
using Crewtorch.Desktop.Views;

namespace Crewtorch.Desktop;

public sealed partial class App : Application
{
    static readonly TimeSpan LookAtClock = TimeSpan.FromSeconds(30), LookForUpdates = TimeSpan.FromDays(1);

    /// <summary>Set before the app starts. Without it only the looks are loaded, as in tests.</summary>
    internal static Func<AppModel>? Create { get; set; }
    internal static bool StartInTray { get; set; }

    MainWindow? window;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        base.OnFrameworkInitializationCompleted();
        if (Create is null || ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop) return;
        desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var model = Create();
        window = new(model);
        var tray = new TrayIcon { Icon = new(AssetLoader.Open(new("avares://Crewtorch/Assets/crewtorch.ico"))), ToolTipText = "Crewtorch", IsVisible = true };
        tray.Clicked += (_, _) => BringUp();
        FillMenu(tray, model);
        TrayIcon.SetIcons(this, [tray]);

        model.ShowWindow += BringUp;
        model.Tell += toast => ToastWindow.Show(toast, () => model.Open(toast.World));
        model.PropertyChanged += (_, _) => FillMenu(tray, model);
        model.LanguageChanged += () =>
        {
            // The views take their texts when they are made.
            var old = window;
            var isVisible = old.IsVisible;
            window = new(model) { Position = old.Position, Width = old.Width, Height = old.Height, WindowStartupLocation = WindowStartupLocation.Manual };
            if (isVisible) window.Show();
            (old.IsEnding, _) = (true, 0);
            old.Close();
        };
        model.Ended += () =>
        {
            tray.IsVisible = false;
            ToastWindow.CloseAll();
            window.IsEnding = true;
            desktop.Shutdown();
        };
        DispatcherTimer.Run(() => { model.Tick(); return true; }, LookAtClock);
        DispatcherTimer.Run(() => { _ = model.FindUpdate(); return true; }, LookForUpdates);
        _ = model.FindUpdate();
        if (!StartInTray) window.Show();
    }

    internal void BringUp()
    {
        if (window is null) return;
        window.Show();
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }

    string shownMenu = "";

    /// <summary>Open, the saves hosted here with "Stop hosting", and Quit.</summary>
    void FillMenu(TrayIcon tray, AppModel model)
    {
        var mine = model.Worlds.Where(w => w.Status.IsMine).ToList();
        var state = $"{model.Texts.Language}|{string.Join('|', mine.Select(w => $"{w.Id}{w.Name}{w.Face.Main}{w.Face.Second}{w.Face.IsPossible}"))}";
        if (state == shownMenu) return;
        shownMenu = state;
        var menu = new NativeMenu();
        Add(model.Texts["openApp"], BringUp);
        foreach (var world in mine)
        {
            Add(model.Texts["hostingNow", world.Name], () => model.Open(world.Id));
            var stop = world.Face switch { { Main: Act.StopHosting, IsPossible: true } => world.Main, { Second: Act.StopHosting } => world.Second, _ => null };
            if (stop is not null) Add(stop.Label, () => { BringUp(); stop.Command.Execute(null); });
        }
        menu.Add(new NativeMenuItemSeparator());
        Add(model.Texts["quit"], model.Quit);
        tray.Menu = menu;

        void Add(string text, Action run)
        {
            var item = new NativeMenuItem(text);
            item.Click += (_, _) => run();
            menu.Add(item);
        }
    }
}
