using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;

namespace Crewtorch.Desktop.Platform;

/// <summary>A second start only brings up the window of the first one, because two apps must not work on the same files.</summary>
sealed class OneInstance(string root) : IDisposable
{
    readonly string name = "crewtorch-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(root).ToUpperInvariant())))[..24];
    readonly CancellationTokenSource stopping = new();

    /// <returns>False when no other app answered.</returns>
    public bool ShowOther()
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", name, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(2000);
            return true;
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <param name="show">Called on any thread.</param>
    public void Listen(Action show) => _ = Task.Run(async () =>
    {
        while (!stopping.IsCancellationRequested)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
                await pipe.WaitForConnectionAsync(stopping.Token);
                show();
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(1000);
            }
        }
    });

    public void Dispose() => stopping.Cancel();
}
