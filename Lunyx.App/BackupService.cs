using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Lunyx.App;

public sealed record BackupFile(string Name, string Sha256);

public sealed record BackupManifest(
    Guid EntryId,
    string Kind,
    DateTimeOffset CreatedAt,
    int WindowsBuild,
    string Target,
    string ValueName,
    IReadOnlyList<BackupFile> Files);

public sealed record PowerPlanBackup(Guid ActiveScheme, string ActiveName, DateTimeOffset CapturedAt);

public static class BackupService
{
    public const string ManifestName = "manifest.json";

    public static string DirectoryFor(Guid entryId) =>
        Path.Combine(AppPaths.BackupRoot, entryId.ToString("N"));

    public static async Task<string> CreateRegistryBackupAsync(Guid entryId, RegistryValueSnapshot snapshot)
    {
        var directory = DirectoryFor(entryId);
        Directory.CreateDirectory(directory);

        await JsonFile.WriteAtomicAsync(Path.Combine(directory, "registry.json"), snapshot);

        // Export legível da chave inteira, útil para resgate manual. O restore do app
        // usa registry.json (valor individual), nunca o .reg inteiro.
        try
        {
            using var root = RegistryValueSnapshot.OpenRoot(snapshot.Hive);
            using var key = root.OpenSubKey(snapshot.KeyPath);
            if (key is not null)
            {
                var hiveAlias = snapshot.Hive.ToUpperInvariant() switch
                {
                    "HKCU" or "HKEY_CURRENT_USER" => "HKEY_CURRENT_USER",
                    "HKLM" or "HKEY_LOCAL_MACHINE" => "HKEY_LOCAL_MACHINE",
                    _ => snapshot.Hive
                };
                await ProcessRunner.RunAsync("reg.exe", new[]
                {
                    "export", $"{hiveAlias}\\{snapshot.KeyPath}",
                    Path.Combine(directory, "key-export.reg"), "/y"
                });
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Backup: export .reg opcional falhou para {snapshot.Hive}\\{snapshot.KeyPath}: {ex.Message}");
        }

        var manifest = await BuildManifestAsync(entryId, "RegistryValue",
            $"{snapshot.Hive}\\{snapshot.KeyPath}", snapshot.ValueName, directory);
        await WriteManifestAsync(directory, manifest);
        return directory;
    }

    public static async Task<string> CreateTimerBackupAsync(Guid entryId, TimerResolutionState state)
    {
        var directory = DirectoryFor(entryId);
        Directory.CreateDirectory(directory);
        await JsonFile.WriteAtomicAsync(Path.Combine(directory, "timer.json"), state);
        var manifest = await BuildManifestAsync(entryId, "TimerResolution",
            "Resolução do timer", "current", directory);
        await WriteManifestAsync(directory, manifest);
        return directory;
    }

    public static async Task<string> CreateProcessBackupAsync(Guid entryId, ProcessPriorityState state)
    {
        var directory = DirectoryFor(entryId);
        Directory.CreateDirectory(directory);
        await JsonFile.WriteAtomicAsync(Path.Combine(directory, "process.json"), state);
        var manifest = await BuildManifestAsync(entryId, "ProcessPriority",
            $"Processo {state.ProcessName} ({state.ProcessId})", "priority", directory);
        await WriteManifestAsync(directory, manifest);
        return directory;
    }

    public static async Task<string> CreateSuspensionBackupAsync(Guid entryId, SuspendedProcessState state)
    {
        var directory = DirectoryFor(entryId);
        Directory.CreateDirectory(directory);
        await JsonFile.WriteAtomicAsync(Path.Combine(directory, "suspended-process.json"), state);
        var manifest = await BuildManifestAsync(entryId, "ProcessSuspension",
            $"Processo {state.ProcessName} ({state.ProcessId})", "suspended", directory);
        await WriteManifestAsync(directory, manifest);
        return directory;
    }

    public static async Task<string> CreateServiceBackupAsync(Guid entryId, ServiceState state)
    {
        var directory = DirectoryFor(entryId);
        Directory.CreateDirectory(directory);
        await JsonFile.WriteAtomicAsync(Path.Combine(directory, "service.json"), state);
        var manifest = await BuildManifestAsync(entryId, "ServiceStartup",
            "Serviço " + state.ServiceName, "start", directory);
        await WriteManifestAsync(directory, manifest);
        return directory;
    }

    public static async Task<string> CreateTaskBackupAsync(Guid entryId, string taskPath, string xml)
    {
        var directory = DirectoryFor(entryId);
        Directory.CreateDirectory(directory);
        // O schtasks exige que o arquivo corresponda à declaração UTF-16 do XML.
        await File.WriteAllTextAsync(Path.Combine(directory, "task.xml"), xml, Encoding.Unicode);
        await JsonFile.WriteAtomicAsync(Path.Combine(directory, "task.json"), new TaskBackup(taskPath));
        var manifest = await BuildManifestAsync(entryId, "ScheduledTask", taskPath, "enabled", directory);
        await WriteManifestAsync(directory, manifest);
        return directory;
    }

    public static async Task<string> CreatePowerPlanBackupAsync(Guid entryId, Guid activeScheme, string activeName)
    {
        var directory = DirectoryFor(entryId);
        Directory.CreateDirectory(directory);

        await JsonFile.WriteAtomicAsync(Path.Combine(directory, "power.json"),
            new PowerPlanBackup(activeScheme, activeName, DateTimeOffset.Now));

        // Exporta o plano ativo como .pow (backup real, reimportável com powercfg /import).
        try
        {
            await ProcessRunner.RunAsync("powercfg.exe", new[]
            {
                "/export", Path.Combine(directory, "active-plan.pow"), activeScheme.ToString()
            });
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Backup: export do plano de energia falhou: {ex.Message}");
        }

        var manifest = await BuildManifestAsync(entryId, "PowerPlan", "Plano de energia ativo", "", directory);
        await WriteManifestAsync(directory, manifest);
        return directory;
    }

    public static async Task<BackupManifest> ReadManifestAsync(string backupDirectory)
    {
        var path = Path.Combine(backupDirectory, ManifestName);
        if (!File.Exists(path))
            throw new InvalidDataException("Manifesto de backup ausente.");
        return await JsonFile.ReadAsync<BackupManifest>(path)
            ?? throw new InvalidDataException("Manifesto de backup inválido.");
    }

    public static async Task VerifyAsync(string backupDirectory)
    {
        if (!Directory.Exists(backupDirectory))
            throw new DirectoryNotFoundException($"Pasta de backup não encontrada: {backupDirectory}");
        var manifest = await ReadManifestAsync(backupDirectory);
        foreach (var file in manifest.Files)
        {
            var path = Path.Combine(backupDirectory, file.Name);
            if (!File.Exists(path))
                throw new InvalidDataException($"Arquivo de backup ausente: {file.Name}");
            var hash = await HashAsync(path);
            if (!string.Equals(hash, file.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Hash não confere para {file.Name}. Backup pode estar corrompido.");
        }
    }

    public static async Task<string> HashAsync(string path)
    {
        await using var stream = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(stream);
        return Convert.ToHexString(hash);
    }

    private static async Task<BackupManifest> BuildManifestAsync(Guid entryId, string kind, string target,
        string valueName, string directory)
    {
        var files = new List<BackupFile>();
        foreach (var path in Directory.EnumerateFiles(directory).OrderBy(x => x))
        {
            var name = Path.GetFileName(path);
            if (string.Equals(name, ManifestName, StringComparison.OrdinalIgnoreCase)) continue;
            files.Add(new BackupFile(name, await HashAsync(path)));
        }

        return new BackupManifest(entryId, kind, DateTimeOffset.Now, Environment.OSVersion.Version.Build,
            target, valueName, files);
    }

    private static Task WriteManifestAsync(string directory, BackupManifest manifest) =>
        JsonFile.WriteAtomicAsync(Path.Combine(directory, ManifestName), manifest);
}
