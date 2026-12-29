using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;
using Crewtorch.Core;
using Crewtorch.Protocol;

namespace Crewtorch.Client.Server;

/// <summary>Keeps the live connection open and reconnects with growing pauses.</summary>
public sealed class LiveLine(ServerApi api, Action<LiveMessage> received, Action<bool, Sentence?> connected, TimeProvider clock)
{
    static readonly TimeSpan FirstPause = TimeSpan.FromSeconds(1), LongestPause = TimeSpan.FromSeconds(30), Silence = TimeSpan.FromSeconds(90);
    readonly Channel<LiveMessage> outgoing = Channel.CreateBounded<LiveMessage>(new BoundedChannelOptions(64) { FullMode = BoundedChannelFullMode.DropOldest });

    /// <summary>For tests, which have no real network.</summary>
    internal Func<Uri, CancellationToken, Task<WebSocket>>? Connector { get; init; }

    public void Send(LiveMessage message) => outgoing.Writer.TryWrite(message);

    public async Task Run(CancellationToken stop)
    {
        var pause = FirstPause;
        while (!stop.IsCancellationRequested)
        {
            Sentence? why = null;
            var wasConnected = false;
            try
            {
                using var socket = await Connect(stop);
                using var line = CancellationTokenSource.CreateLinkedTokenSource(stop);
                while (outgoing.Reader.TryRead(out _)) { } // Old reports are worthless.
                wasConnected = true;
                pause = FirstPause;
                connected(true, null);
                var sending = SendAll(socket, line.Token);
                try
                {
                    await await Task.WhenAny(ReceiveAll(socket, line.Token), sending);
                }
                finally
                {
                    await line.CancelAsync();
                    socket.Abort();
                }
            }
            catch (Exception e) when (e is WebSocketException or IOException or HttpRequestException or JsonException or InvalidOperationException
                || (e is OperationCanceledException && !stop.IsCancellationRequested))
            {
                why = new(Say.ServerUnreachable);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            if (!wasConnected && await IsRefused(stop)) why = new(Say.SignInAgain);
            connected(false, why);
            try
            {
                await Task.Delay(pause + TimeSpan.FromMilliseconds(Random.Shared.Next(500)), clock, stop);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            pause = pause * 2 < LongestPause ? pause * 2 : LongestPause;
        }
    }

    async Task<WebSocket> Connect(CancellationToken stop)
    {
        var address = new UriBuilder(new Uri(api.Server, "/v1/live")) { Scheme = api.Server.Scheme == "https" ? "wss" : "ws" }.Uri;
        if (Connector is not null) return await Connector(address, stop);
        var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Authorization", "Bearer " + api.Token);
        using var soon = CancellationTokenSource.CreateLinkedTokenSource(stop);
        soon.CancelAfter(TimeSpan.FromSeconds(15));
        await socket.ConnectAsync(address, soon.Token);
        return socket;
    }

    /// <summary>A WebSocket does not tell why it was refused, so ask in the normal way.</summary>
    async Task<bool> IsRefused(CancellationToken stop)
    {
        try
        {
            await api.Me(stop);
            return false;
        }
        catch (RefusedException e)
        {
            return e.Problem.Status == 401;
        }
        catch (Exception e) when (e is ServerUnreachableException or OperationCanceledException)
        {
            return false;
        }
    }

    async Task SendAll(WebSocket socket, CancellationToken stop)
    {
        await foreach (var message in outgoing.Reader.ReadAllAsync(stop))
            await socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(message, ProtocolJson.Default.LiveMessage), WebSocketMessageType.Text, true, stop);
    }

    async Task ReceiveAll(WebSocket socket, CancellationToken stop)
    {
        var buffer = new byte[64 * 1024];
        using var whole = new MemoryStream();
        while (true)
        {
            // The server pings every 30 seconds. Without a sign of life the connection is dead, even if nobody closed it.
            using var silence = CancellationTokenSource.CreateLinkedTokenSource(stop);
            silence.CancelAfter(Silence);
            var part = await socket.ReceiveAsync(buffer.AsMemory(), silence.Token);
            if (part.MessageType == WebSocketMessageType.Close) return;
            whole.Write(buffer, 0, part.Count);
            if (!part.EndOfMessage) continue;
            var message = LiveMessage.Read(whole.GetBuffer().AsSpan(0, (int)whole.Length));
            whole.SetLength(0);
            if (message is Ping) Send(new Pong());
            else if (message is not null) received(message);
        }
    }
}
