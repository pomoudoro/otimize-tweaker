using System.Diagnostics;
using System.IO;

namespace Lunyx.App;

public sealed record GameProcess(int Id, string Name, string ExecutablePath);

public interface IGameProcessProvider
{
    IReadOnlyList<GameProcess> Find(string executablePath);
}

public sealed class SystemGameProcessProvider : IGameProcessProvider
{
    public IReadOnlyList<GameProcess> Find(string executablePath)
    {
        var fullPath = Path.GetFullPath(executablePath);
        var processName = Path.GetFileNameWithoutExtension(fullPath);
        if (string.IsNullOrWhiteSpace(processName)) return Array.Empty<GameProcess>();

        // Filtra pelo nome antes de abrir módulos: MainModule é caro e falha em
        // processo protegido. GetProcessesByName toca só nos candidatos do jogo.
        var results = new List<GameProcess>();
        foreach (var process in Process.GetProcessesByName(processName))
        {
            try
            {
                var file = process.MainModule?.FileName;
                if (file is not null &&
                    string.Equals(Path.GetFullPath(file), fullPath, StringComparison.OrdinalIgnoreCase))
                    results.Add(new GameProcess(process.Id, process.ProcessName, file));
            }
            catch
            {
                // Processo protegido ou sem acesso ao módulo.
            }
            finally
            {
                process.Dispose();
            }
        }
        return results;
    }
}

public sealed class GameWatcher : IDisposable
{
    private readonly IGameProcessProvider _provider;
    private readonly TimeSpan _pollInterval;
    private readonly TimeSpan _gracePeriod;
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private GameProcess? _current;
    private DateTimeOffset? _exitSeenAt;

    public GameWatcher(IGameProcessProvider provider, TimeSpan? pollInterval = null, TimeSpan? gracePeriod = null)
    {
        _provider = provider;
        _pollInterval = pollInterval ?? TimeSpan.FromSeconds(5);
        _gracePeriod = gracePeriod ?? TimeSpan.FromSeconds(8);
    }

    public event Func<GameProcess, Task>? GameStarted;
    public event Func<GameProcess, Task>? GameStopped;

    public bool IsRunning => _loop is { IsCompleted: false };
    public string? ExecutablePath { get; private set; }

    public void Start(string executablePath)
    {
        Stop();
        ExecutablePath = executablePath;
        _cts = new CancellationTokenSource();
        _loop = Task.Run(() => LoopAsync(executablePath, _cts.Token));
    }

    public void Stop()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
        _loop = null;
        _current = null;
        _exitSeenAt = null;
    }

    public void Dispose() => Stop();

    private async Task LoopAsync(string executablePath, CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var match = _provider.Find(executablePath).FirstOrDefault();
                if (match is not null)
                {
                    _exitSeenAt = null;
                    if (_current is null || _current.Id != match.Id)
                    {
                        _current = match;
                        if (GameStarted is not null) await GameStarted(match);
                    }
                }
                else if (_current is not null)
                {
                    _exitSeenAt ??= DateTimeOffset.Now;
                    if (DateTimeOffset.Now - _exitSeenAt >= _gracePeriod)
                    {
                        var stopped = _current;
                        _current = null;
                        _exitSeenAt = null;
                        if (GameStopped is not null) await GameStopped(stopped);
                    }
                }

                await Task.Delay(_pollInterval, cancellationToken);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            AppLog.Error("Falha no monitoramento de jogo", ex);
        }
    }
}
