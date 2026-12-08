using Lunyx.App;

namespace Lunyx.Tests;

public class GameWatcherTests
{
    private sealed class FakeProvider : IGameProcessProvider
    {
        private readonly object _gate = new();
        private readonly List<GameProcess> _processes = new();

        public void Set(params GameProcess[] processes)
        {
            lock (_gate)
            {
                _processes.Clear();
                _processes.AddRange(processes);
            }
        }

        public IReadOnlyList<GameProcess> Find(string executablePath)
        {
            lock (_gate)
                return _processes
                    .Where(process => process.ExecutablePath.Equals(executablePath, StringComparison.OrdinalIgnoreCase))
                    .ToArray();
        }
    }

    [Fact]
    public async Task Watcher_detects_game_start_and_stop()
    {
        var provider = new FakeProvider();
        var started = new TaskCompletionSource<GameProcess>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopped = new TaskCompletionSource<GameProcess>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var watcher = new GameWatcher(provider,
            TimeSpan.FromMilliseconds(20), TimeSpan.FromMilliseconds(50));
        watcher.GameStarted += process => { started.TrySetResult(process); return Task.CompletedTask; };
        watcher.GameStopped += process => { stopped.TrySetResult(process); return Task.CompletedTask; };

        watcher.Start(@"C:\Games\jogo.exe");
        provider.Set(new GameProcess(123, "jogo", @"C:\Games\jogo.exe"));

        var startedProcess = await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(123, startedProcess.Id);

        provider.Set();
        var stoppedProcess = await stopped.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(123, stoppedProcess.Id);
    }

    [Fact]
    public async Task Watcher_ignores_other_executables()
    {
        var provider = new FakeProvider();
        provider.Set(new GameProcess(99, "outro", @"C:\Games\outro.exe"));
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var watcher = new GameWatcher(provider,
            TimeSpan.FromMilliseconds(20), TimeSpan.FromMilliseconds(50));
        watcher.GameStarted += _ => { started.TrySetResult(); return Task.CompletedTask; };

        watcher.Start(@"C:\Games\jogo.exe");
        await Task.Delay(150);

        Assert.False(started.Task.IsCompleted);
    }
}

public class ProcessPriorityTests
{
    [Fact]
    public async Task Process_priority_apply_and_restore()
    {
        using var data = new IsolatedDataRoot();
        var tweak = new TweakDefinition("p", "Prioridade", "Teste", "",
            ChangeKind.ProcessPriority, ChangeScope.TemporarySession, ChangeReversibility.Reversible,
            new ProcessPriorityTweakPayload(Environment.ProcessId, "testhost"));
        var executor = new ProcessPriorityExecutor();

        var entry = await executor.ApplyAsync(tweak, "sessao-teste");
        Assert.True(entry.State == ChangeStatus.Verified, entry.Error);

        await executor.RestoreFromBackupAsync(entry);

        Assert.Equal(entry.OriginalState, await executor.ReadCurrentStateAsync(entry));
    }
}
