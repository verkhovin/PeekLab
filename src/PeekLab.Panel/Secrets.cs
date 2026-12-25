using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PeekLab.Panel;

/// <summary>The secret of the page, created at the first start. The plugin gets its own for each start of the server.</summary>
public sealed record Secrets(string PageKey)
{
    public static Secrets LoadOrCreate(string dataDir)
    {
        var path = Path.Combine(dataDir, "secrets.json");
        if (File.Exists(path) && JsonSerializer.Deserialize<Secrets>(File.ReadAllText(path)) is { PageKey.Length: >= 32 } old) return old;
        Directory.CreateDirectory(dataDir);
        var secrets = new Secrets(NewKey());
        File.WriteAllText(path, JsonSerializer.Serialize(secrets));
        return secrets;
    }

    public static string NewKey() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    /// <summary>Takes the same time for every wrong key, so that it cannot be guessed letter by letter.</summary>
    public static bool Same(string? given, string expected) =>
        given is not null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(expected));
}
