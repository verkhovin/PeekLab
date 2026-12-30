namespace PeekLab.Panel;

/// <summary>
/// Where PeekLab keeps its files: everything is in .peeklab in the user folder. Only the server is in .peeklab on the drive of the
/// game, when that is another one. Up to version 0.2.0 the folders were called PeekLab-data and PeekLab-server, without .peeklab
/// around them. They are moved at the start, and used where they are for as long as that is not possible.
/// </summary>
/// <param name="driveOf">For tests, which have only one drive.</param>
public sealed class HomeFolders(string home, Func<string, string?>? driveOf = null)
{
    private readonly string _data = Path.Combine(home, ".peeklab", "data"), _server = Path.Combine(home, ".peeklab", "server");
    private readonly string _oldData = Path.Combine(home, "PeekLab-data"), _oldServer = Path.Combine(home, "PeekLab-server");

    public string Data => Directory.Exists(_data) || !Directory.Exists(_oldData) ? _data : _oldData;
    public string Server => Current(_oldServer, _server);
    public static string ServerOn(string drive) => Current(OldServerOn(drive), NewServerOn(drive));

    private static string OldServerOn(string drive) => Path.Combine(drive, "PeekLab-server");
    private static string NewServerOn(string drive) => Path.Combine(drive, ".peeklab", "server");
    private static string Current(string old, string now) => Directory.Exists(now) || !IsServer(old) ? now : old;
    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    // The folder could also be something else with the same name.
    private static bool IsServer(string folder) => File.Exists(Path.Combine(folder, ".linked")) || Directory.Exists(Path.Combine(folder, "game"));

    /// <param name="note">The file in which the setup writes down the folder. It can be missing, or name the old folder after the move.</param>
    public string FindServer(string note)
    {
        var noted = File.Exists(note) ? File.ReadAllText(note).Trim() : "";
        if (noted == "" || Same(Path.TrimEndingDirectorySeparator(noted), _oldServer)) return Server;
        return OtherDrive(noted) is { } drive ? ServerOn(drive) : noted;
    }

    /// <summary>The drive, when this is the old folder that PeekLab itself chose there. Folders that a person chose stay.</summary>
    private string? OtherDrive(string server)
    {
        Func<string, string?> of = driveOf ?? Path.GetPathRoot;
        return of(server) is { Length: > 0 } drive && !Same(drive, of(home)) && Same(Path.TrimEndingDirectorySeparator(server), OldServerOn(drive)) ? drive : null;
    }

    /// <summary>Moves the old data. Returns what happened, for the log, or null when there was nothing to do.</summary>
    /// <param name="patience">How long to wait for another program that uses the folder, such as an old PeekLab that is just closing.</param>
    public string? MoveData(TimeSpan patience) => Data == _oldData ? Move(_oldData, _data, patience) : null;

    /// <summary>The same for the server. The files that it shares with the game stay shared.</summary>
    /// <param name="note">See <see cref="FindServer"/>.</param>
    public IReadOnlyList<string> MoveServer(string note, TimeSpan patience)
    {
        var log = new List<string>();
        if (Server == _oldServer) log.Add(Move(_oldServer, _server, patience));
        var used = FindServer(note);
        if (OtherDrive(used) is { } drive) log.Add(Move(used, NewServerOn(drive), patience));
        return log;
    }

    /// <summary>Makes a folder. A new .peeklab around it is hidden, which the dot alone does not do on Windows. When a person shows it, it stays so.</summary>
    public static void Create(string folder)
    {
        var ours = new DirectoryInfo(folder);
        while (ours is not null && ours.Name != ".peeklab") ours = ours.Parent;
        var isNew = ours is { Exists: false };
        Directory.CreateDirectory(folder);
        if (isNew && OperatingSystem.IsWindows()) File.SetAttributes(ours!.FullName, FileAttributes.Directory | FileAttributes.Hidden);
    }

    /// <summary>This only renames the folder, so it is quick, and never leaves half of the files behind.</summary>
    private static string Move(string from, string to, TimeSpan patience)
    {
        for (var end = DateTime.UtcNow + patience; ; Thread.Sleep(200))
        {
            try
            {
                Create(Path.GetDirectoryName(to)!);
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
