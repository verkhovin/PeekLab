using PeekLab.Panel;
using Xunit;

namespace PeekLab.Tests;

/// <summary>The folders of version 0.2.0 and older move into .peeklab.</summary>
public sealed class HomeFoldersTests : IDisposable
{
    private readonly string _home = Directory.CreateTempSubdirectory("peeklab-home").FullName;
    private readonly HomeFolders _folders;
    private string OldData => Path.Combine(_home, "PeekLab-data");
    private string OldServer => Path.Combine(_home, "PeekLab-server");
    private string NewData => Path.Combine(_home, ".peeklab", "data");
    private string NewServer => Path.Combine(_home, ".peeklab", "server");

    public HomeFoldersTests() => _folders = new(_home);
    public void Dispose() => Directory.Delete(_home, true);

    private static string Write(string folder, string file, string text)
    {
        var path = Path.Combine(folder, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private string?[] MoveBoth() =>
        [_folders.MoveData(TimeSpan.Zero), _folders.MoveServer(Path.Combine(_folders.Data, "server-folder.txt"), TimeSpan.Zero).SingleOrDefault()];

    [Fact]
    public void A_new_user_gets_one_folder()
    {
        Assert.All(MoveBoth(), Assert.Null);
        Assert.Equal((NewData, NewServer), (_folders.Data, _folders.Server));
        Assert.Empty(Directory.GetFileSystemEntries(_home));
    }

    [Fact]
    public void Old_folders_move_with_everything_in_them()
    {
        Write(OldData, "ratings.json", "ratings");
        Write(OldData, "arenas/de_mirage/hold/mine.json", "arena");
        Write(OldData, "server-folder.txt", OldServer);
        Write(OldServer, ".linked", "");
        Write(OldServer, "game/csgo/pak01_000.vpk", "big file");
        Assert.Equal((OldData, OldServer), (_folders.Data, _folders.Server));

        Assert.All(MoveBoth(), line => Assert.StartsWith("Moved", line));
        Assert.Equal((NewData, NewServer), (_folders.Data, _folders.Server));
        Assert.Equal([".peeklab"], Directory.GetFileSystemEntries(_home).Select(Path.GetFileName));
        Assert.Equal("ratings", File.ReadAllText(Path.Combine(NewData, "ratings.json")));
        Assert.Equal("arena", File.ReadAllText(Path.Combine(NewData, "arenas", "de_mirage", "hold", "mine.json")));
        Assert.Equal("big file", File.ReadAllText(Path.Combine(NewServer, "game", "csgo", "pak01_000.vpk")));
        // The note still names the old folder when PeekLab ends between the two.
        Assert.Equal(NewServer, _folders.FindServer(Path.Combine(NewData, "server-folder.txt")));
        Assert.All(MoveBoth(), Assert.Null);
    }

    [Fact]
    public void The_new_folder_is_hidden_until_a_person_shows_it()
    {
        if (!OperatingSystem.IsWindows()) return;
        var ours = Path.Combine(_home, ".peeklab");
        bool Hidden(string folder) => File.GetAttributes(folder).HasFlag(FileAttributes.Hidden);
        Secrets.LoadOrCreate(NewData);
        Assert.Equal((true, false, false), (Hidden(ours), Hidden(NewData), Hidden(_home)));
        File.SetAttributes(ours, FileAttributes.Directory);
        HomeFolders.Create(NewServer);
        Assert.False(Hidden(ours));

        Directory.Delete(ours, true);
        Write(OldData, "ratings.json", "ratings");
        MoveBoth();
        Assert.True(Hidden(ours));
        Assert.Equal("ratings", File.ReadAllText(Path.Combine(NewData, "ratings.json")));
    }

    [Fact]
    public void A_folder_in_use_stays_and_moves_later()
    {
        if (!OperatingSystem.IsWindows()) return;
        Write(OldData, "ratings.json", "ratings");
        Write(OldData, "server-folder.txt", OldServer);
        var program = Write(OldServer, "game/bin/win64/cs2.exe", "program");
        using (File.Open(program, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            Assert.Contains("stays until the next start", MoveBoth()[1]);
            Assert.Equal((NewData, OldServer), (_folders.Data, _folders.Server));
            Assert.Equal(OldServer, _folders.FindServer(Path.Combine(NewData, "server-folder.txt")));
        }
        Assert.StartsWith("Moved", MoveBoth()[1]);
        Assert.Equal(NewServer, _folders.FindServer(Path.Combine(NewData, "server-folder.txt")));
    }

    [Fact]
    public void A_server_on_another_drive_moves_there_but_one_that_a_person_chose_stays()
    {
        var drive = Path.Combine(_home, "drive");
        var folders = new HomeFolders(_home, path => path.StartsWith(drive, StringComparison.Ordinal) ? drive : _home);
        var now = Path.Combine(drive, ".peeklab", "server");
        Assert.Equal(now, HomeFolders.ServerOn(drive));

        var old = Path.Combine(drive, "PeekLab-server");
        Write(old, "game/csgo/steam.inf", "version");
        var note = Write(NewData, "server-folder.txt", old);
        Assert.Equal((old, old), (HomeFolders.ServerOn(drive), folders.FindServer(note)));
        Assert.StartsWith("Moved", Assert.Single(folders.MoveServer(note, TimeSpan.Zero)));
        Assert.Equal((now, now), (HomeFolders.ServerOn(drive), folders.FindServer(note)));
        Assert.Equal("version", File.ReadAllText(Path.Combine(now, "game", "csgo", "steam.inf")));
        Assert.Empty(folders.MoveServer(note, TimeSpan.Zero));

        var chosen = Path.Combine(drive, "Games", "PeekLab-server");
        Write(chosen, "game/csgo/steam.inf", "");
        File.WriteAllText(note, chosen);
        Assert.Empty(folders.MoveServer(note, TimeSpan.Zero));
        Assert.Equal(chosen, folders.FindServer(note));
    }

    [Fact]
    public void Only_folders_from_the_command_line_stay()
    {
        Write(OldData, "server-folder.txt", OldServer);
        Write(OldServer, "game/csgo/steam.inf", "");
        var given = PanelOptions.FromCommandLine(["--HomeDir", _home, "--DataDir", OldData, "--ServerDir", OldServer]);
        Assert.Empty(given.MoveOldFolders());
        Assert.Equal((OldData, OldServer, true), (given.DataDir, given.ServerDir, given.ServerDirIsFixed));

        var normal = PanelOptions.FromCommandLine(["--HomeDir", _home, "--Port", "1"]);
        Assert.False(normal.ServerDirIsFixed);
        Assert.Equal(2, normal.MoveOldFolders().Count);
        Assert.Equal((NewData, NewServer), (normal.DataDir, normal.ServerDir));
        Assert.Equal(NewServer, File.ReadAllText(Path.Combine(NewData, "server-folder.txt")));
    }

    [Fact]
    public void Nothing_is_replaced_and_other_folders_are_left_alone()
    {
        Write(OldData, "ratings.json", "old");
        Write(NewData, "ratings.json", "new");
        Write(OldServer, "me.jpg", "a photo");
        Assert.All(MoveBoth(), Assert.Null);
        Assert.Equal("new", File.ReadAllText(Path.Combine(_folders.Data, "ratings.json")));
        Assert.Equal("old", File.ReadAllText(Path.Combine(OldData, "ratings.json")));
        Assert.True(File.Exists(Path.Combine(OldServer, "me.jpg")));
    }
}
