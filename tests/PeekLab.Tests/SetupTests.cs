using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using PeekLab.Panel;
using PeekLab.Panel.Setup;
using Xunit;

namespace PeekLab.Tests;

/// <summary>Sets up a server from a tiny copy of the game. The server only exists on Windows.</summary>
public sealed class SetupTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"peeklab-setup-{Guid.NewGuid():N}");
    private readonly string _game, _library;
    private readonly PanelOptions _options;
    private string Server => _options.ServerDir;
    private string Csgo => Path.Combine(Server, "game", "csgo");

    public SetupTests()
    {
        _library = Path.Combine(_folder, "Steam");
        _game = Path.Combine(_library, "steamapps", "common", "CS2 folder");
        Write(Path.Combine(_library, "steamapps", "appmanifest_730.acf"), "\"installdir\"\t\t\"CS2 folder\"\n\"buildid\"\t\t\"100\"");
        Write(InGame("bin/win64/cs2.exe"), "program");
        Write(InGame("csgo/steam.inf"), "ClientVersion=2000\r\n");
        Write(InGame("csgo/gameinfo.gi"), "\t\tGame_LowViolence\tcsgo_lv // text\r\n\t\tGame\tcsgo\r\n");
        Write(InGame("csgo/pak01_000.vpk"), "big file");
        Write(InGame("csgo/addons/other/plugin.txt"), "a plugin of the user");
        Write(InGame("csgo/match.dem"), "a demo");

        var files = Path.Combine(_folder, "files");
        Write(Path.Combine(files, "server", "addons", "counterstrikesharp", "plugins", "PeekLab.Core", "content", "new.json"), "{}");
        Write(Path.Combine(files, "server", "cfg", "plugin.cfg"), "ours");
        _options = new()
        {
            DataDir = Path.Combine(_folder, "data"), ServerDir = Path.Combine(_folder, "server"), GameDir = _game,
            FilesDir = Path.Combine(files, "server"), PackagesDir = Path.Combine(files, "packages"), PackagesFile = Path.Combine(files, "versions.json"),
        };
        // Already downloaded, so that the test needs no internet.
        var zip = Path.Combine(_options.DataDir, "downloads", "plugin.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(zip)!);
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            using (var text = new StreamWriter(archive.CreateEntry("addons/metamod.vdf").Open())) text.Write("metamod");
            using (var text = new StreamWriter(archive.CreateEntry("cfg/plugin.cfg").Open())) text.Write("settings of the plugin's author");
        }
        Packages(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(zip))).ToLowerInvariant());
    }

    public void Dispose() => Directory.Delete(_folder, true);

    private string InGame(string file) => Path.GetFullPath(Path.Combine(_game, "game", file));
    private void Packages(string hash) => Write(_options.PackagesFile,
        JsonSerializer.Serialize(new { packages = new[] { new { name = "Plugin", version = "1", url = "http://127.0.0.1:9/plugin.zip", sha256 = hash } } }));

    private static void Write(string file, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    [Fact]
    public async Task Makes_a_server_and_leaves_the_game_alone()
    {
        if (!OperatingSystem.IsWindows()) return;
        var before = Directory.GetFiles(_game, "*", SearchOption.AllDirectories).ToDictionary(f => f, File.ReadAllText);
        var setup = new ServerSetup(_options);
        Assert.Equal("Setting up PeekLab", setup.Reason);
        var steps = new List<double>();
        await setup.Run((_, part) => { lock (steps) steps.Add(part); });

        Assert.Null(setup.Reason);
        Assert.InRange(steps.Max(), 0.5, 1);
        Assert.Equal("metamod", File.ReadAllText(Path.Combine(Csgo, "addons", "metamod.vdf")));
        Assert.True(File.Exists(Path.Combine(Csgo, "addons", "counterstrikesharp", "plugins", "PeekLab.Core", "content", "new.json")));
        Assert.Equal("ours", File.ReadAllText(Path.Combine(Csgo, "cfg", "plugin.cfg")));
        Assert.Equal("\t\tGame_LowViolence\tcsgo_lv // text\n\t\tGame\tcsgo/addons/metamod\r\n\t\tGame\tcsgo\r\n", File.ReadAllText(Path.Combine(Csgo, "gameinfo.gi")));
        Assert.False(Directory.Exists(Path.Combine(Csgo, "addons", "other")));
        Assert.False(File.Exists(Path.Combine(Csgo, "match.dem")));
        Assert.Equal(Server, new HomeFolders(_folder).FindServer(Path.Combine(_options.DataDir, "server-folder.txt")));

        // The big file is one file with two names. Everything else is a copy.
        File.AppendAllText(InGame("csgo/pak01_000.vpk"), "!");
        Assert.Equal("big file!", File.ReadAllText(Path.Combine(Csgo, "pak01_000.vpk")));
        before[InGame("csgo/pak01_000.vpk")] += "!";
        Assert.Equal(before, Directory.GetFiles(_game, "*", SearchOption.AllDirectories).ToDictionary(f => f, File.ReadAllText));
    }

    [Fact]
    public async Task Runs_again_after_an_update_of_the_game()
    {
        if (!OperatingSystem.IsWindows()) return;
        var setup = new ServerSetup(_options);
        await setup.Run((_, _) => { });
        var old = Path.Combine(Csgo, "addons", "counterstrikesharp", "plugins", "PeekLab.Core", "content", "old.json");
        Write(old, "{}");

        // Steam replaces files, so the old link leads to the old file.
        File.Delete(InGame("csgo/pak01_000.vpk"));
        Write(InGame("csgo/pak01_000.vpk"), "new big file");
        Write(InGame("csgo/steam.inf"), "ClientVersion=2001\r\n");
        Assert.StartsWith("CS2 was updated", setup.Reason);
        await setup.Run((_, _) => { });

        Assert.Null(setup.Reason);
        Assert.Equal("new big file", File.ReadAllText(Path.Combine(Csgo, "pak01_000.vpk")));
        Assert.False(File.Exists(old));
        Assert.Contains(ServerSetup.LoadsPlugins, File.ReadAllText(Path.Combine(Csgo, "gameinfo.gi")));
    }

    [Fact]
    public async Task A_setup_that_was_cut_short_runs_again_and_says_why_it_stopped()
    {
        if (!OperatingSystem.IsWindows()) return;
        var setup = new ServerSetup(_options);
        await setup.Run((_, _) => { });
        using (File.Open(Path.Combine(Csgo, "gameinfo.gi"), FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Contains("Another program is using the practice server", (await Assert.ThrowsAsync<SetupProblem>(() => setup.Run((_, _) => { }))).Message);
        Assert.Equal("Finishing the setup", setup.Reason);
        await setup.Run((_, _) => { });
        Assert.Null(setup.Reason);
    }

    [Fact]
    public async Task Only_a_running_practice_server_is_in_the_way()
    {
        if (!OperatingSystem.IsWindows()) return;
        var setup = new ServerSetup(_options);
        await setup.Run((_, _) => { });
        // A small program of Windows that runs for a while, under the name of the game.
        static Process Run(string file)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), file, true);
            return Process.Start(new ProcessStartInfo(file, "-n 60 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false })!;
        }
        static void Stop(Process process) { process.Kill(); process.WaitForExit(); process.Dispose(); }

        var game = Run(Path.Combine(_folder, "elsewhere", "cs2.exe"));
        try { await setup.Run((_, _) => { }); }
        finally { Stop(game); }
        var server = Run(Path.Combine(Server, "game", "bin", "win64", "cs2.exe"));
        try { Assert.Contains("practice server is still running", (await Assert.ThrowsAsync<SetupProblem>(() => setup.Run((_, _) => { }))).Message); }
        finally { Stop(server); }
    }

    [Fact]
    public async Task Stopping_the_server_also_ends_what_it_started_and_nothing_else()
    {
        if (!OperatingSystem.IsWindows()) return;
        // The "server" is a command prompt that starts another program.
        var child = Path.Combine(_folder, "child.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), child);
        var program = Path.Combine(Server, "game", "bin", "win64", "cs2.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(program)!);
        File.Copy(Path.Combine(Environment.SystemDirectory, "cmd.exe"), program);
        var other = Path.Combine(_folder, "other.exe");
        File.Copy(child, other);
        using var game = Process.Start(new ProcessStartInfo(other, "-n 60 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false })!;
        static bool Runs(string file)
        {
            try { using var _ = new FileStream(file, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete); return false; }
            catch (IOException) { return true; }
        }
        async Task Until(bool runs) { for (var i = 0; i < 100 && Runs(child) != runs; i++) await Task.Delay(50); Assert.Equal(runs, Runs(child)); }
        try
        {
            var server = new Cs2Launcher(_options).Start(["/c", child, "-n", "60", "127.0.0.1"], new Dictionary<string, string>());
            await Until(true);
            server.Kill();
            await server.Exited.WaitAsync(TimeSpan.FromSeconds(5));
            await Until(false);
            Assert.False(game.HasExited);
        }
        finally { game.Kill(); game.WaitForExit(); }
    }

    [Fact]
    public async Task A_release_needs_no_download()
    {
        if (!OperatingSystem.IsWindows()) return;
        var downloads = Path.Combine(_options.DataDir, "downloads");
        Directory.CreateDirectory(_options.PackagesDir);
        File.Move(Path.Combine(downloads, "plugin.zip"), Path.Combine(_options.PackagesDir, "plugin.zip"));
        // Left over from an older version.
        Write(Path.Combine(downloads, "plugin.zip.part"), "half");
        await new ServerSetup(_options).Run((_, _) => { });
        Assert.Equal("metamod", File.ReadAllText(Path.Combine(Csgo, "addons", "metamod.vdf")));
        Assert.Empty(Directory.GetFiles(downloads));
    }

    [Fact]
    public async Task Problems_are_sentences()
    {
        if (!OperatingSystem.IsWindows()) return;
        async Task<string> Problem() => (await Assert.ThrowsAsync<SetupProblem>(() => new ServerSetup(_options).Run((_, _) => { }))).Message;

        // The download does not fit its hash, and nothing answers at the address.
        var hash = JsonDocument.Parse(File.ReadAllText(_options.PackagesFile)).RootElement.GetProperty("packages")[0].GetProperty("sha256").GetString()!;
        Packages(new('0', 64));
        Assert.Contains("Plugin could not be downloaded", await Problem());
        Packages(hash);

        _options.ServerDir = Path.Combine(_library, "steamapps", "server");
        Assert.Contains("outside Steam", await Problem());
        _options.ServerDir = Path.Combine(_folder, "photos");
        Write(Path.Combine(_options.ServerDir, "me.jpg"), "");
        Assert.Contains("it has other files", await Problem());
        _options.GameDir = _folder;
        _options.ServerDir = Path.Combine(_folder, "server2");
        Assert.Contains("CS2 was not found", await Problem());
    }

    [Fact]
    public void Finds_the_game_through_Steam()
    {
        if (!OperatingSystem.IsWindows()) return;
        Assert.Equal(_game, GameFolder.FindInSteam(_library));
        // Another library, as Steam writes it.
        var steam = Path.Combine(_folder, "Main");
        Write(Path.Combine(steam, "steamapps", "libraryfolders.vdf"), $"\"0\"\n{{\n\"path\"\t\t\"{_library.Replace(@"\", @"\\")}\"\n}}");
        Assert.Equal(_game, GameFolder.FindInSteam(steam));
        Assert.Null(GameFolder.FindInSteam(_folder));
        // What people choose in the folder window.
        Assert.Equal(_game, GameFolder.Around(_game));
        Assert.Equal(_game, GameFolder.Around(InGame("csgo")));
        Assert.Equal(_game, GameFolder.Around(_library));
        Assert.Null(GameFolder.Around(_options.DataDir));
    }
}
