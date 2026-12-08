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
