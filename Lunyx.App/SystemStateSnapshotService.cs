using System.IO;
using Microsoft.Win32;

namespace Lunyx.App;

public sealed record TrackedState(string Key, string Label, string Value);

public sealed record SystemStateSnapshot(DateTimeOffset CapturedAt, IReadOnlyList<TrackedState> Items);

public static class SystemStateSnapshotService
{
    private const int MaxSnapshots = 20;

    public static async Task<SystemStateSnapshot> CaptureAsync(CancellationToken cancellationToken = default)
    {
        var items = new List<TrackedState>();
        Add(items, "os.build", "Build do Windows", Environment.OSVersion.Version.Build.ToString());

        var (edition, display) = ReadWindowsEdition();
        Add(items, "os.edition", "Edição do Windows", $"{edition} {display}".Trim());

        try
        {
            var power = await PowerPlanExecutor.ReadActiveAsync(cancellationToken);
            Add(items, "power.scheme", "Plano de energia", $"{power.Name} ({power.Id})");
        }
        catch (Exception ex)
        {
            Add(items, "power.scheme", "Plano de energia", "indisponível: " + ex.Message);
        }

        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!);
            Add(items, "disk.free", "Espaço livre em " + drive.Name,
                $"{drive.AvailableFreeSpace / 1073741824d:F2} GB");
        }
        catch (Exception ex)
        {
            Add(items, "disk.free", "Espaço livre", "indisponível: " + ex.Message);
        }

        Add(items, "reboot.pending", "Reinício pendente", IsRebootPending() ? "sim" : "não");

        foreach (var tweak in TweakCatalog.BuildSessionTweaks())
        {
            if (tweak.Payload is not RegistryTweakPayload payload) continue;
            try
            {
                var current = RegistryValueSnapshot.Capture(payload.Hive, payload.KeyPath, payload.ValueName);
                Add(items, "reg." + tweak.Id, tweak.Name, current.Friendly);
            }
            catch (Exception ex)
            {
                Add(items, "reg." + tweak.Id, tweak.Name, "erro: " + ex.Message);
            }
        }

        return new SystemStateSnapshot(DateTimeOffset.Now, items.ToArray());
    }

    public static IReadOnlyList<string> Diff(SystemStateSnapshot before, SystemStateSnapshot after)
    {
        var lines = new List<string>();
        var afterByKey = after.Items.ToDictionary(item => item.Key, StringComparer.OrdinalIgnoreCase);
        foreach (var item in before.Items)
        {
            if (!afterByKey.TryGetValue(item.Key, out var other))
            {
                lines.Add($"{item.Label}: removido");
                continue;
            }
            if (!string.Equals(item.Value, other.Value, StringComparison.Ordinal))
                lines.Add($"{item.Label}: {item.Value} → {other.Value}");
        }

        var beforeKeys = before.Items.Select(item => item.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var extra in after.Items.Where(item => !beforeKeys.Contains(item.Key)))
            lines.Add($"{extra.Label}: novo ({extra.Value})");

        return lines;
    }

    public static async Task<string> SaveAsync(SystemStateSnapshot snapshot)
    {
        Directory.CreateDirectory(AppPaths.SnapshotDirectory);
        var path = Path.Combine(AppPaths.SnapshotDirectory,
            $"snapshot-{snapshot.CapturedAt:yyyyMMdd-HHmmss-fff}.json");
        await JsonFile.WriteAtomicAsync(path, snapshot);
        Prune();
        return path;
    }

    public static async Task<IReadOnlyList<(string Path, SystemStateSnapshot Snapshot)>> ListAsync()
    {
        if (!Directory.Exists(AppPaths.SnapshotDirectory))
            return Array.Empty<(string, SystemStateSnapshot)>();

        var result = new List<(string Path, SystemStateSnapshot Snapshot)>();
        foreach (var file in Directory.GetFiles(AppPaths.SnapshotDirectory, "snapshot-*.json"))
        {
            try
            {
                var snapshot = await JsonFile.ReadAsync<SystemStateSnapshot>(file);
                if (snapshot is not null) result.Add((file, snapshot));
            }
            catch (Exception ex)
            {
                AppLog.Warn($"Snapshot ilegível {file}: {ex.Message}");
            }
        }

        return result.OrderByDescending(item => item.Snapshot.CapturedAt).ToArray();
    }

    private static void Prune()
    {
        foreach (var file in Directory.GetFiles(AppPaths.SnapshotDirectory, "snapshot-*.json")
                     .OrderByDescending(path => path).Skip(MaxSnapshots))
        {
            try { File.Delete(file); }
            catch { }
        }
    }

    private static bool IsRebootPending()
    {
        try
        {
            using (var cbs = Registry.LocalMachine.OpenSubKey(
                       @"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending"))
                if (cbs is not null) return true;

            using (var update = Registry.LocalMachine.OpenSubKey(
                       @"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired"))
                if (update is not null) return true;

            using var session = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager");
            return session?.GetValue("PendingFileRenameOperations") is string[] { Length: > 0 };
        }
        catch
        {
            return false;
        }
    }

    private static (string Edition, string Display) ReadWindowsEdition()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            return (key?.GetValue("EditionID")?.ToString() ?? "Windows",
                key?.GetValue("DisplayVersion")?.ToString() ?? "");
        }
        catch
        {
            return ("Windows", "");
        }
    }

    private static void Add(List<TrackedState> items, string key, string label, string value) =>
        items.Add(new TrackedState(key, label, value));
}
