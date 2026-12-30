using System.IO.Compression;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;

namespace PeekLab.Panel.Setup;

/// <param name="Sha256">What GitHub says about the zip.</param>
public sealed record Release(string Version, string Url, string Sha256);

/// <summary>
/// Replaces PeekLab with the newest release. Windows locks a running program, so it takes two: this one gets the new version and
/// starts it from a folder next to itself. The new one waits until this one has ended, puts itself in its place, and starts again there.
/// </summary>
public sealed class Updater(PanelOptions options)
{
    // A slow answer must not keep anybody from playing.
    private static readonly TimeSpan CheckLimit = TimeSpan.FromSeconds(5);
    private const string FolderName = ".peeklab-update", FilesName = "files";

    private static string Program => Environment.ProcessPath!;
    private static string FolderFor(string program) => Path.Combine(Path.GetDirectoryName(program)!, FolderName);

    private static HttpClient Http(TimeSpan limit)
    {
        var http = new HttpClient { Timeout = limit };
        // GitHub refuses requests without a name.
        http.DefaultRequestHeaders.UserAgent.ParseAdd("PeekLab");
        return http;
    }

    /// <summary>The newest release when it is newer than this version, or null. Copies that were built from the source are never replaced.</summary>
    public async Task<Release?> Find(string current)
    {
        if (!options.Updates || !Version.TryParse(current, out var ours) || ours <= new Version(0, 0, 0)) return null;
        using var limit = new CancellationTokenSource(CheckLimit);
        using var http = Http(CheckLimit);
        try
        {
            var newest = await http.GetFromJsonAsync<JsonElement>($"{options.ReleasesUrl}/releases/latest", limit.Token);
            var version = newest.GetProperty("tag_name").GetString()!.TrimStart('v');
            if (!Version.TryParse(version, out var theirs) || theirs <= ours) return null;
            var zip = newest.GetProperty("assets").EnumerateArray().First(a => a.GetProperty("name").GetString() == "PeekLab.zip");
            const string kind = "sha256:";
            if (zip.GetProperty("digest").GetString() is not { } digest || !digest.StartsWith(kind, StringComparison.Ordinal)) return null;
            // The same check as in the README: only the build of this repository can make this proof.
            var proof = await http.GetFromJsonAsync<JsonElement>($"{options.ReleasesUrl}/attestations/{digest}", limit.Token);
            if (proof.GetProperty("attestations").GetArrayLength() == 0) throw new InvalidOperationException($"version {version} has no build proof");
            return new(version, zip.GetProperty("browser_download_url").GetString()!, digest[kind.Length..]);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException or KeyNotFoundException)
        {
            Console.WriteLine($"Could not look for a new version: {e.Message}");
            return null;
        }
    }

    /// <summary>Downloads and unpacks a release next to the running program. Returns the new program.</summary>
    public Task<string> Get(Release release, Action<string, double> progress, CancellationToken stop) => Get(release, FolderFor(Program), progress, stop);

    internal static async Task<string> Get(Release release, string folder, Action<string, double> progress, CancellationToken stop)
    {
        const double unpacking = 0.95;
        // Also finds out before the download whether PeekLab may write here.
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        var made = Directory.CreateDirectory(folder);
        if (OperatingSystem.IsWindows()) made.Attributes |= FileAttributes.Hidden;

        var zip = Path.Combine(folder, "PeekLab.zip");
        progress("Downloading", 0);
        using (var http = Http(ServerSetup.Silence)) await ServerSetup.Fetch(http, release.Url, zip, p => progress("Downloading", p * unpacking), stop);
        await using (var file = File.OpenRead(zip))
            if (!Convert.ToHexString(await SHA256.HashDataAsync(file, stop)).Equals(release.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("the download does not have the right hash");
        progress("Unpacking", unpacking);
        await ZipFile.ExtractToDirectoryAsync(zip, folder, stop);
        File.Delete(zip);
        var program = Path.Combine(folder, "PeekLab", "PeekLab.exe");
        if (!File.Exists(program) || !File.Exists(Path.Combine(folder, "PeekLab", FilesName, "versions.json"))) throw new InvalidDataException("the zip is not complete");
        return program;
    }

    /// <summary>Starts the new version, which waits for the end of this one.</summary>
    /// <param name="args">Of this program. The new version gets the same ones.</param>
    public static void Start(string program, IEnumerable<string> args, bool openBrowser) =>
        // Without another check, so that a mistake in a release cannot make it update for ever.
        Launch(program, [.. args, $"--{nameof(PanelOptions.OpenBrowser)}", $"{openBrowser}", $"--{nameof(PanelOptions.Updates)}", "false", $"--{nameof(PanelOptions.InstallTo)}", Program]);

    private static void Launch(string program, IEnumerable<string> args)
    {
        using var _ = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(program, args) { UseShellExecute = false });
    }

    /// <summary>In the new version: replaces the old one and starts what is there afterwards. After a problem, that is the old one again.</summary>
    public static void InstallAndStart(string old, IReadOnlyList<string> args)
    {
        try
        {
            Install(Program, old, TimeSpan.FromSeconds(30));
            Console.WriteLine($"PeekLab {ServerSetup.Version} is installed");
        }
        catch (Exception e) { Console.WriteLine($"PeekLab {ServerSetup.Version} could not be installed, so the old version stays: {e}"); }
        // Start puts this option at the end.
        Launch(old, args.Take(args.Count - 2));
    }

    /// <param name="patience">How long to wait for each step, because the old version is just closing, or an antivirus program holds a file.</param>
    internal static void Install(string program, string old, TimeSpan patience)
    {
        var (from, to, backup) = (Path.GetDirectoryName(program)!, Path.GetDirectoryName(old)!, Path.Combine(FolderFor(old), "old"));
        if (Directory.Exists(backup)) Directory.Delete(backup, recursive: true);
        Directory.CreateDirectory(backup);
        // This program runs, so it is copied and not moved. The slow part comes before anything changes.
        var copy = Path.Combine(backup, "new.exe");
        File.Copy(program, copy);
        // Windows allows this only when the program has ended.
        Retry(() => { using var _ = new FileStream(old, FileMode.Open, FileAccess.Write, FileShare.None); }, patience);

        var undo = new Stack<Action>();
        void Move(string source, string target, bool isFolder)
        {
            void Rename(string a, string b) { if (isFolder) Directory.Move(a, b); else File.Move(a, b); }
            Retry(() => Rename(source, target), patience);
            undo.Push(() => Retry(() => Rename(target, source), patience));
        }
        try
        {
            // Only new names on the same drive, so there is never half a file.
            Move(Path.Combine(to, FilesName), Path.Combine(backup, FilesName), isFolder: true);
            Move(Path.Combine(from, FilesName), Path.Combine(to, FilesName), isFolder: true);
            Move(old, Path.Combine(backup, "old.exe"), isFolder: false);
            Move(copy, old, isFolder: false);
        }
        catch
        {
            while (undo.TryPop(out var step)) step();
            throw;
        }
        // The text file for people. PeekLab works without it.
        foreach (var file in Directory.EnumerateFiles(from).Where(f => Path.GetFileName(f) != Path.GetFileName(program)))
            try { File.Copy(file, Path.Combine(to, Path.GetFileName(file)), overwrite: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Removes what an update left behind. The program that installed it may still be closing.</summary>
    public static void CleanUp()
    {
        var folder = FolderFor(Program);
        try { if (Directory.Exists(folder)) Retry(() => Directory.Delete(folder, recursive: true), TimeSpan.FromSeconds(30)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.WriteLine($"{folder} could not be deleted: {e.Message}"); }
    }

    private static void Retry(Action action, TimeSpan patience)
    {
        for (var end = DateTime.UtcNow + patience; ; Thread.Sleep(200))
        {
            try { action(); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && DateTime.UtcNow < end) { }
        }
    }
}
