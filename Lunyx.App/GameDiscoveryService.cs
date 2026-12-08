using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Lunyx.App;

public sealed record GameCandidate(string Name, string ExecutablePath, string Source)
{
    public string DisplayLine => $"{Name} · {Source} · {ExecutablePath}";
}

/// <summary>
/// Descoberta somente leitura de jogos instalados (Steam, Epic, GOG). Não instala,
/// baixa nem altera nada: apenas sugere executáveis para o perfil/watcher.
/// </summary>
public static class GameDiscoveryService
{
    private static readonly Regex SteamPathPattern = new(
        @"""path""\s+""(?<path>[^""]+)""", RegexOptions.Compiled);
    private static readonly Regex AcfValuePattern = new(
        @"""(?<key>installdir|name)""\s+""(?<value>[^""]+)""", RegexOptions.Compiled);

    private static readonly HashSet<string> IgnoredExecutableNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "setup.exe", "install.exe", "installscript.exe", "vc_redist.exe", "vcredist.exe",
        "dxsetup.exe", "dotnet.exe", "unitycrashhandler64.exe", "unitycrashhandler.exe",
        "crashhandler.exe", "crashpad_handler.exe", "steam.exe", "epicgameslauncher.exe"
    };

    public static IReadOnlyList<GameCandidate> Discover() =>
        DiscoverSteam()
            .Concat(DiscoverEpic())
            .Concat(DiscoverGog())
            .Concat(DiscoverRiot())
            .GroupBy(candidate => candidate.ExecutablePath, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .OrderBy(candidate => candidate.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    public static IReadOnlyList<string> ParseSteamLibraryFolders(string libraryFoldersVdf)
    {
        var roots = new List<string>();
        foreach (Match match in SteamPathPattern.Matches(libraryFoldersVdf))
        {
            var path = match.Groups["path"].Value.Replace(@"\\", @"\");
            if (!string.IsNullOrWhiteSpace(path) && !roots.Contains(path, StringComparer.OrdinalIgnoreCase))
                roots.Add(path);
        }
        return roots;
    }

    public static IReadOnlyList<GameCandidate> DiscoverSteam(
        string? steamRoot = null, string? libraryFoldersPath = null)
    {
        var roots = new List<string>();
        var root = steamRoot ?? FindSteamRoot();
        if (root is not null) roots.Add(root);

        var vdf = libraryFoldersPath ??
            (root is null ? null : Path.Combine(root, "steamapps", "libraryfolders.vdf"));
        if (vdf is not null && File.Exists(vdf))
        {
            try
            {
                foreach (var library in ParseSteamLibraryFolders(File.ReadAllText(vdf)))
                    if (!roots.Contains(library, StringComparer.OrdinalIgnoreCase)) roots.Add(library);
            }
            catch (Exception ex)
            {
                AppLog.Warn("Falha ao ler libraryfolders.vdf: " + ex.Message);
            }
        }

        var games = new List<GameCandidate>();
        foreach (var library in roots)
        {
            var steamApps = Path.Combine(library, "steamapps");
            if (!Directory.Exists(steamApps)) continue;
            foreach (var manifest in SafeEnumerateFiles(steamApps, "appmanifest_*.acf"))
            {
                var candidate = ParseSteamManifest(manifest);
                if (candidate is not null) games.Add(candidate);
            }
        }
        return games;
    }

    public static GameCandidate? ParseSteamManifest(string manifestPath)
    {
        try
        {
            var text = File.ReadAllText(manifestPath);
            string? installDir = null;
            string? name = null;
            foreach (Match match in AcfValuePattern.Matches(text))
            {
                if (match.Groups["key"].Value.Equals("installdir", StringComparison.OrdinalIgnoreCase))
                    installDir = match.Groups["value"].Value.Replace(@"\\", @"\");
                else if (match.Groups["key"].Value.Equals("name", StringComparison.OrdinalIgnoreCase))
                    name = match.Groups["value"].Value;
            }

            if (string.IsNullOrWhiteSpace(installDir)) return null;
            var installPath = Path.IsPathFullyQualified(installDir)
                ? installDir
                : Path.Combine(Path.GetDirectoryName(manifestPath) ?? "", "common", installDir);
            var executable = FindExecutable(installPath, Path.GetFileName(installPath));
            return executable is null
                ? null
                : new GameCandidate(name ?? Path.GetFileName(installPath), executable, "Steam");
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Falha ao ler manifesto Steam {manifestPath}: {ex.Message}");
            return null;
        }
    }

    public static IReadOnlyList<GameCandidate> DiscoverEpic(string? manifestsDirectory = null)
    {
        var directory = manifestsDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            @"Epic\EpicGamesLauncher\Data\Manifests");
        if (!Directory.Exists(directory)) return Array.Empty<GameCandidate>();

        var games = new List<GameCandidate>();
        foreach (var manifest in SafeEnumerateFiles(directory, "*.item"))
        {
            var candidate = ParseEpicManifest(manifest);
            if (candidate is not null) games.Add(candidate);
        }
        return games;
    }

    public static GameCandidate? ParseEpicManifest(string manifestPath)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(manifestPath));
            var root = document.RootElement;
            var installLocation = ReadString(root, "InstallLocation");
            var displayName = ReadString(root, "DisplayName");
            var launchExecutable = ReadString(root, "LaunchExecutable");
            if (string.IsNullOrWhiteSpace(installLocation)) return null;

            string? executable = null;
            if (!string.IsNullOrWhiteSpace(launchExecutable))
            {
                var relative = launchExecutable.Replace('/', Path.DirectorySeparatorChar);
                var candidatePath = Path.IsPathFullyQualified(relative)
                    ? relative
                    : Path.Combine(installLocation, relative);
                if (File.Exists(candidatePath)) executable = candidatePath;
            }
            executable ??= FindExecutable(installLocation, displayName);
            return executable is null
                ? null
                : new GameCandidate(displayName ?? Path.GetFileName(installLocation), executable, "Epic");
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Falha ao ler manifesto Epic {manifestPath}: {ex.Message}");
            return null;
        }
    }

    public static IReadOnlyList<GameCandidate> DiscoverGog()
    {
        var games = new List<GameCandidate>();
        foreach (var hivePath in new[]
                 {
                     @"SOFTWARE\WOW6432Node\GOG.com\Games",
                     @"SOFTWARE\GOG.com\Games"
                 })
        {
            try
            {
                using var gamesKey = Registry.LocalMachine.OpenSubKey(hivePath);
                if (gamesKey is null) continue;
                foreach (var subName in gamesKey.GetSubKeyNames())
                {
                    using var gameKey = gamesKey.OpenSubKey(subName);
                    var path = gameKey?.GetValue("path")?.ToString();
                    var name = gameKey?.GetValue("gameName")?.ToString();
                    if (string.IsNullOrWhiteSpace(path)) continue;
                    var executable = FindExecutable(path, name);
                    if (executable is not null)
                        games.Add(new GameCandidate(name ?? Path.GetFileName(path.TrimEnd('\\')), executable, "GOG"));
                }
            }
            catch (Exception ex)
            {
                AppLog.Warn($"Falha ao listar jogos GOG em {hivePath}: {ex.Message}");
            }
        }
        return games;
    }

    public static IReadOnlyList<GameCandidate> DiscoverRiot(IEnumerable<string>? shippingCandidates = null)
    {
        var candidates = new List<string>();
        if (shippingCandidates is not null)
        {
            candidates.AddRange(shippingCandidates);
        }
        else
        {
            candidates.Add(@"C:\Riot Games\VALORANT\live\ShooterGame\Binaries\Win64\VALORANT-Win64-Shipping.exe");
            var installsPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Riot Games", "Riot Client", "Config", "RiotClientInstalls.json");
            if (File.Exists(installsPath))
            {
                try { candidates.AddRange(ParseRiotClientInstalls(File.ReadAllText(installsPath))); }
                catch (Exception ex)
                {
                    AppLog.Warn($"Falha ao ler RiotClientInstalls.json: {ex.Message}");
                }
            }
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var games = new List<GameCandidate>();
        foreach (var path in candidates)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) continue;
            if (seen.Add(path)) games.Add(new GameCandidate("Valorant", path, "Riot"));
        }
        return games;
    }

    public static IReadOnlyList<string> ParseRiotClientInstalls(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return Array.Empty<string>();
        try
        {
            using var document = JsonDocument.Parse(json);
            var results = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            CollectRiotShippingPaths(document.RootElement, results, seen);
            return results;
        }
        catch (JsonException ex)
        {
            AppLog.Warn($"RiotClientInstalls.json inválido: {ex.Message}");
            return Array.Empty<string>();
        }
    }

    private static void CollectRiotShippingPaths(JsonElement element, List<string> results, HashSet<string> seen)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                    CollectRiotShippingPaths(property.Value, results, seen);
                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                    CollectRiotShippingPaths(item, results, seen);
                break;
            case JsonValueKind.String:
                var value = element.GetString();
                if (string.IsNullOrWhiteSpace(value)
                    || !value.EndsWith("VALORANT.exe", StringComparison.OrdinalIgnoreCase))
                    return;
                var normalized = value.Replace('/', '\\');
                var directory = Path.GetDirectoryName(normalized);
                if (string.IsNullOrWhiteSpace(directory)) return;
                var shipping = Path.Combine(directory, "ShooterGame", "Binaries", "Win64", "VALORANT-Win64-Shipping.exe");
                if (seen.Add(shipping)) results.Add(shipping);
                break;
        }
    }

    /// <summary>Procura um .exe plausível até 3 níveis; prefere nome próximo ao jogo e exclui instaladores.</summary>
    public static string? FindExecutable(string installDirectory, string? hint = null)
    {
        if (!Directory.Exists(installDirectory)) return null;
        var candidates = EnumerateExecutables(installDirectory, maxDepth: 3)
            .Where(path => !IgnoredExecutableNames.Contains(Path.GetFileName(path)))
            .ToArray();
        if (candidates.Length == 0) return null;
        if (candidates.Length == 1) return candidates[0];

        var normalizedHint = Normalize(hint ?? "");
        string Score(string path)
        {
            var fileName = Normalize(Path.GetFileNameWithoutExtension(path));
            return normalizedHint.Length > 0 && fileName.Contains(normalizedHint) ? "0" : "1";
        }

        return candidates
            .OrderBy(Score, StringComparer.Ordinal)
            .ThenByDescending(SafeLength)
            .FirstOrDefault();
    }

    private static IEnumerable<string> EnumerateExecutables(string root, int maxDepth)
    {
        var pending = new Queue<(string Directory, int Depth)>();
        pending.Enqueue((root, 0));
        while (pending.Count > 0)
        {
            var (directory, depth) = pending.Dequeue();
            string[] files;
            try { files = Directory.GetFiles(directory, "*.exe"); } catch { files = Array.Empty<string>(); }
            foreach (var file in files) yield return file;
            if (depth >= maxDepth) continue;
            string[] subdirectories;
            try { subdirectories = Directory.GetDirectories(directory); } catch { subdirectories = Array.Empty<string>(); }
            foreach (var subdirectory in subdirectories)
            {
                try
                {
                    if ((File.GetAttributes(subdirectory) & FileAttributes.ReparsePoint) == 0)
                        pending.Enqueue((subdirectory, depth + 1));
                }
                catch { }
            }
        }
    }

    private static IEnumerable<string> SafeEnumerateFiles(string directory, string pattern)
    {
        try { return Directory.GetFiles(directory, pattern); }
        catch { return Array.Empty<string>(); }
    }

    private static string? FindSteamRoot()
    {
        foreach (var hivePath in new[]
                 {
                     @"SOFTWARE\WOW6432Node\Valve\Steam",
                     @"SOFTWARE\Valve\Steam"
                 })
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(hivePath);
                var installPath = key?.GetValue("InstallPath")?.ToString();
                if (!string.IsNullOrWhiteSpace(installPath) && Directory.Exists(installPath)) return installPath;
            }
            catch { }
        }
        var fallback = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
        return Directory.Exists(fallback) ? fallback : null;
    }

    private static string? ReadString(JsonElement root, string property) =>
        root.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string Normalize(string value) =>
        new(value.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    private static long SafeLength(string path)
    {
        try { return new FileInfo(path).Length; }
        catch { return 0; }
    }
}
