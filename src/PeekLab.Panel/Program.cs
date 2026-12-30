using System.Diagnostics;
using System.Net.Http.Json;
using System.Runtime.InteropServices;
using PeekLab.Panel;
using PeekLab.Panel.Setup;
using PeekLab.Panel.Windows;

var options = PanelOptions.FromCommandLine(args);
try
{
    if (options.InstallTo is { } old)
    {
        LogToFile(options.DataDir, "update");
        Updater.InstallAndStart(old, args);
        return 0;
    }
    return await (options.Only == OnlyTask.None ? Run(options, args) : SetUp(options));
}
catch (Exception e)
{
    // Without a console nobody would see it.
    Console.Error.WriteLine(e);
    return Fail(options, $"PeekLab stopped because of an error: {e.Message}");
}

static async Task<int> Run(PanelOptions options, string[] args)
{
    if (!File.Exists(Path.Combine(options.WebDir, "index.html")) && options.Tray)
        return Fail(options, "PeekLab needs the folder \"files\" next to it. Unpack the whole zip first: right-click it and choose \"Extract All\". Then start PeekLab from the new folder.");
    var secrets = Secrets.LoadOrCreate(options.DataDir);
    var page = $"http://127.0.0.1:{options.Port}{RequestGuard.LoginPath}?key={secrets.PageKey}";

    if (await RunningVersion(options.Port) is { } running)
    {
        // A second start only opens the page of the first one.
        if (running == ServerSetup.Version)
        {
            Console.WriteLine("PeekLab is already running. Opening its page.");
            if (options.OpenBrowser) Open(page);
            return 0;
        }
        // Somebody started a new version while the old one still runs by the clock.
        if (!await EndOther(options.Port, secrets)) return Fail(options, "Another version of PeekLab is still running. Close it first, then start this one again.");
    }
    // Before the log, because an open file would hold the folder.
    var moved = options.MoveOldFolders();
    if (options.Tray) LogToFile(options.DataDir, "peeklab");
    foreach (var line in moved) Console.WriteLine(line);

    // Before the page, so that nobody starts something that the update then ends. Only a release can replace itself.
    var release = options.Tray && OperatingSystem.IsWindows() ? await new Updater(options).Find(ServerSetup.Version) : null;
    if (options.Tray && release is null) _ = Task.Run(Updater.CleanUp);

    var app = PanelApp.Build(options, secrets);
    try { await app.StartAsync(); }
    catch (IOException e) { return Fail(options, $"PeekLab cannot use port {options.Port}: {e.Message}"); }

    var setup = app.Services.GetRequiredService<SetupService>();
    // The new version sets up the server itself, when it needs that.
    if (release is not null) setup.BeginUpdate(release, args, options.OpenBrowser);
    var isNew = release is null && setup.BeginIfNeeded();
    using var tray = options.Tray && OperatingSystem.IsWindows()
        ? new Tray("PeekLab", () => Open(page), () => { setup.Repair(); Open(page); }, app.Lifetime.StopApplication) : null;
    tray?.Show(isNew ? "PeekLab runs here, also when you close its page." : null);
    Console.WriteLine($"\n  PeekLab is running: http://127.0.0.1:{options.Port}");
    if (tray is null) Console.WriteLine("  Keep this window open while you play. Closing it also stops the CS2 server.\n");
    if (options.OpenBrowser) Open(page);
    // Closing the window. Windows ends this program as soon as the handler returns.
    using var closed = PosixSignalRegistration.Create(PosixSignal.SIGHUP, _ => app.StopAsync(TimeSpan.FromSeconds(4)).Wait());
    await app.WaitForShutdownAsync();
    return 0;
}

/// <summary>For developers: the setup in the console.</summary>
static async Task<int> SetUp(PanelOptions options)
{
    // A running PeekLab still uses its folders.
    if (await RunningVersion(options.Port) is null)
        foreach (var line in options.MoveOldFolders()) Console.WriteLine(line);
    var (step, shown) = ("", new Lock());
    try
    {
        await new ServerSetup(options).Run((next, _) =>
        {
            lock (shown) if (step != next) Console.WriteLine($"{step = next}...");
        }, onlyFiles: options.Only == OnlyTask.Deploy);
    }
    catch (SetupProblem e) { return Fail(options, e.Message); }
    Console.WriteLine($"The practice server is ready in {options.ServerDir}");
    return 0;
}

static int Fail(PanelOptions options, string problem)
{
    Console.Error.WriteLine(problem);
    if (options.Tray && OperatingSystem.IsWindows()) Tray.ShowProblem(problem);
    return 1;
}

/// <summary>Null when PeekLab is not running. The first versions did not say which one they are.</summary>
static async Task<string?> RunningVersion(int port)
{
    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
    try
    {
        var answer = (await http.GetStringAsync($"http://127.0.0.1:{port}{RequestGuard.PingPath}")).Split(' ');
        return answer[0] != "peeklab" ? null : answer.Length > 1 ? answer[1] : "old";
    }
    catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return null; }
}

static async Task<bool> EndOther(int port, Secrets secrets)
{
    using var http = new HttpClient(new HttpClientHandler { UseCookies = false }) { BaseAddress = new($"http://127.0.0.1:{port}"), Timeout = TimeSpan.FromSeconds(5) };
    http.DefaultRequestHeaders.Add("Origin", $"http://127.0.0.1:{port}");
    http.DefaultRequestHeaders.Add("Cookie", $"{RequestGuard.Cookie}={secrets.PageKey}");
    try { if (!(await http.PostAsJsonAsync("/api/quit", new { })).IsSuccessStatusCode) return false; }
    catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { }
    for (var i = 0; i < 40; i++)
    {
        if (await RunningVersion(port) is null) return true;
        await Task.Delay(250);
    }
    return false;
}

/// <summary>Keeps the log of the last start too, for reporting a problem.</summary>
static void LogToFile(string folder, string name)
{
    var log = Path.Combine(folder, $"{name}.log");
    try
    {
        if (File.Exists(log)) File.Move(log, Path.Combine(folder, $"{name}.old.log"), overwrite: true);
        var writer = TextWriter.Synchronized(new StreamWriter(new FileStream(log, FileMode.Create, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true });
        Console.SetOut(writer);
        Console.SetError(writer);
    }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
}

static void Open(string url)
{
    try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
    catch (Exception e) { Console.WriteLine($"Could not open the browser: {e.Message}\nOpen this address yourself: {url}"); }
}
