using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Akka.Actor;
using Akka.Hosting;
using Akka.Streams;
using Akka.Streams.Dsl;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Velopack;
using Velopack.Sources;

namespace AotApp;

// Settings come from spike.txt next to the installed app's root, because an updated app restarts without our environment.
static class Program
{
    static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CrewtorchSpikeData");

    [STAThread]
    static void Main(string[] args)
    {
        VelopackApp.Build().Run();
        Directory.CreateDirectory(Root);
        AppBuilder.Configure<App>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);
    }

    public static void Log(string line) =>
        File.AppendAllText(Path.Combine(Root, "log.txt"), $"{typeof(Program).Assembly.GetName().Version!.ToString(3)} {line}{Environment.NewLine}");

    public static string? Setting(int line)
    {
        var file = Path.Combine(Root, "spike.txt");
        return File.Exists(file) ? File.ReadLines(file).ElementAtOrDefault(line) : null;
    }
}

sealed class App : Application
{
    public override void Initialize() => Styles.Add(new FluentTheme());

    public override void OnFrameworkInitializationCompleted()
    {
        var text = new TextBlock { Margin = new Thickness(24), Text = "Running" };
        var desktop = (IClassicDesktopStyleApplicationLifetime)ApplicationLifetime!;
        desktop.MainWindow = new Window { Title = "Crewtorch spike", Width = 480, Height = 240, Content = text };
        desktop.MainWindow.Opened += async (_, _) =>
        {
            foreach (var (name, check) in new (string, Func<Task<string>>)[] { ("streams", Checks.Streams), ("websocket", Checks.Socket), ("update", Checks.Update) })
            {
                string result;
                try { result = await check(); }
                catch (Exception e) { result = "FAIL " + e; }
                Program.Log($"{name}: {result}");
                text.Text += $"\n{name}: {result}";
            }
            await Task.Delay(1500);
            Dispatcher.UIThread.Post(() => desktop.Shutdown());
        };
        base.OnFrameworkInitializationCompleted();
    }
}

sealed record Hash(int Blocks);
sealed class HashActor : ReceiveActor
{
    public HashActor() => Receive<Hash>(message =>
        Source.From(Enumerable.Range(0, message.Blocks))
            .SelectAsync(3, i => Task.Run(() => SHA256.HashData(BitConverter.GetBytes(i))))
            .Async()
            .RunWith(Sink.Aggregate<byte[], int>(0, (count, hash) => count + hash.Length), Context.Materializer())
            .PipeTo(Sender));
}

record Ping(string Text, int Number);
[JsonSerializable(typeof(Ping))]
partial class SpikeJson : JsonSerializerContext;

static class Checks
{
    public static async Task<string> Streams()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Services.AddAkka("spike", (akka, _) => akka.WithActors((system, registry) =>
            registry.Register<HashActor>(system.ActorOf(Props.Create(() => new HashActor()), "hash"))));
        using var host = builder.Build();
        await host.StartAsync();
        var bytes = await host.Services.GetRequiredService<IRequiredActor<HashActor>>().ActorRef.Ask<int>(new Hash(1000), TimeSpan.FromSeconds(10));
        await host.StopAsync();
        return bytes == 32000 ? "OK" : $"FAIL {bytes}";
    }

    public static async Task<string> Socket()
    {
        if (Program.Setting(0) is not { Length: > 0 } url) return "SKIPPED";
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var socket = new ClientWebSocket();
        await socket.ConnectAsync(new Uri(url), timeout.Token);
        var sent = new Ping("torch", 42);
        await socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(sent, SpikeJson.Default.Ping), WebSocketMessageType.Text, true, timeout.Token);
        var buffer = new byte[1024];
        var received = await socket.ReceiveAsync(buffer, timeout.Token);
        return JsonSerializer.Deserialize(buffer.AsSpan(0, received.Count), SpikeJson.Default.Ping) == sent ? "OK" : "FAIL";
    }

    public static async Task<string> Update()
    {
        if (Program.Setting(1) is not { Length: > 0 } feed) return "SKIPPED";
        var updates = new UpdateManager(new SimpleFileSource(new DirectoryInfo(feed)));
        if (!updates.IsInstalled) return "SKIPPED not installed";
        if (await updates.CheckForUpdatesAsync() is not { } update) return $"OK up to date at {updates.CurrentVersion}";
        await updates.DownloadUpdatesAsync(update);
        Program.Log($"update: installing {update.TargetFullRelease.Version}");
        updates.ApplyUpdatesAndRestart(update.TargetFullRelease);
        return "restarting";
    }
}
