namespace Lunyx.App;

public sealed record AppSettings(
    bool FirstRunCompleted,
    DateTimeOffset? FirstRunAt,
    string? PresentMonPath = null,
    string? BenchmarkProcess = null,
    int? SessionPreset = null);

public static class SettingsService
{
    public static async Task<AppSettings> LoadAsync()
    {
        try
        {
            return await JsonFile.ReadAsync<AppSettings>(AppPaths.SettingsPath)
                   ?? new AppSettings(false, null);
        }
        catch (Exception ex)
        {
            AppLog.Warn("Falha ao ler settings: " + ex.Message);
            return new AppSettings(false, null);
        }
    }

    public static Task SaveAsync(AppSettings settings) =>
        JsonFile.WriteAtomicAsync(AppPaths.SettingsPath, settings);
}
