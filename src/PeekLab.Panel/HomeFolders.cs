namespace PeekLab.Panel;

/// <summary>
/// Where PeekLab keeps its files: everything is in .peeklab in the user folder. Up to version 0.2.0 there were two folders directly
/// in the user folder. They are moved at the start, and used where they are for as long as that is not possible.
/// </summary>
public sealed class HomeFolders(string home)
{
    private readonly string _data = Path.Combine(home, ".peeklab", "data"), _server = Path.Combine(home, ".peeklab", "server");
    private readonly string _oldData = Path.Combine(home, "PeekLab-data"), _oldServer = Path.Combine(home, "PeekLab-server");

    public string Data => Directory.Exists(_data) || !Directory.Exists(_oldData) ? _data : _oldData;
    public string Server => Directory.Exists(_server) || !IsServer(_oldServer) ? _server : _oldServer;

    // The folder could also be something else with the same name.
    private static bool IsServer(string folder) => File.Exists(Path.Combine(folder, ".linked")) || Directory.Exists(Path.Combine(folder, "game"));

    /// <param name="note">The file in which the setup writes down the folder. It can be missing, or name the old folder after the move.</param>
    public string FindServer(string note)
    {
        var noted = File.Exists(note) ? File.ReadAllText(note).Trim() : "";
        return noted == "" || string.Equals(Path.TrimEndingDirectorySeparator(noted), _oldServer, StringComparison.OrdinalIgnoreCase) ? Server : noted;
    }

    /// <summary>Moves the old data. Returns what happened, for the log, or null when there was nothing to do.</summary>
    /// <param name="patience">How long to wait for another program that uses the folder, such as an old PeekLab that is just closing.</param>
    public string? MoveData(TimeSpan patience) => Data == _oldData ? Move(_oldData, _data, patience) : null;

    /// <summary>The same for the server. The files that it shares with the game stay shared.</summary>
    public string? MoveServer(TimeSpan patience) => Server == _oldServer ? Move(_oldServer, _server, patience) : null;

    /// <summary>This only renames the folder, so it is quick, and never leaves half of the files behind.</summary>
    private static string Move(string from, string to, TimeSpan patience)
    {
        for (var end = DateTime.UtcNow + patience; ; Thread.Sleep(200))
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                Directory.Move(from, to);
                return $"Moved {from} to {to}";
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (DateTime.UtcNow >= end) return $"{from} could not be moved to {to}, so it stays until the next start: {e.Message}";
            }
        }
    }
}
