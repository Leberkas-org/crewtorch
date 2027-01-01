using System.Diagnostics;

namespace Crewtorch.Server.Tests;

/// <summary>Waits for what has to happen, however slow the machine is. Only a test that would fail anyway waits this long.</summary>
static class Patient
{
    public static readonly TimeSpan Longest = TimeSpan.FromSeconds(90);

    public static CancellationToken Token => new CancellationTokenSource(Longest).Token;

    /// <param name="what">Asked only after the time is over, so it can tell how far it came.</param>
    public static async Task Until(Func<Task<bool>> fits, Func<string> what)
    {
        for (var watch = Stopwatch.StartNew(); !await fits(); await Task.Delay(10))
            if (watch.Elapsed > Longest) throw new TimeoutException("Not reached: " + what());
    }

    public static Task Until(Func<bool> fits, Func<string> what) => Until(() => Task.FromResult(fits()), what);
    public static Task Until(Func<bool> fits, string what) => Until(fits, () => what);
    public static Task Until(Func<Task<bool>> fits, string what) => Until(fits, () => what);
}
