using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Crewtorch.Client.Files;

/// <summary>A small file that is always either the old or the new content, whatever happens while it is written.</summary>
public sealed class JsonFile<T>(string path, JsonTypeInfo<T> info) where T : class
{
    string Backup => path + ".bak";

    public string Path => path;

    /// <returns>Null when nothing was ever written.</returns>
    /// <exception cref="InvalidDataException">The file and its backup are damaged. Guessing could lose a save.</exception>
    public T? Read()
    {
        if (!File.Exists(path) && !File.Exists(Backup)) return null;
        return TryRead(path) ?? TryRead(Backup) ?? throw new InvalidDataException($"{path} is damaged.");
    }

    public void Write(T value)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        var next = path + ".tmp";
        using (var file = new FileStream(next, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(file, value, info);
            file.Flush(flushToDisk: true);
        }
        if (File.Exists(path)) File.Replace(next, path, Backup, ignoreMetadataErrors: true);
        else File.Move(next, path);
    }

    T? TryRead(string file)
    {
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllBytes(file), info);
        }
        catch (Exception e) when (e is JsonException or FileNotFoundException)
        {
            return null;
        }
    }
}
