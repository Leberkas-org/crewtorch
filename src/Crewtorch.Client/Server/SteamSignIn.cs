using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Crewtorch.Protocol;

namespace Crewtorch.Client.Server;

/// <summary>Signs in through the browser. Steam's page sends the browser back to a port only this app listens on.</summary>
public static class SteamSignIn
{
    static readonly TimeSpan Patience = TimeSpan.FromMinutes(10);

    public static async Task<SignedIn> Run(ServerApi api, string deviceName, Action<Uri> openBrowser, CancellationToken stop)
    {
        var secret = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        var challenge = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        openBrowser(new Uri(api.Server, $"/v1/auth/start?challenge={challenge}&port={((IPEndPoint)listener.LocalEndpoint).Port}"));

        using var patience = CancellationTokenSource.CreateLinkedTokenSource(stop);
        patience.CancelAfter(Patience);
        while (true)
        {
            using var browser = await listener.AcceptTcpClientAsync(patience.Token);
            if (await ReadCode(browser, patience.Token) is not var (code, language)) continue;
            try
            {
                var signedIn = await api.Exchange(new(code, secret, deviceName), patience.Token);
                await Answer(browser, WebPage.SignInWorked(language), patience.Token);
                return signedIn;
            }
            catch (RefusedException)
            {
                // Somebody else on this PC can call the port too. Only the right code ends the waiting.
                await Answer(browser, WebPage.SignInFailed(language), patience.Token);
            }
        }
    }

    static async Task<(string Code, string Language)?> ReadCode(TcpClient browser, CancellationToken stop)
    {
        using var soon = CancellationTokenSource.CreateLinkedTokenSource(stop);
        soon.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            var buffer = new byte[8192];
            var length = 0;
            while (length < buffer.Length && buffer.AsSpan(0, length).IndexOf("\r\n\r\n"u8) < 0)
            {
                var read = await browser.GetStream().ReadAsync(buffer.AsMemory(length), soon.Token);
                if (read == 0) break;
                length += read;
            }
            const string start = "GET /?code=";
            const string accepts = "Accept-Language:";
            var lines = Encoding.ASCII.GetString(buffer, 0, length).Split("\r\n");
            var line = lines[0];
            if (!line.StartsWith(start, StringComparison.Ordinal)) return null;
            var code = line[start.Length..].Split(' ', '&')[0];
            if (code.Length is 0 or > 128 || !code.All(char.IsAsciiLetterOrDigit)) return null;
            return (code, WebPage.LanguageFor(lines.FirstOrDefault(l => l.StartsWith(accepts, StringComparison.OrdinalIgnoreCase))?[accepts.Length..]));
        }
        catch (Exception e) when (e is IOException || (e is OperationCanceledException && !stop.IsCancellationRequested))
        {
            return null;
        }
    }

    static async Task Answer(TcpClient browser, WebPage page, CancellationToken stop)
    {
        var body = Encoding.UTF8.GetBytes(page.Html);
        var head = $"HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n"
            + string.Concat(page.Headers.Select(h => $"{h.Name}: {h.Value}\r\n")) + "\r\n";
        try
        {
            await browser.GetStream().WriteAsync((byte[])[.. Encoding.ASCII.GetBytes(head), .. body], stop);
        }
        catch (IOException)
        {
            // The page was closed. Signing in worked anyway.
        }
    }
}
