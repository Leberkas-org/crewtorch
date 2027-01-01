using System.Net;
using System.Xml;
using System.Xml.Linq;
using Crewtorch.Core;

namespace Crewtorch.Server.Pictures;

/// <summary>How a look at Steam ended.</summary>
enum Look
{
    Found,
    /// <summary>The player uses the standard picture.</summary>
    None,
    /// <summary>There was no usable answer, which says nothing about the picture.</summary>
    Failed,
    /// <summary>Steam wants fewer requests.</summary>
    Refused,
}

/// <summary>
/// Reads the public profile page, which needs no key but is not documented by Steam. So every surprise only means that
/// there is no picture.
/// </summary>
sealed class SteamPictures(HttpClient http)
{
    public const int MaxImageBytes = 256 * 1024;
    const int MaxPageBytes = 1024 * 1024;
    const string StandardPicture = "fef49e7fa7e1997310d705b2a6158ff8dc1cdfeb";

    public async Task<(Look Look, byte[]? Image)> Find(SteamId player, CancellationToken stop)
    {
        try
        {
            var page = await Load(new($"https://steamcommunity.com/profiles/{player.Text()}/?xml=1"), MaxPageBytes, stop);
            using var reader = XmlReader.Create(new MemoryStream(page), new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            var profile = XElement.Load(reader);
            if (profile.Element("steamID64")?.Value != player.Text()
                || !Uri.TryCreate(profile.Element("avatarFull")?.Value, UriKind.Absolute, out var address)
                || address.Scheme != Uri.UriSchemeHttps || !address.IdnHost.EndsWith(".steamstatic.com", StringComparison.Ordinal))
                return (Look.Failed, null);
            if (address.Segments[^1].StartsWith(StandardPicture, StringComparison.Ordinal)) return (Look.None, null);
            var image = await Load(address, MaxImageBytes, stop);
            return TypeOf(image) is null ? (Look.Failed, null) : (Look.Found, image);
        }
        catch (HttpRequestException e) when (e.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.Forbidden)
        {
            return (Look.Refused, null);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or XmlException || (e is OperationCanceledException && !stop.IsCancellationRequested))
        {
            return (Look.Failed, null);
        }
    }

    /// <returns>Null when it is not an image that Steam uses.</returns>
    public static string? TypeOf(ReadOnlySpan<byte> image) =>
        image.StartsWith<byte>([0xFF, 0xD8, 0xFF]) ? "image/jpeg" : image.StartsWith<byte>([0x89, 0x50, 0x4E, 0x47]) ? "image/png" : null;

    async Task<byte[]> Load(Uri address, int limit, CancellationToken stop)
    {
        using var answer = await http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, stop);
        answer.EnsureSuccessStatusCode();
        await answer.Content.LoadIntoBufferAsync(limit, stop);
        return await answer.Content.ReadAsByteArrayAsync(stop);
    }
}
