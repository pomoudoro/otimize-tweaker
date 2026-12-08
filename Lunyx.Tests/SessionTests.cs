using Lunyx.App;

namespace Lunyx.Tests;

public class SessionTests
{
    private static TweakDefinition Tweak(string id) =>
        new(id, "Fake " + id, "Teste", "tweak de teste", ChangeKind.Informational,
            ChangeScope.TemporarySession, ChangeReversibility.Reversible, new object());

    private static GamingSessionService CreateService(FakeExecutor executor) =>
        new(new Dictionary<ChangeKind, IChangeExecutor> { [executor.Kind] = executor });

    [Fact]
    public async Task Start_and_end_restore_all_temporary_changes()
    {
        using var data = new IsolatedDataRoot();
        var executor = new FakeExecutor();
        var service = CreateService(executor);

        var start = await service.StartAsync(new[] { Tweak("a"), Tweak("b") });
        Assert.True(start.Success);
        Assert.Equal(2, start.Entries.Count);
        Assert.NotNull(await GamingSessionService.ReadJournalAsync());

        var end = await service.EndAsync();

        Assert.True(end.Success);
        Assert.Equal("original", executor.Current);
        Assert.All(end.Entries, entry => Assert.Equal(ChangeStatus.Restored, entry.State));
        Assert.Null(await GamingSessionService.ReadJournalAsync());
    }

    [Fact]
    public async Task Start_is_refused_while_leftovers_exist()
    {
        using var data = new IsolatedDataRoot();
        var executor = new FakeExecutor();
        var service = CreateService(executor);

        var start = await service.StartAsync(new[] { Tweak("a") });
        Assert.True(start.Success);

        var second = await service.StartAsync(new[] { Tweak("b") });
        Assert.False(second.Success);

        // Mesmo sem journal, o ledger com ajuste temporário pendente bloqueia nova sessão.
        await GamingSessionService.DeleteJournalAsync();
        var third = await service.StartAsync(new[] { Tweak("c") });
        Assert.False(third.Success);
    }

    [Fact]
    public async Task Recovery_detects_session_left_by_crash_and_restores_it()
    {
        using var data = new IsolatedDataRoot();
        var executor = new FakeExecutor();

        var start = await CreateService(executor).StartAsync(new[] { Tweak("a"), Tweak("b") });
        Assert.True(start.Success);

        // Simula crash: nenhum End, um novo processo abre depois.
        var recovery = await RecoveryService.InspectAsync();
        Assert.True(recovery.HasPending);
        Assert.Equal(2, recovery.EntryCount);

        var end = await CreateService(executor).EndAsync();

        Assert.True(end.Success);
        Assert.Equal("original", executor.Current);
        Assert.False((await RecoveryService.InspectAsync()).HasPending);
    }

    [Fact]
    public async Task Conflict_on_end_keeps_entry_for_manual_decision()
    {
        using var data = new IsolatedDataRoot();
        var executor = new FakeExecutor();
        var service = CreateService(executor);
        await service.StartAsync(new[] { Tweak("a") });

        executor.Current = "mudado-por-fora";
        var end = await service.EndAsync();

        Assert.False(end.Success);
        Assert.Contains(end.Entries, entry => entry.State == ChangeStatus.Conflict);
        Assert.True((await RecoveryService.InspectAsync()).HasPending);

        var forced = await service.EndAsync(force: true);
        Assert.True(forced.Success);
        Assert.Equal("original", executor.Current);
    }

    [Fact]
    public async Task Failed_restore_keeps_the_journal_for_context()
    {
        using var data = new IsolatedDataRoot();
        var executor = new FakeExecutor { FailRestore = true };
        var service = CreateService(executor);
        await service.StartAsync(new[] { Tweak("a") });

        var first = await service.EndAsync();

        Assert.False(first.Success);
        Assert.NotNull(await GamingSessionService.ReadJournalAsync());

        executor.FailRestore = false;
        var second = await service.EndAsync();

        Assert.True(second.Success);
        Assert.Null(await GamingSessionService.ReadJournalAsync());
    }

    [Fact]
    public async Task Failed_restore_stays_pending_and_can_be_retried()
    {
        using var data = new IsolatedDataRoot();
        var executor = new FakeExecutor { FailRestore = true };
        var service = CreateService(executor);
        await service.StartAsync(new[] { Tweak("a") });

        var first = await service.EndAsync();
        Assert.False(first.Success);
        Assert.Contains(first.Entries, entry => entry.State == ChangeStatus.RestoreFailed);

        executor.FailRestore = false;
        var second = await service.EndAsync();

        Assert.True(second.Success);
        Assert.Equal("original", executor.Current);
    }
}
