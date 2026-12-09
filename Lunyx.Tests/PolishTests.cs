using Lunyx.App;

namespace Lunyx.Tests;

public class PolishTests
{
    [Fact]
    public async Task Settings_roundtrip()
    {
        using var data = new IsolatedDataRoot();
        var settings = new AppSettings(true, DateTimeOffset.Now);

        await SettingsService.SaveAsync(settings);

        Assert.Equal(settings, await SettingsService.LoadAsync());
    }

    [Fact]
    public async Task Settings_default_when_missing()
    {
        using var data = new IsolatedDataRoot();

        var settings = await SettingsService.LoadAsync();

        Assert.False(settings.FirstRunCompleted);
    }

    [Fact]
    public async Task Settings_preserve_benchmark_and_session_preferences()
    {
        using var data = new IsolatedDataRoot();
        var settings = new AppSettings(true, DateTimeOffset.Now,
            PresentMonPath: @"C:\Tools\PresentMon.exe",
            BenchmarkProcess: "cs2",
            SessionPreset: 2);

        await SettingsService.SaveAsync(settings);
        var loaded = await SettingsService.LoadAsync();

        Assert.Equal(@"C:\Tools\PresentMon.exe", loaded.PresentMonPath);
        Assert.Equal("cs2", loaded.BenchmarkProcess);
        Assert.Equal(2, loaded.SessionPreset);
        Assert.True(loaded.FirstRunCompleted);
    }

    [Fact]
    public async Task Settings_without_preferences_tolerate_legacy_file()
    {
        using var data = new IsolatedDataRoot();
        File.WriteAllText(AppPaths.SettingsPath,
            "{\"FirstRunCompleted\":true,\"FirstRunAt\":\"2026-01-01T10:00:00+00:00\"}");

        var settings = await SettingsService.LoadAsync();

        Assert.True(settings.FirstRunCompleted);
        Assert.Null(settings.PresentMonPath);
        Assert.Null(settings.BenchmarkProcess);
        Assert.Null(settings.SessionPreset);
    }

    [Fact]
    public void History_filters_split_entries()
    {
        var entries = new[]
        {
            new ChangeEntry
            {
                Scope = ChangeScope.TemporarySession, State = ChangeStatus.Verified,
                Reversibility = ChangeReversibility.Reversible, BackupPath = "x"
            },
            new ChangeEntry
            {
                Scope = ChangeScope.Permanent, State = ChangeStatus.Applied,
                Reversibility = ChangeReversibility.Irreversible
            },
            new ChangeEntry
            {
                Scope = ChangeScope.TemporarySession, State = ChangeStatus.Conflict,
                Reversibility = ChangeReversibility.Reversible, BackupPath = "x"
            },
            new ChangeEntry
            {
                Scope = ChangeScope.TemporarySession, State = ChangeStatus.Restored,
                Reversibility = ChangeReversibility.Reversible, BackupPath = "x"
            }
        };

        Assert.Equal(4, HistoryFilterService.Apply(entries, HistoryFilter.All).Count);
        Assert.Equal(3, HistoryFilterService.Apply(entries, HistoryFilter.Temporary).Count);
        Assert.Single(HistoryFilterService.Apply(entries, HistoryFilter.Permanent));
        Assert.Equal(2, HistoryFilterService.Apply(entries, HistoryFilter.Restorable).Count);
        Assert.Single(HistoryFilterService.Apply(entries, HistoryFilter.Conflicts));
        Assert.Single(HistoryFilterService.Apply(entries, HistoryFilter.Restored));
    }
}
