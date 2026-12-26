using System.Text.Json;
using PeekLab.Domain;

namespace PeekLab.Panel;

/// <summary>A small file with one JSON object per name, in the user's data folder.</summary>
internal sealed class JsonFile<T>(string path, ILogger log) where T : class
{
    /// <param name="complete">Whether an entry has all its parts.</param>
    public Dictionary<string, T> Load(Func<T, bool> complete)
    {
        if (!File.Exists(path)) return [];
        try
        {
            var all = JsonSerializer.Deserialize<Dictionary<string, T>>(File.ReadAllText(path), Link.Json) ?? [];
            foreach (var (name, entry) in all)
                if (entry is null || !complete(entry)) throw new JsonException($"The entry {name} is not complete.");
            return all;
        }
        catch (JsonException e)
        {
            // The next rep would overwrite the file, and a person may still be able to repair it.
            File.Move(path, path + ".broken", overwrite: true);
            log.LogError("{Path} could not be read, so it starts again. The old file is now {Broken}: {Reason}", path, path + ".broken", e.Message);
            return [];
        }
    }

    public void Save(Dictionary<string, T> all)
    {
        try
        {
            // A crash in the middle must not leave half a file.
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(all, Link.Json));
            File.Move(path + ".tmp", path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log.LogError("{Path} could not be saved: {Reason}", path, e.Message); }
    }
}
