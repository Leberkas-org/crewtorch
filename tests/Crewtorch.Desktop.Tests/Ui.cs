using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Crewtorch.Client;
using Crewtorch.Client.Server;
using Crewtorch.Client.Tests;
using Crewtorch.Core;
using Crewtorch.Desktop.Models;
using Crewtorch.Desktop.Platform;
using Crewtorch.Desktop.Views;
using Crewtorch.Protocol;
using Crewtorch.Server.Tests;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Crewtorch.Desktop.Tests;

/// <summary>Runs a test on the UI thread of an app without a screen.</summary>
static class Ui
{
    static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.StartNew(typeof(Start));

    static class Start
    {
        public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseSkia().UseHeadless(new() { UseHeadlessDrawing = false });
    }

    public static Task Run(Func<Task> test) => Session.Dispatch(async () => { await test(); return true; }, default);
    public static Task Run(Action test) => Session.Dispatch(test, default);

    public static async Task Until(Func<bool> fits, string what)
    {
        for (var i = 0; i < 700; i++, await Task.Delay(10)) if (fits()) return;
        throw new TimeoutException("Not reached: " + what);
    }

    /// <summary>For looking at the result: set CREWTORCH_SHOTS to a folder.</summary>
    public static void Shoot(this Window window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame();
        if (Environment.GetEnvironmentVariable("CREWTORCH_SHOTS") is { Length: > 0 } folder) frame!.Save(Path.Combine(folder, name + ".png"), new PngBitmapEncoderOptions());
    }

    /// <summary>Everything behind an open question is disabled, so an enabled button comes first.</summary>
    public static Button? Button(this Window window, string label) => window.GetVisualDescendants().OfType<Button>()
        .OrderByDescending(b => b.IsEffectivelyEnabled).FirstOrDefault(b => b.IsEffectivelyVisible && (b.Content as string == label || (b.Content as TextBlock)?.Text == label));

    public static IEnumerable<string> Shown(this Window window) =>
        window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text)).Select(t => t.Text!);
}

sealed class FakePc : IPc
{
    public (Uri, SteamId, string)? Account { get; set; }
    public Action<Uri>? OnOpen { get; set; }
    public List<Uri> Opened { get; } = [];
    public bool HasGame { get; set; } = true;
    public string? Icon { get; set; }

    public string Name => "ANNA-PC";
    public void Open(Uri page) { Opened.Add(page); OnOpen?.Invoke(page); }
    public bool StartsWithWindows { get; set; }
    public bool IsInstalled(uint steamAppId) => HasGame;
    public string? IconFile(uint steamAppId) => Icon;
    public (Uri Server, SteamId Player, string Token)? SignedIn(ClientFolder folder) => Account;
    public void Remember(ClientFolder folder, Uri server, SignedIn signedIn) => Account = (server, new(ulong.Parse(signedIn.SteamId)), signedIn.Token);
}

sealed class FakeUpdates : IUpdates
{
    public string? Ready { get; set; }
    public Exception? Trouble { get; set; }
    public int Installed { get; private set; }
    public Task<string?> Find(CancellationToken stop) => Trouble is { } trouble ? Task.FromException<string?>(trouble) : Task.FromResult(Ready);
    public void InstallAfterExit() => Installed++;
}

/// <summary>The real app on a test PC, with a window that nobody sees.</summary>
sealed class TestApp : IAsyncDisposable
{
    public TestPc On { get; }
    public FakePc Pc { get; } = new();
    public FakeUpdates Updates { get; } = new();
    public List<Toast> Toasts { get; } = [];
    public bool HasEnded { get; private set; }
    public AppModel Model { get; private set; } = null!;
    public MainWindow Window { get; private set; } = null!;
    ClientFolder folder = null!;

    TestApp(TestPc on) => On = on;

    public static async Task<TestApp> Start(TestPc on, bool isSignedIn = true, string language = "en")
    {
        await on.StopApp(); // The app under test takes the place of the bare client.
        var app = new TestApp(on);
        if (isSignedIn) app.Pc.Account = (new("http://localhost"), on.Player, on.Friend.Token);
        app.Begin(language);
        return app;
    }

    public void Begin(string? language = null, bool isOffline = false)
    {
        folder = new(On.Data);
        if (language is not null) folder.Settings = folder.Settings with { Language = language };
        HasEnded = false;
        Model = new(new(folder, Pc, Updates, [On.Game], On.Clock, a => Avalonia.Threading.Dispatcher.UIThread.Post(a),
            (server, token) => { On.Renew(); if (isOffline) On.Cable.Unplug(); return new(server, token, On.Cable); },
            (api, player) => new(folder, api, player, On.Clock, _ => On.Play, id => id == On.Game.Id ? On.Game : null, new(step => On.OnFileStep?.Invoke(step)), On.Connect, TimeSpan.FromSeconds(1) / TestPc.Speed)));
        Model.Tell += Toasts.Add;
        Model.Ended += () => HasEnded = true;
        Window = new(Model);
        Window.Show();
    }

    public WorldModel World => Model.Worlds.Single();
    public Task Until(Func<bool> fits, string what) => Ui.Until(fits, $"{what}. Notice: {Model.Notice}. Saves: {string.Join(" / ", Model.Worlds.Select(w => $"{w.Title} ({w.Status.Phase}, {w.Status.World?.Hosting})"))}");
    public Task Shows(string title) => Until(() => Model.Worlds.Any(w => w.Title == title), title);

    public async Task Click(string label)
    {
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var button = Window.Button(label) ?? throw new InvalidOperationException($"There is no button \"{label}\". Shown: {string.Join(" | ", Window.Shown())}");
        Assert.True(button.IsEffectivelyEnabled, label + " cannot be clicked.");
        button.Command!.Execute(button.CommandParameter);
        if (button.Command is CommunityToolkit.Mvvm.Input.IAsyncRelayCommand { ExecutionTask: { } running }) await running;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }

    public async Task Stop()
    {
        if (Model.Client is { } client) await client.DisposeAsync();
        Window.IsEnding = true;
        Window.Close();
        folder.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        await Stop();
        await On.DisposeAsync();
    }
}
