using System.IO;
using System.IO.Compression;

namespace Lunyx.App;

public sealed record PruneResult(int RemovedBackups, long FreedBytes);

public static class BackupMaintenanceService
{
    public static async Task<string> ExportAsync(string destinationZip)
    {
        AppPaths.EnsureDirectories();
        var directory = Path.GetDirectoryName(destinationZip);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        var temp = destinationZip + ".tmp";
        if (File.Exists(temp)) File.Delete(temp);

        using (var archive = ZipFile.Open(temp, ZipArchiveMode.Create))
        {
            if (File.Exists(AppPaths.LedgerPath))
                archive.CreateEntryFromFile(AppPaths.LedgerPath, "change-ledger.json");

            foreach (var file in Directory.EnumerateFiles(AppPaths.BackupRoot, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(AppPaths.BackupRoot, file).Replace('\\', '/');
                archive.CreateEntryFromFile(file, "Backups/" + relative);
            }

            var readme = archive.CreateEntry("LEIA-ME.txt");
            await using (var stream = readme.Open())
            await using (var writer = new StreamWriter(stream))
            {
                await writer.WriteLineAsync(
                    "Exportação de backups do Lunyx." + Environment.NewLine +
                    "Contém o change-ledger.json e os backups por entrada." + Environment.NewLine +
                    "Para restaurar, use o aplicativo: os arquivos registry.json/power.json são a fonte de verdade." + Environment.NewLine +
                    $"Gerado em {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}.");
            }
        }

        File.Move(temp, destinationZip, true);
        AppLog.Info($"Backups exportados para {destinationZip}");
        return destinationZip;
    }

    public static async Task<PruneResult> PruneAsync(TimeSpan olderThan)
    {
        var cutoff = DateTimeOffset.Now - olderThan;
        var entries = await ChangeLedger.ReadAsync();
        var removed = 0;
        long bytes = 0;

        foreach (var entry in entries.Where(entry =>
                     entry.State == ChangeStatus.Restored &&
                     entry.RestoredAt is not null && entry.RestoredAt < cutoff &&
                     !string.IsNullOrWhiteSpace(entry.BackupPath) && Directory.Exists(entry.BackupPath)))
        {
            try
            {
                var size = SizeOf(entry.BackupPath);
                Directory.Delete(entry.BackupPath, true);
                await ChangeLedger.UpdateAsync(entry.Id, current => current with { BackupPath = "" });
                removed++;
                bytes += size;
            }
            catch (Exception ex)
            {
                AppLog.Warn($"Retenção: falha ao remover {entry.BackupPath}: {ex.Message}");
            }
        }

        var referenced = (await ChangeLedger.ReadAsync())
            .Where(entry => !string.IsNullOrWhiteSpace(entry.BackupPath))
            .Select(entry => Path.GetFullPath(entry.BackupPath))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var directory in Directory.EnumerateDirectories(AppPaths.BackupRoot))
        {
            try
            {
                if (referenced.Contains(Path.GetFullPath(directory))) continue;
                if (Directory.GetLastWriteTime(directory) >= cutoff.LocalDateTime) continue;
                var size = SizeOf(directory);
                Directory.Delete(directory, true);
                removed++;
                bytes += size;
            }
            catch (Exception ex)
            {
                AppLog.Warn($"Retenção: falha ao remover órfão {directory}: {ex.Message}");
            }
        }

        return new PruneResult(removed, bytes);
    }

    private static long SizeOf(string directory) =>
        new DirectoryInfo(directory).EnumerateFiles("*", SearchOption.AllDirectories).Sum(file => file.Length);
}
