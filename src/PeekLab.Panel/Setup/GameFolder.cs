using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace PeekLab.Panel.Setup;

/// <summary>Finds the CS2 of the user. It is only read, never changed.</summary>
public static partial class GameFolder
{
    public static bool IsGame(string? folder) => !string.IsNullOrEmpty(folder) && File.Exists(Path.Combine(folder, "game", "bin", "win64", "cs2.exe"));

    /// <summary>The folder the user showed us, or the one Steam knows, or null.</summary>
    public static string? Find(string? noted)
    {
        if (IsGame(noted)) return noted;
        return SteamFolder() is { } steam ? FindInSteam(steam) : null;
    }

    /// <summary>Steam lists its libraries, which can be on several drives.</summary>
    public static string? FindInSteam(string steam)
    {
        var list = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        var libraries = new List<string> { steam };
        if (File.Exists(list)) libraries.AddRange(LibraryPath().Matches(File.ReadAllText(list)).Select(m => m.Groups[1].Value.Replace(@"\\", @"\")));
        foreach (var library in libraries)
        {
            var app = Path.Combine(library, "steamapps", "appmanifest_730.acf");
            if (!File.Exists(app) || InstallFolder().Match(File.ReadAllText(app)) is not { Success: true } name) continue;
            var folder = Path.Combine(library, "steamapps", "common", name.Groups[1].Value);
            if (IsGame(folder)) return folder;
        }
        return null;
    }

    /// <summary>People may choose a folder inside the game, or the library that has it.</summary>
    public static string? Around(string chosen)
    {
        for (var folder = new DirectoryInfo(chosen); folder is not null; folder = folder.Parent)
            if (IsGame(folder.FullName)) return folder.FullName;
        return FindInSteam(chosen);
    }

    /// <summary>Changes with every update of CS2.</summary>
    public static string Build(string game)
    {
        var app = Path.GetFullPath(Path.Combine(game, "..", "..", "appmanifest_730.acf"));
        var about = Path.Combine(game, "game", "csgo", "steam.inf");
        var build = File.Exists(app) ? BuildId().Match(File.ReadAllText(app)).Groups[1].Value : "";
        var version = File.Exists(about) ? ClientVersion().Match(File.ReadAllText(about)).Groups[1].Value : "";
        return $"{version}-{build}";
    }

    private static string? SteamFolder()
    {
        if (!OperatingSystem.IsWindows()) return null;
        var steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string
            ?? Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string;
        return string.IsNullOrEmpty(steam) ? null : Path.GetFullPath(steam);
    }

    [GeneratedRegex("\"path\"\\s+\"([^\"]+)\"")] private static partial Regex LibraryPath();
    [GeneratedRegex("\"installdir\"\\s+\"([^\"]+)\"")] private static partial Regex InstallFolder();
    [GeneratedRegex("\"buildid\"\\s+\"(\\d+)\"")] private static partial Regex BuildId();
    [GeneratedRegex(@"ClientVersion=(\d+)")] private static partial Regex ClientVersion();
}
