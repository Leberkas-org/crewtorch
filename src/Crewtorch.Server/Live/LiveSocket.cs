using System.Diagnostics;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;
using Crewtorch.Protocol;
using Crewtorch.Server.Auth;

namespace Crewtorch.Server.Live;

static class LiveSocket
{
    const int LargestMessage = 16 * 1024;

    // An app sends a few messages a minute. All connections share one actor, so nobody may keep it busy.
    const int MostMessages = 100;
    static readonly TimeSpan MostMessagesIn = TimeSpan.FromSeconds(10), LongestSend = TimeSpan.FromSeconds(20);

    public static async Task Handle(HttpContext context, Caller caller, LiveUpdates live, IHostApplicationLifetime app)
    {
        if (!context.WebSockets.IsWebSocketRequest) throw ProblemException.Invalid("This address needs a WebSocket.");
        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        // Not disposed, because the actor may still use it. It holds nothing that needs that.
        var cut = new CancellationTokenSource();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, app.ApplicationStopping, cut.Token);
        var messages = Channel.CreateBounded<LiveMessage>(64);
        var connection = new Connection(Guid.NewGuid(), caller.Player, caller.Device, messages.Writer, cut);
        live.Connected(connection);
        try
        {
            var sending = Send(socket, messages.Reader, cut, stop.Token);
            await Task.WhenAny(sending, Receive(socket, connection, live, stop.Token));
            await stop.CancelAsync();
        }
        finally
        {
            live.Disconnected(connection.Id);
            // The other side may already be gone. Then there is nobody left to tell.
            socket.Abort();
        }
    }

    static async Task Send(WebSocket socket, ChannelReader<LiveMessage> messages, CancellationTokenSource cut, CancellationToken stop)
    {
        await foreach (var message in messages.ReadAllAsync(stop))
        {
            using var patience = new CancellationTokenSource(LongestSend);
            using var _ = patience.Token.Register(cut.Cancel);
            await socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(message, ProtocolJson.Default.LiveMessage), WebSocketMessageType.Text, true, stop);
        }
        using var soon = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, soon.Token);
    }

    static async Task Receive(WebSocket socket, Connection connection, LiveUpdates live, CancellationToken stop)
    {
        var buffer = new byte[LargestMessage];
        var (count, since) = (0, Stopwatch.GetTimestamp());
        while (true)
        {
            if (Stopwatch.GetElapsedTime(since) > MostMessagesIn) (count, since) = (0, Stopwatch.GetTimestamp());
            if (++count > MostMessages) return;
            var length = 0;
            ValueWebSocketReceiveResult part;
            do
            {
                if (length == buffer.Length) return;
                part = await socket.ReceiveAsync(buffer.AsMemory(length), stop);
                if (part.MessageType == WebSocketMessageType.Close) return;
                length += part.Count;
            }
            while (!part.EndOfMessage);

            LiveMessage? message;
            try { message = LiveMessage.Read(buffer.AsSpan(0, length)); }
            catch (JsonException) { return; }
            if (message is not null) live.Received(connection, message);
        }
    }
}

/// <summary>Looks regularly for hosts and connections that have gone silent.</summary>
sealed class LiveClock(LiveUpdates live, TimeProvider clock) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5), clock);
        while (await timer.WaitForNextTickAsync(stop)) live.Tick();
    }
}
