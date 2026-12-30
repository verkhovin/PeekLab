namespace PeekLab.Panel;

public enum OnlyTask { None, Setup, Deploy }

/// <summary>Set on the command line, for example --Port 27421. Nothing here can be changed over the web.</summary>
public sealed class PanelOptions
{
    private HomeFolders Folders => new(HomeDir);
    private string? _data, _server;

    /// <summary>The folder that gets .peeklab. For tests, because Windows always names the real user folder.</summary>
    public string HomeDir { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public int Port { get; set; } = 27420;
    public int GamePort { get; set; } = 27015;
    /// <summary>Arenas, presets and secrets of the user. Updates never touch it.</summary>
    public string DataDir
    {
        get => _data ??= Folders.Data;
        set => (_data, _dataDirIsFixed) = (value, true);
    }
    private bool _dataDirIsFixed;
    /// <summary>The CS2 server. Without one on the command line, it is where the setup put it.</summary>
    public string ServerDir
    {
        get => _server ??= Folders.FindServer(ServerNote);
        set => (_server, ServerDirIsFixed) = (Path.GetFullPath(value), true);
    }
    public bool ServerDirIsFixed { get; private set; }
    /// <summary>The CS2 of the user. Normally found through Steam.</summary>
    public string? GameDir { get; set; }

    // A release has everything in this folder next to the program.
    private static readonly string Files = Path.Combine(AppContext.BaseDirectory, "files");
    /// <summary>What the setup puts on the server. It looks like game/csgo.</summary>
    public string FilesDir { get; set; } = Path.Combine(Files, "server");
    /// <summary>The plugins of others that the server needs.</summary>
    public string PackagesFile { get; set; } = Path.Combine(Files, "versions.json");
    /// <summary>Has their zips. What is missing here is downloaded.</summary>
    public string PackagesDir { get; set; } = Path.Combine(Files, "packages");
    public string ContentDir { get; set; } = Path.Combine(Files, "server", "addons", "counterstrikesharp", "plugins", "PeekLab.Core", "content");
    /// <summary>For developers: the editor changes the built-in arenas themselves, in ContentDir. Players get copies.</summary>
    public bool EditBuiltIn { get; set; }
    public string WebDir { get; set; } = Path.Combine(Files, "web");
    /// <summary>Do only this in the console, without a page.</summary>
    public OnlyTask Only { get; set; }
    /// <summary>Show an icon by the clock and write the log to a file, because there is no console.</summary>
    public bool Tray { get; set; }
#if NO_CONSOLE
        = true;
#endif
    /// <summary>Look for a new version at the start, and install it. Copies that were built from the source never do.</summary>
    public bool Updates { get; set; } = true;
    /// <summary>Where the releases are. For tests.</summary>
    public string ReleasesUrl { get; set; } = "https://api.github.com/repos/verkhovin/PeekLab";
    /// <summary>Only used by <see cref="Setup.Updater"/>: the old PeekLab.exe that this one has to replace.</summary>
    public string? InstallTo { get; set; }
    /// <summary>Extra console commands for the CS2 server, for tests.</summary>
    public string ServerArgs { get; set; } = "";
    public bool OpenBrowser { get; set; } = true;
    public TimeSpan StartLimit { get; set; } = TimeSpan.FromMinutes(3);
    /// <summary>With an icon by the clock, PeekLab ends after this time without an open page and without a player.</summary>
    public TimeSpan IdleLimit { get; set; } = TimeSpan.FromMinutes(5);
    /// <summary>The server stops when the player has been gone for this time. Long enough to connect again.</summary>
    public TimeSpan LeaveLimit { get; set; } = TimeSpan.FromSeconds(20);
    /// <summary>The same after another map was loaded, because the game of the player loads it too and seems gone until then.</summary>
    public TimeSpan LeaveLimitNewMap { get; set; } = TimeSpan.FromMinutes(3);
    /// <summary>How long loading another map may take.</summary>
    public TimeSpan MapLimit { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>Where the server goes when the game is on the drive of the user folder.</summary>
    public string HomeServer => Folders.Server;
    private string ServerNote => Path.Combine(DataDir, "server-folder.txt");

    public static PanelOptions FromCommandLine(string[] args)
    {
        var given = new ConfigurationBuilder().AddCommandLine(args).Build();
        var options = given.Get<PanelOptions>() ?? new();
        // Get sets every property, also those that nobody gave. Such a folder is not fixed.
        if (given[nameof(DataDir)] is null) (options._data, options._dataDirIsFixed) = (null, false);
        if (given[nameof(ServerDir)] is null) (options._server, options.ServerDirIsFixed) = (null, false);
        return options;
    }

    /// <summary>For the setup, when the game is on another drive.</summary>
    public void UseServer(string folder) => _server = folder;

    /// <summary>Everything finds the server through this, also the scripts.</summary>
    public void NoteServer()
    {
        HomeFolders.Create(DataDir);
        File.WriteAllText(ServerNote, ServerDir);
    }

    /// <summary>
    /// Brings the folders of older versions to their new place. Only call this when no other PeekLab is running. Folders from the
    /// command line stay where they are. Returns lines for the log.
    /// </summary>
    public IReadOnlyList<string> MoveOldFolders()
    {
        if (_dataDirIsFixed) return [];
        var patience = TimeSpan.FromSeconds(3);
        var log = new List<string>();
        if (Folders.MoveData(patience) is { } line) log.Add(line);
        _data = null;
        if (!ServerDirIsFixed)
        {
            log.AddRange(Folders.MoveServer(ServerNote, patience));
            _server = null;
            // The scripts read the note too.
            if (File.Exists(ServerNote) && File.ReadAllText(ServerNote).Trim() != ServerDir) NoteServer();
        }
        return log;
    }
}
