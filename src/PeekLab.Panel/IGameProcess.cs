using System.Diagnostics;
using PeekLab.Panel.Setup;
using PeekLab.Panel.Windows;

namespace PeekLab.Panel;

/// <summary>Everything about the CS2 server program that differs per system, or that tests replace.</summary>
public interface IGameLauncher
{
    /// <summary>Why the server cannot start, or null.</summary>
    string? Problem { get; }
    IReadOnlyList<string> Maps { get; }
    string LogPath { get; }
    IGameProcess Start(IReadOnlyList<string> args, IReadOnlyDictionary<string, string> environment);
}

public interface IGameProcess
{
    Task Exited { get; }
    /// <summary>Only for the log. Null while it runs, or when it is not known.</summary>
    int? ExitCode { get; }
    void Kill();
}

public sealed class Cs2Launcher(PanelOptions options) : IGameLauncher
{
    private string Csgo => Path.Combine(options.ServerDir, "game", "csgo");
    private string Program => OperatingSystem.IsWindows()
        ? Path.Combine(options.ServerDir, "game", "bin", "win64", "cs2.exe")
        : Path.Combine(options.ServerDir, "game", "bin", "linuxsteamrt64", "cs2");

    public string LogPath => Path.Combine(Csgo, "addons", "counterstrikesharp", "logs");

    public string? Problem =>
        !File.Exists(Program) ? $"There is no practice server in {options.ServerDir}. Press Repair to set it up."
        : !File.Exists(Path.Combine(Csgo, "addons", "counterstrikesharp", "plugins", "PeekLab.Core", "PeekLab.Core.dll"))
        || !LoadsPlugins
            ? "The practice server is not finished. Press Repair to set it up again."
        : null;

    /// <summary>A setup that was cut short leaves the original file, and then CS2 runs without any plugin.</summary>
    private bool LoadsPlugins
    {
        get
        {
            var file = Path.Combine(Csgo, "gameinfo.gi");
            return File.Exists(file) && File.ReadAllText(file).Contains(ServerSetup.LoadsPlugins, StringComparison.Ordinal);
        }
    }

    public IReadOnlyList<string> Maps
    {
        get
        {
            var folder = Path.Combine(Csgo, "maps");
            if (!Directory.Exists(folder)) return [];
            return Directory.EnumerateFiles(folder, "*.vpk").Select(f => Path.GetFileNameWithoutExtension(f)!)
                .Where(m => (m.StartsWith("de_", StringComparison.Ordinal) || m.StartsWith("cs_", StringComparison.Ordinal)) && !m.EndsWith("_vanity", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal).ToList();
        }
    }

    public IGameProcess Start(IReadOnlyList<string> args, IReadOnlyDictionary<string, string> environment)
    {
        var info = new ProcessStartInfo(Program) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(Program)! };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        foreach (var (name, value) in environment) info.Environment[name] = value;
        var process = Process.Start(info) ?? throw new InvalidOperationException("Windows did not start the program.");
        ProcessGroup.Add(process);
        return new Running(process);
    }

    private sealed class Running(Process process) : IGameProcess
    {
        public Task Exited { get; } = process.WaitForExitAsync();
        public int? ExitCode => process.HasExited ? process.ExitCode : null;

        public void Kill()
        {
            // On Windows the group has everything that the server started. To find that, .NET would look at all programs, also at the game of the user.
            ProcessGroup.End();
            // It may have ended by itself a moment ago.
            try { process.Kill(entireProcessTree: !OperatingSystem.IsWindows()); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
    }
}
