using System.IO;
using System.IO.Compression;
using Lunyx.App;
using Microsoft.Win32;

namespace Lunyx.Tests;

public class MaintenanceTests
{
    [Fact]
    public async Task Export_creates_zip_with_ledger_backups_and_readme()
    {
        using var data = new IsolatedDataRoot();
        var entry = new ChangeEntry
        {
            Action = "Teste",
            Scope = ChangeScope.TemporarySession,
            Reversibility = ChangeReversibility.Reversible,
            State = ChangeStatus.Restored
        };
        await ChangeLedger.AddAsync(entry);
        var backup = Path.Combine(AppPaths.BackupRoot, entry.Id.ToString("N"));
        Directory.CreateDirectory(backup);
        await File.WriteAllTextAsync(Path.Combine(backup, "registry.json"), "{}");

        var zip = Path.Combine(data.Root, "export.zip");
        await BackupMaintenanceService.ExportAsync(zip);

        using var archive = ZipFile.OpenRead(zip);
        Assert.Contains(archive.Entries, e => e.FullName == "change-ledger.json");
        Assert.Contains(archive.Entries, e => e.FullName.StartsWith("Backups/"));
        Assert.Contains(archive.Entries, e => e.FullName == "LEIA-ME.txt");
    }

    [Fact]
    public async Task Prune_removes_old_restored_backups_and_orphans_but_keeps_recent()
    {
        using var data = new IsolatedDataRoot();

        var oldBackup = Path.Combine(AppPaths.BackupRoot, "old");
        var recentBackup = Path.Combine(AppPaths.BackupRoot, "recent");
        var orphan = Path.Combine(AppPaths.BackupRoot, "orphan");
        foreach (var dir in new[] { oldBackup, recentBackup, orphan })
        {
            Directory.CreateDirectory(dir);
            await File.WriteAllTextAsync(Path.Combine(dir, "file.txt"), "x");
        }
        Directory.SetLastWriteTime(orphan, DateTime.Now.AddDays(-60));

        var oldEntry = new ChangeEntry
        {
            Action = "Antigo", Scope = ChangeScope.TemporarySession,
            Reversibility = ChangeReversibility.Reversible, State = ChangeStatus.Restored,
            RestoredAt = DateTimeOffset.Now.AddDays(-60), BackupPath = oldBackup
        };
        var recentEntry = oldEntry with
        {
            Id = Guid.NewGuid(), Action = "Recente", RestoredAt = DateTimeOffset.Now.AddDays(-1),
            BackupPath = recentBackup
        };
        await ChangeLedger.AddAsync(oldEntry);
        await ChangeLedger.AddAsync(recentEntry);

        var result = await BackupMaintenanceService.PruneAsync(TimeSpan.FromDays(30));

        Assert.Equal(2, result.RemovedBackups);
        Assert.False(Directory.Exists(oldBackup));
        Assert.True(Directory.Exists(recentBackup));
        Assert.False(Directory.Exists(orphan));
        Assert.Equal("", (await ChangeLedger.FindAsync(oldEntry.Id))!.BackupPath);
        Assert.Equal(recentBackup, (await ChangeLedger.FindAsync(recentEntry.Id))!.BackupPath);
    }

    [Fact]
    public async Task Game_profile_builds_gpu_and_layer_tweaks()
    {
        var exe = Path.Combine(Path.GetTempPath(), "lunyx-game-" + Guid.NewGuid().ToString("N") + ".exe");
        await File.WriteAllBytesAsync(exe, Array.Empty<byte>());
        try
        {
            var profile = GameProfileService.Build(exe, highDpiAware: false);

            Assert.Equal(Path.GetFullPath(exe), profile.Executable);
            Assert.Equal(2, profile.Tweaks.Count);
            var gpu = Assert.IsType<RegistryTweakPayload>(profile.Tweaks[0].Payload);
            Assert.Equal(GameProfileService.GpuPreferencesKey, gpu.KeyPath);
            Assert.Equal(profile.Executable, gpu.ValueName);
            Assert.Equal("GpuPreference=2;", gpu.Data);
            var layer = Assert.IsType<RegistryTweakPayload>(profile.Tweaks[1].Payload);
            Assert.Equal(GameProfileService.LayersKey, layer.KeyPath);
            Assert.Equal("~ DISABLEDXMAXIMIZEDWINDOWEDMODE", layer.Data);

            var highDpi = GameProfileService.Build(exe, highDpiAware: true);
            Assert.Equal("~ DISABLEDXMAXIMIZEDWINDOWEDMODE HIGHDPIAWARE",
                ((RegistryTweakPayload)highDpi.Tweaks[1].Payload).Data);

            Assert.Throws<FileNotFoundException>(() => GameProfileService.Build(exe + ".missing", false));
        }
        finally
        {
            File.Delete(exe);
        }
    }
}
