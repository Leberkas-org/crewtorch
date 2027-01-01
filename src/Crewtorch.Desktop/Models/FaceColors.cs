using System.Collections.Immutable;
using System.Globalization;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Crewtorch.Protocol;

namespace Crewtorch.Desktop.Models;

/// <summary>A color for everybody, so that friends with the same first letter are easy to tell apart.</summary>
public static class FaceColors
{
    /// <summary>A white letter is readable on all of them, in the light and in the dark look.</summary>
    public static ImmutableArray<IBrush> All { get; } =
    [
        .. new[] { 0xB3402E, 0x1F74A8, 0x4E7A1E, 0x7350BD, 0xA65300, 0x0F7A7A, 0xB53A78, 0x3F5FC0, 0x766600, 0x1E7D4F, 0x9C44A8, 0x6B5B4E }
            .Select(c => new ImmutableSolidColorBrush(Color.FromUInt32(0xFF000000 | (uint)c))),
    ];

    /// <summary>
    /// The SteamID64 decides, and is the same on every PC. Whoever joined earlier keeps the color when two would get the same.
    /// </summary>
    public static ImmutableDictionary<string, IBrush> Of(Group crew)
    {
        var colors = ImmutableDictionary.CreateBuilder<string, IBrush>();
        var free = Enumerable.Range(0, All.Length).ToHashSet();
        foreach (var id in crew.Members.Select(m => m.Player.SteamId))
        {
            if (free.Count == 0) free = [.. Enumerable.Range(0, All.Length)];
            // Steam counts its ids up, so the bits are mixed first. string.GetHashCode is different in every run.
            var number = ulong.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;
            var place = (int)(unchecked(number * 0x9E3779B97F4A7C15) >> 32) & int.MaxValue;
            while (!free.Contains(place % All.Length)) place = place % All.Length + 1;
            free.Remove(place % All.Length);
            colors[id] = All[place % All.Length];
        }
        return colors.ToImmutable();
    }
}
