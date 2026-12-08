using System.IO;
using Lunyx.App;

namespace Lunyx.Tests;

public class NetworkTimerTests
{
    [Fact]
    public void Session_catalog_includes_mmcss_timer_and_network_tweaks()
    {
        var tweaks = TweakCatalog.BuildSessionTweaks();

        Assert.Contains(tweaks, tweak => tweak.Id == "session.mmcss.responsiveness");
        Assert.Contains(tweaks, tweak => tweak.Id == "session.mmcss.throttling");
        Assert.Contains(tweaks, tweak => tweak.Id == "session.timer");
        Assert.True(tweaks.Count >= TweakCatalog.SessionTweaks.Count);
        Assert.All(tweaks, tweak => Assert.Equal(ChangeScope.TemporarySession, tweak.Scope));
    }

    [Fact]
    public void Network_interface_tweaks_target_hklm_registry_values()
    {
        var interfaces = NetworkTweaks.GetActiveInterfaceIds();
        var tweaks = NetworkTweaks.BuildInterfaceTweaks();

        Assert.Equal(interfaces.Count * 2, tweaks.Count);
        Assert.All(tweaks, tweak =>
        {
            var payload = Assert.IsType<RegistryTweakPayload>(tweak.Payload);
            Assert.Equal("HKLM", payload.Hive);
            Assert.Contains(payload.ValueName, new[] { "TcpAckFrequency", "TCPNoDelay" });
            Assert.Equal(ChangeScope.TemporarySession, tweak.Scope);
        });
    }

    [Fact]
    public async Task Timer_preview_reports_milliseconds()
    {
        var tweak = TweakCatalog.SessionTweaks.Single(item => item.Id == "session.timer");

        var preview = await new TimerResolutionExecutor().PreviewAsync(tweak);

        Assert.Contains("ms", preview.Current);
        Assert.Contains("ms", preview.Desired);
    }

    [Fact]
    public async Task Timer_backup_roundtrip_is_verifiable()
    {
        using var data = new IsolatedDataRoot();
        var state = new TimerResolutionState(5000, 156250, 156250, 5000, 5000);

        var directory = await BackupService.CreateTimerBackupAsync(Guid.NewGuid(), state);
        await BackupService.VerifyAsync(directory);

        Assert.Equal(state, await JsonFile.ReadAsync<TimerResolutionState>(Path.Combine(directory, "timer.json")));
    }

    [Fact]
    public void Timer_canonical_state_matches_read_format()
    {
        Assert.Equal("effective=5000", TimerResolutionExecutor.Canonical(5000));
    }

    [Fact]
    public async Task Timer_apply_and_restore_roundtrip()
    {
        using var data = new IsolatedDataRoot();
        var executor = new TimerResolutionExecutor();
        var tweak = TweakCatalog.SessionTweaks.Single(item => item.Id == "session.timer");

        var entry = await executor.ApplyAsync(tweak, "sessao-teste");
        Assert.Equal(ChangeStatus.Verified, entry.State);
        Assert.StartsWith("effective=", entry.OriginalState);
        Assert.StartsWith("effective=", entry.AppliedState);

        await executor.RestoreFromBackupAsync(entry);

        Assert.StartsWith("effective=", await executor.ReadCurrentStateAsync(entry));
    }

    [Fact]
    public async Task Timer_restore_is_best_effort_when_global_state_differs()
    {
        using var data = new IsolatedDataRoot();
        var executor = new FakeTimerExecutor();
        var entry = new ChangeEntry
        {
            Kind = ChangeKind.TimerResolution,
            Action = "Timer",
            Scope = ChangeScope.TemporarySession,
            Reversibility = ChangeReversibility.Reversible,
            OriginalState = "effective=10000",
            AppliedState = "effective=5000",
            BackupPath = data.Root,
            State = ChangeStatus.Verified
        };
        await ChangeLedger.AddAsync(entry);

        var result = await new RestoreService(
                new Dictionary<ChangeKind, IChangeExecutor> { [ChangeKind.TimerResolution] = executor })
            .RestoreAsync(entry.Id);

        Assert.True(result.Success);
        Assert.True(executor.Restored);
        Assert.Equal(ChangeStatus.Restored, (await ChangeLedger.FindAsync(entry.Id))!.State);
    }

    private sealed class FakeTimerExecutor : IChangeExecutor
    {
        public ChangeKind Kind => ChangeKind.TimerResolution;
        public string Current { get; set; } = "effective=3000";
        public bool Restored { get; private set; }

        public Task<TweakPreview> PreviewAsync(TweakDefinition tweak, CancellationToken cancellationToken = default) =>
            Task.FromResult(new TweakPreview(tweak.Id, tweak.Name, "timer", Current, "effective=5000"));

        public Task<ChangeEntry> ApplyAsync(TweakDefinition tweak, string sessionId,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<string> ReadCurrentStateAsync(ChangeEntry entry, CancellationToken cancellationToken = default) =>
            Task.FromResult(Current);

        public Task VerifyBackupAsync(ChangeEntry entry, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task RestoreFromBackupAsync(ChangeEntry entry, CancellationToken cancellationToken = default)
        {
            Restored = true;
            Current = entry.OriginalState;
            return Task.CompletedTask;
        }
    }
}
