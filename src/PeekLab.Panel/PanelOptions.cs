namespace PeekLab.Panel;

/// <summary>Set on the command line, for example --Port 27421. Nothing here can be changed over the web.</summary>
public sealed class PanelOptions
{
    private static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public int Port { get; set; } = 27420;
    public int GamePort { get; set; } = 27015;
    /// <summary>Arenas, presets and secrets of the user. Updates never touch it.</summary>
    public string DataDir { get; set; } = Path.Combine(Home, "PeekLab-data");
    public string ServerDir { get; set; } = Path.Combine(Home, "PeekLab-server");
    public string ContentDir { get; set; } = Path.Combine(AppContext.BaseDirectory, "content");
    public string WebDir { get; set; } = Path.Combine(AppContext.BaseDirectory, "web");
    /// <summary>Extra console commands for the CS2 server, for tests.</summary>
    public string ServerArgs { get; set; } = "";
    public bool OpenBrowser { get; set; } = true;
    public TimeSpan StartLimit { get; set; } = TimeSpan.FromMinutes(3);
    /// <summary>How long loading another map may take.</summary>
    public TimeSpan MapLimit { get; set; } = TimeSpan.FromMinutes(1);
}
