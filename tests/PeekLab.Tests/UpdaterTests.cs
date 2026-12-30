using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using PeekLab.Panel;
using PeekLab.Panel.Setup;
using Xunit;

namespace PeekLab.Tests;

/// <summary>The update of PeekLab itself, with a pretended GitHub.</summary>
public sealed class UpdaterTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("peeklab-update").FullName;
    private readonly HttpListener _github;
    private readonly Dictionary<string, byte[]> _answers = [];
    private readonly string _url;

    public UpdaterTests()
    {
        // HttpListener cannot choose a free port itself.
        for (var port = 28500; ; port++)
        {
            _github = new();
            _github.Prefixes.Add(_url = $"http://127.0.0.1:{port}/");
            try { _github.Start(); break; }
            catch (HttpListenerException) when (port < 28600) { }
        }
        _ = Task.Run(async () =>
        {
            while (_github.IsListening)
            {
                var call = await _github.GetContextAsync();
                if (_answers.TryGetValue(call.Request.Url!.AbsolutePath, out var body)) call.Response.OutputStream.Write(body);
                else call.Response.StatusCode = 404;
                call.Response.Close();
            }
        });
    }

    public void Dispose()
    {
        _github.Close();
        Directory.Delete(_folder, true);
    }

    private string At(string file) => Path.Combine(_folder, file);
    private string Write(string file, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(At(file))!);
        File.WriteAllText(At(file), text);
        return At(file);
    }

    private void Publish(string tag, string digest = "sha256:abc", string? proofs = "[{}]")
    {
        _answers["/releases/latest"] = Encoding.UTF8.GetBytes(
            $$"""{"tag_name":"{{tag}}","assets":[{"name":"other.zip"},{"name":"PeekLab.zip","digest":"{{digest}}","browser_download_url":"{{_url}}PeekLab.zip"}]}""");
        _answers.Remove("/attestations/sha256:abc");
        if (proofs is not null) _answers["/attestations/sha256:abc"] = Encoding.UTF8.GetBytes($$"""{"attestations":{{proofs}}}""");
    }

    private Task<Release?> Find(string current, bool updates = true) =>
        new Updater(new() { ReleasesUrl = _url.TrimEnd('/'), Updates = updates }).Find(current);

    [Fact]
    public async Task Only_a_newer_release_is_an_update()
    {
        Publish("v0.10.0");
        Assert.Equal(new Release("0.10.0", $"{_url}PeekLab.zip", "abc"), await Find("0.9.0"));
        Assert.Null(await Find("0.10.0"));
        Assert.Null(await Find("0.11.0"));
        Assert.Null(await Find("0.9.0", updates: false));
        // Built from the source, or for a test.
        Assert.Null(await Find("0.0.0"));
        Assert.Null(await Find("0.0.0-test.5"));
    }

    [Fact]
    public async Task Without_a_good_answer_there_is_no_update()
    {
        Assert.Null(await Find("0.1.0"));
        Publish("v0.2.0", proofs: null);
        Assert.Null(await Find("0.1.0"));
        Publish("v0.2.0", proofs: "[]");
        Assert.Null(await Find("0.1.0"));
        Publish("v0.2.0", digest: "");
        Assert.Null(await Find("0.1.0"));
        _answers["/releases/latest"] = "no JSON"u8.ToArray();
        Assert.Null(await Find("0.1.0"));
        _answers["/releases/latest"] = "[]"u8.ToArray();
        Assert.Null(await Find("0.1.0"));
    }

    private Release Zip(params string[] files)
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var file in files)
                using (var text = new StreamWriter(zip.CreateEntry(file).Open())) text.Write("new");
        _answers["/PeekLab.zip"] = memory.ToArray();
        return new("0.2.0", $"{_url}PeekLab.zip", Convert.ToHexStringLower(SHA256.HashData(memory.ToArray())));
    }

    [Fact]
    public async Task Unpacks_only_the_right_download()
    {
        var release = Zip("PeekLab/PeekLab.exe", "PeekLab/files/versions.json");
        Write("update/left-over.txt", "from an update that was cut short");
        var program = await Updater.Get(release, At("update"), (_, _) => { }, default);
        Assert.Equal("new", File.ReadAllText(program));
        Assert.Equal(["PeekLab"], Directory.GetFileSystemEntries(At("update")).Select(Path.GetFileName));

        await Assert.ThrowsAsync<InvalidDataException>(() => Updater.Get(release with { Sha256 = new('0', 64) }, At("update"), (_, _) => { }, default));
        Assert.False(File.Exists(program));
        await Assert.ThrowsAsync<InvalidDataException>(() => Updater.Get(Zip("PeekLab/PeekLab.exe"), At("update"), (_, _) => { }, default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Updater.Get(release, At("update"), (_, _) => { }, new(canceled: true)));
    }

    private (string New, string Old) TwoVersions()
    {
        Write("app/files/web/old.js", "old");
        Write("app/Read me.txt", "old");
        Write("app/mine.txt", "of the user");
        Write("app/.peeklab-update/PeekLab/files/web/new.js", "new");
        Write("app/.peeklab-update/PeekLab/Read me.txt", "new");
        // The user can give the program another name.
        return (Write("app/.peeklab-update/PeekLab/PeekLab.exe", "new"), Write("app/My PeekLab.exe", "old"));
    }

    [Fact]
    public void The_new_version_takes_the_place_of_the_old_one()
    {
        var (program, old) = TwoVersions();
        Updater.Install(program, old, TimeSpan.Zero);
        Assert.Equal("new", File.ReadAllText(old));
        Assert.Equal("new", File.ReadAllText(At("app/Read me.txt")));
        Assert.Equal("of the user", File.ReadAllText(At("app/mine.txt")));
        Assert.Equal(["new.js"], Directory.GetFiles(At("app/files/web")).Select(Path.GetFileName));
        Assert.False(File.Exists(At("app/PeekLab.exe")));
    }

    [Fact]
    public void After_a_problem_the_old_version_is_complete()
    {
        // Other systems do not lock files.
        if (!OperatingSystem.IsWindows()) return;
        void IsOld()
        {
            Assert.Equal("old", File.ReadAllText(At("app/My PeekLab.exe")));
            Assert.Equal("old", File.ReadAllText(At("app/files/web/old.js")));
        }
        var (program, old) = TwoVersions();
        // The old version still runs.
        using (File.Open(old, FileMode.Open, FileAccess.Read, FileShare.Read)) Assert.ThrowsAny<IOException>(() => Updater.Install(program, old, TimeSpan.Zero));
        IsOld();
        // Another program uses a file of the new version, after the old files are already out of the way.
        using (File.Open(At("app/.peeklab-update/PeekLab/files/web/new.js"), FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.ThrowsAny<IOException>(() => Updater.Install(program, old, TimeSpan.Zero));
        IsOld();
        Updater.Install(program, old, TimeSpan.Zero);
        Assert.Equal("new", File.ReadAllText(old));
    }
}
