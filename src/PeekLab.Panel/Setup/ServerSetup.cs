using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using PeekLab.Panel.Windows;

namespace PeekLab.Panel.Setup;

/// <summary>The message is a sentence for the user.</summary>
public sealed class SetupProblem(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Makes the practice server out of the installed game, and brings it up to date. The big .vpk files are shared through
/// hard links, and the rest is copied. The installed game is only read, and can stay open.
/// </summary>
public sealed partial class ServerSetup(PanelOptions options)
{
    private sealed record Package(string Name, string Version, string Url, string Sha256);
    private sealed record Versions(IReadOnlyList<Package> Packages);

    // How far the whole setup is when each step begins.
    private const double Linking = 0.55, Downloading = 0.6, Installing = 0.9;
    internal static readonly TimeSpan Silence = TimeSpan.FromMinutes(1);

    /// <summary>The version of PeekLab, or 0.0.0 when somebody built it from the source.</summary>
    public static string Version { get; } =
        typeof(ServerSetup).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";

    private string Csgo => Path.Combine(options.ServerDir, "game", "csgo");
    /// <summary>Says that the server shares files with the game.</summary>
    private string Marker => Path.Combine(options.ServerDir, ".linked");
    /// <summary>Says what the server was set up for. Written last, so a setup that was cut short is done again.</summary>
    private string Stamp => Path.Combine(options.ServerDir, ".peeklab");
    private string GameNote => Path.Combine(options.DataDir, "game-folder.txt");

    /// <summary>Whether this copy of PeekLab has the files for the server. A development copy needs a build first.</summary>
    public bool HasFiles => Directory.Exists(options.FilesDir) && File.Exists(options.PackagesFile);

    public string? Game => options.GameDir is { } given ? (GameFolder.IsGame(given) ? given : null)
        : GameFolder.Find(File.Exists(GameNote) ? File.ReadAllText(GameNote).Trim() : null);

    public void UseGame(string folder)
    {
        HomeFolders.Create(options.DataDir);
        File.WriteAllText(GameNote, folder);
        options.GameDir = null;
    }

    private static string NewStamp(string game) => $"PeekLab {Version}\nCS2 {GameFolder.Build(game)}";

    /// <summary>Why the server has to be set up before playing, or null when it is ready.</summary>
    public string? Reason
    {
        get
        {
            var game = Game;
            if (game is not null) ChooseFolder(game);
            if (!File.Exists(Path.Combine(options.ServerDir, "game", "bin", "win64", "cs2.exe"))) return "Setting up PeekLab";
            // A server that SteamCMD made is updated by hand. Without the game there is nothing to compare with.
            if (!File.Exists(Marker) || game is null) return null;
            var (old, now) = (File.Exists(Stamp) ? File.ReadAllText(Stamp) : "", NewStamp(game));
            return old == now ? null
                : old == "" ? "Finishing the setup"
                : old.Split('\n')[^1] != now.Split('\n')[^1] ? "CS2 was updated, so PeekLab updates its practice server"
                : "Updating PeekLab";
        }
    }

    /// <summary>Files can only be shared on the same drive.</summary>
    private void ChooseFolder(string game)
    {
        if (options.ServerDirIsFixed || Same(Path.GetPathRoot(game), Path.GetPathRoot(options.ServerDir))) return;
        var home = options.HomeServer;
        options.UseServer(Same(Path.GetPathRoot(game), Path.GetPathRoot(home)) ? home : HomeFolders.ServerOn(Path.GetPathRoot(game)!));
    }

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <param name="onlyFiles">Only put the files of PeekLab on a server that is already there.</param>
    public async Task Run(Action<string, double> progress, bool onlyFiles = false)
    {
        try
        {
            if (!HasFiles) throw new SetupProblem("Files of PeekLab are missing. Unpack the whole zip again. If they disappear, your antivirus program may have removed them.");
            if (onlyFiles)
            {
                if (!Directory.Exists(Csgo)) throw new SetupProblem($"There is no practice server in {options.ServerDir}.");
                await CheckNotRunning();
                PutFiles();
                return;
            }
            var game = Game;
            // A server from SteamCMD has all files of the game already.
            var shared = File.Exists(Marker) || !Directory.Exists(Csgo);
            string? stamp = null;
            if (shared)
            {
                if (!GameFolder.IsGame(game)) throw new SetupProblem("CS2 was not found on this PC.");
                ChooseFolder(game!);
                Check(game!);
                await CheckNotRunning();
                // An update of CS2 in the meantime must lead to another setup.
                stamp = NewStamp(game!);
                HomeFolders.Create(options.ServerDir);
                File.WriteAllText(Marker, $"Hard links to {game}. Never run SteamCMD on this folder: it could change the installed game.");
                File.Delete(Stamp);
                Copy(game!, p => progress("Copying the small files of CS2", p * Linking));
                progress("Sharing the big files of CS2", Linking);
                Share(game!);
            }
            else await CheckNotRunning();

            var packages = JsonSerializer.Deserialize<Versions>(File.ReadAllText(options.PackagesFile), JsonSerializerOptions.Web)!.Packages;
            var zips = await Download(packages, (name, p) => progress($"Downloading {name}", Downloading + p * (Installing - Downloading)));
            progress("Installing the plugins", Installing);
            foreach (var zip in zips) ZipFile.ExtractToDirectory(zip, Csgo, overwriteFiles: true);
            PutFiles();
            options.NoteServer();
            if (stamp is not null) File.WriteAllText(Stamp, stamp);
        }
        catch (IOException e) when ((e.HResult & 0xFFFF) is 32 or 33)
        {
            throw new SetupProblem($"Another program is using the practice server. Close it, wait a moment and try again. ({e.Message})", e);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            throw new SetupProblem($"The setup could not finish: {e.Message}", e);
        }
    }

    private void Check(string game)
    {
        var server = options.ServerDir;
        if ($"{server}{Path.DirectorySeparatorChar}".Contains($"{Path.DirectorySeparatorChar}steamapps{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            throw new SetupProblem("The practice server must be in a folder outside Steam, so that your game stays untouched.");
        var drive = Path.GetPathRoot(game)!;
        if (!Same(drive, Path.GetPathRoot(server))) throw new SetupProblem($"The practice server shares files with CS2, so it must be on the same drive: {drive}");
        var info = new DriveInfo(drive);
        if (info.DriveFormat is not ("NTFS" or "ReFS")) throw new SetupProblem($"CS2 is on a drive with the format {info.DriveFormat}. PeekLab needs NTFS there, so that it can share the files of the game.");
        if (!Directory.Exists(Csgo) && info.AvailableFreeSpace < 2L << 30) throw new SetupProblem($"Drive {drive} is almost full. PeekLab needs about 2 GB there while it sets up.");
        if (Directory.Exists(server) && !File.Exists(Marker) && Directory.EnumerateFileSystemEntries(server).Any())
            throw new SetupProblem($"The folder {server} is needed for the practice server, but it has other files. Move or rename it.");
    }

    /// <summary>
    /// Windows locks the file of a program while it runs, so the server's own file says enough. PeekLab must never look at
    /// running programs for this, because one of them can be the game that the user plays.
    /// </summary>
    private async Task CheckNotRunning()
    {
        var program = Path.Combine(options.ServerDir, "game", "bin", "win64", "cs2.exe");
        if (!OperatingSystem.IsWindows() || !File.Exists(program)) return;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var file = new FileStream(program, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                return;
            }
            // A write-protected file does not say anything about a running program.
            catch (UnauthorizedAccessException) { return; }
            catch (IOException e) when ((e.HResult & 0xFFFF) is 32 or 33)
            {
                if (attempt == 5) throw new SetupProblem("The practice server is still running. Stop it and try again. Your game can stay open.", e);
            }
            // An antivirus program can hold the file for a moment, and so can a server that has just stopped.
            await Task.Delay(400);
        }
    }

    private static bool IsNeeded(string path)
    {
        var name = Path.GetFileName(path);
        return !name.EndsWith(".dem", StringComparison.OrdinalIgnoreCase)
            && !(name.StartsWith("backup_round", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsShared(string path) => path.EndsWith(".vpk", StringComparison.OrdinalIgnoreCase);

    /// <summary>All files of the game, without plugins that the user may have there.</summary>
    private static IEnumerable<FileInfo> Files(DirectoryInfo folder)
    {
        foreach (var entry in folder.EnumerateFileSystemInfos())
        {
            if (entry is FileInfo file) yield return file;
            else if (entry is DirectoryInfo inner && !Same(inner.Name, "addons"))
                foreach (var deeper in Files(inner)) yield return deeper;
        }
    }

    private string Target(string game, FileInfo file) => Path.Combine(options.ServerDir, Path.GetRelativePath(game, file.FullName));

    private void Copy(string game, Action<double> progress)
    {
        var files = Files(new(Path.Combine(game, "game"))).Where(f => !IsShared(f.Name) && IsNeeded(f.Name)).ToList();
        long all = Math.Max(1, files.Sum(f => f.Length)), done = 0;
        progress(0);
        try
        {
            Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = 8 }, file =>
            {
                var target = new FileInfo(Target(game, file));
                if (!target.Exists || target.Length != file.Length || target.LastWriteTimeUtc != file.LastWriteTimeUtc)
                {
                    target.Directory!.Create();
                    if (target.Exists) target.Attributes = FileAttributes.Normal;
                    file.CopyTo(target.FullName, overwrite: true);
                }
                progress((double)Interlocked.Add(ref done, file.Length) / all);
            });
        }
        catch (AggregateException e) { throw e.InnerExceptions.FirstOrDefault(i => i is IOException or UnauthorizedAccessException) ?? e; }
    }

    private void Share(string game)
    {
        foreach (var file in Files(new(Path.Combine(game, "game"))).Where(f => IsShared(f.Name)))
        {
            var target = Target(game, file);
            if (File.Exists(target))
            {
                if (NativeFiles.IsSameFile(file.FullName, target)) continue;
                // Never overwrite: an old link could still lead to a file of the game.
                File.Delete(target);
            }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            NativeFiles.HardLink(target, file.FullName);
        }
    }

    /// <summary>The zips of a release are next to it. A download is needed only when one is missing or damaged.</summary>
    private async Task<List<string>> Download(IReadOnlyList<Package> packages, Action<string, double> progress)
    {
        var names = packages.Select(p => Path.GetFileName(new Uri(p.Url).LocalPath)).ToList();
        var folder = Path.Combine(options.DataDir, "downloads");
        var (zips, complete) = (new List<string>(), true);
        for (var i = 0; i < packages.Count; i++)
        {
            var ours = Path.Combine(options.PackagesDir, names[i]);
            var usable = File.Exists(ours) && await IsRight(ours, packages[i]);
            zips.Add(usable ? ours : Path.Combine(folder, names[i]));
            complete &= usable;
        }
        if (Directory.Exists(folder))
            foreach (var old in Directory.EnumerateFiles(folder).Except(zips, StringComparer.OrdinalIgnoreCase).ToList()) File.Delete(old);
        if (complete) return zips;
        HomeFolders.Create(folder);

        using var http = new HttpClient { Timeout = Silence };
        for (var i = 0; i < packages.Count; i++)
        {
            var (package, zip, part) = (packages[i], zips[i], zips[i] + ".part");
            if (File.Exists(zip) && await IsRight(zip, package)) continue;
            var before = i;
            void Report(double p) => progress(package.Name, (before + p) / packages.Count);
            Report(0);
            try { await Fetch(http, package.Url, part, Report); }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException)
            {
                throw new SetupProblem($"{package.Name} could not be downloaded. The internet connection may be missing or very busy. Try again.", e);
            }
            if (!await IsRight(part, package))
            {
                File.Delete(part);
                throw new SetupProblem($"The download of {package.Name} was damaged or is not the version that PeekLab expects. It was removed. Try again later.");
            }
            File.Move(part, zip, overwrite: true);
        }
        return zips;
    }

    /// <summary>Tries again after a problem, because a busy connection can lose a download.</summary>
    internal static async Task Fetch(HttpClient http, string url, string to, Action<double> progress, CancellationToken stop = default)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { await FetchOnce(http, url, to, progress, stop); return; }
            catch (Exception e) when (attempt < 3 && !stop.IsCancellationRequested && e is (HttpRequestException or OperationCanceledException or IOException)) { }
        }
    }

    private static async Task FetchOnce(HttpClient http, string url, string to, Action<double> progress, CancellationToken stop)
    {
        using var silence = CancellationTokenSource.CreateLinkedTokenSource(stop);
        silence.CancelAfter(Silence);
        using var answer = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, silence.Token);
        answer.EnsureSuccessStatusCode();
        await using var from = await answer.Content.ReadAsStreamAsync(silence.Token);
        await using var file = File.Create(to);
        var (buffer, done) = (new byte[128 * 1024], 0L);
        while (await from.ReadAsync(buffer, silence.Token) is > 0 and var count)
        {
            silence.CancelAfter(Silence);
            await file.WriteAsync(buffer.AsMemory(0, count), silence.Token);
            done += count;
            if (answer.Content.Headers.ContentLength is > 0 and var all) progress(Math.Min(1, (double)done / all));
        }
    }

    private static async Task<bool> IsRight(string file, Package package)
    {
        await using var stream = File.OpenRead(file);
        return Same(Convert.ToHexString(await SHA256.HashDataAsync(stream)), package.Sha256);
    }

    private void PutFiles()
    {
        // Our own arenas are replaced as a whole, so that deleted files do not stay behind.
        var content = Path.Combine(Csgo, "addons", "counterstrikesharp", "plugins", "PeekLab.Core", "content");
        if (Directory.Exists(content)) Directory.Delete(content, recursive: true);
        foreach (var file in new DirectoryInfo(options.FilesDir).EnumerateFiles("*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(Csgo, Path.GetRelativePath(options.FilesDir, file.FullName));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            file.CopyTo(target, overwrite: true);
        }
        // Without this line CS2 loads no plugins. A new copy of the game has the original file.
        var info = Path.Combine(Csgo, "gameinfo.gi");
        var text = File.ReadAllText(info);
        if (text.Contains(LoadsPlugins, StringComparison.Ordinal)) return;
        var changed = LowViolence().Replace(text, $"$0\n$1Game\t{LoadsPlugins}", 1);
        if (changed == text) throw new SetupProblem("CS2 changed a file that PeekLab needs, so the plugins cannot be added. A new version of PeekLab is needed.");
        File.WriteAllText(info, changed);
    }

    /// <summary>In gameinfo.gi when CS2 loads the plugins.</summary>
    public const string LoadsPlugins = "csgo/addons/metamod";

    [GeneratedRegex(@"^([ \t]*)Game_LowViolence[^\r\n]*", RegexOptions.Multiline)] private static partial Regex LowViolence();
}
