using System.IO;

namespace Lunyx.App;

public static class AppPaths
{
    private const string RootOverrideVariable = "LUNYX_DATA_ROOT";

    public static string RootDirectory
    {
        get
        {
            var custom = Environment.GetEnvironmentVariable(RootOverrideVariable);
            return string.IsNullOrWhiteSpace(custom)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lunyx")
                : custom;
        }
    }

    public static string DataDirectory => Path.Combine(RootDirectory, "Data");
    public static string BackupRoot => Path.Combine(RootDirectory, "Backups");
    public static string LogDirectory => Path.Combine(RootDirectory, "Logs");
    public static string QuarantineRoot => Path.Combine(RootDirectory, "Quarantine");
    public static string SnapshotDirectory => Path.Combine(DataDirectory, "Snapshots");
    public static string BenchmarkPath => Path.Combine(DataDirectory, "benchmarks.json");
    public static string BenchmarkComparisonPath => Path.Combine(DataDirectory, "benchmark-comparisons.json");
    public static string SettingsPath => Path.Combine(DataDirectory, "settings.json");
    public static string LedgerPath => Path.Combine(DataDirectory, "change-ledger.json");
    public static string SessionJournalPath => Path.Combine(DataDirectory, "active-session.json");
    public static string LockPath => Path.Combine(DataDirectory, "lunyx.lock");

    public static void EnsureDirectories()
    {
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(BackupRoot);
        Directory.CreateDirectory(LogDirectory);
        Directory.CreateDirectory(QuarantineRoot);
    }
}
