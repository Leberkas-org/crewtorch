using System.Collections.Immutable;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using Akka.Streams;
using Akka.Streams.Dsl;
using Crewtorch.Client.Files;
using Crewtorch.Protocol;

namespace Crewtorch.Client.Server;

/// <summary>Moves whole files in parts of 4 MB, three at a time.</summary>
public sealed class Transfers(IMaterializer streams)
{
    public const int ChunkSize = 4 * 1024 * 1024;
    const int AtOnce = 3;

    /// <summary>Describes the file for the server. The file must not change any more.</summary>
    public static FileEntry Describe(string path, string sharedName)
    {
        using var file = File.OpenRead(path);
        using var whole = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[(int)Math.Min(ChunkSize, Math.Max(1, file.Length))];
        var chunks = ImmutableList.CreateBuilder<string>();
        int length;
        while ((length = file.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false)) > 0)
        {
            whole.AppendData(buffer, 0, length);
            chunks.Add(Convert.ToHexStringLower(SHA256.HashData(buffer.AsSpan(0, length))));
        }
        return new(sharedName, file.Length, Convert.ToHexStringLower(whole.GetHashAndReset()), chunks.ToImmutable());
    }

    /// <summary>Sends only what the server does not have yet, so it can simply be started again after an interruption.</summary>
    /// <param name="progress">From 0 to 1.</param>
    public async Task Upload(ServerApi api, Guid group, string path, FileEntry entry, Action<double> progress, CancellationToken stop)
    {
        var missing = (await api.MissingChunks(group, entry.Chunks, stop)).ToHashSet();
        var parts = entry.Chunks.Select((hash, index) => (hash, index)).Where(c => missing.Remove(c.hash)).ToList();
        var (done, all) = (entry.Chunks.Count - parts.Count, Math.Max(1, entry.Chunks.Count));
        progress((double)done / all);
        using var file = File.OpenHandle(path);
        await Unwrapped(Source.From(parts)
            .SelectAsyncUnordered(AtOnce, async part =>
            {
                var offset = (long)part.index * ChunkSize;
                var data = new byte[(int)Math.Min(ChunkSize, entry.Size - offset)];
                var length = 0;
                while (length < data.Length)
                {
                    var read = await RandomAccess.ReadAsync(file, data.AsMemory(length), offset + length, stop);
                    if (read == 0) throw new UnexpectedFileException("The copy of the save was cut off.");
                    length += read;
                }
                await api.PutChunk(group, part.hash, data, stop);
                return 1;
            })
            .RunWith(Sink.ForEach<int>(_ => progress((double)++done / all)), streams));
    }

    /// <summary>The file appears under its name only when it is complete and its hash is right.</summary>
    public async Task Download(ServerApi api, Guid group, FileEntry entry, string path, Action<double> progress, CancellationToken stop)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var part = path + ".part";
        var (done, all) = (0, Math.Max(1, entry.Chunks.Count));
        try
        {
            await using (var file = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                file.SetLength(entry.Size); // A full disk shows here and not in the middle.
                await Unwrapped(Source.From(entry.Chunks)
                    .SelectAsync(AtOnce, hash => api.GetChunk(group, hash, stop))
                    .RunWith(Sink.ForEach<byte[]>(data =>
                    {
                        file.Write(data);
                        progress((double)++done / all);
                    }), streams));
                file.Flush(flushToDisk: true);
            }
            if (!SaveFiles.Has(part, entry.Sha256)) throw new ServerUnreachableException("The download was damaged.");
            File.Move(part, path, overwrite: true);
        }
        finally
        {
            SaveFiles.Forget(part);
        }
    }

    /// <summary>A stream reports the reason of its failure inside another exception.</summary>
    static async Task Unwrapped(Task work)
    {
        try
        {
            await work;
        }
        catch (AggregateException e) when (e.Flatten().InnerExceptions is [var reason, ..])
        {
            ExceptionDispatchInfo.Throw(reason);
        }
    }
}
