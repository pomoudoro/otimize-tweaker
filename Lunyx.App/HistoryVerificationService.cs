namespace Lunyx.App;

public sealed record HistoryCheckItem(Guid EntryId, string Action, string Result, bool Ok);

public sealed record HistoryCheckResult(IReadOnlyList<HistoryCheckItem> Items)
{
    public int OkCount => Items.Count(item => item.Ok);
    public int ChangedCount => Items.Count(item => !item.Ok);
    public bool AllOk => Items.All(item => item.Ok);
}

public sealed class HistoryVerificationService
{
    private const int MaxParallel = 4;

    private readonly IReadOnlyDictionary<ChangeKind, IChangeExecutor> _executors;

    public HistoryVerificationService(IReadOnlyDictionary<ChangeKind, IChangeExecutor>? executors = null) =>
        _executors = executors ?? ExecutorRegistry.CreateDefault();

    public async Task<HistoryCheckResult> CheckAsync(CancellationToken cancellationToken = default)
    {
        var entries = (await ChangeLedger.ReadAsync())
            .Where(entry => !string.IsNullOrWhiteSpace(entry.BackupPath) &&
                            _executors.ContainsKey(entry.Kind))
            .ToArray();

        // Cada verificação pode disparar processos externos (powercfg/schtasks);
        // limitar a concorrência mantém a ordem dos itens sem serializar tudo.
        using var gate = new SemaphoreSlim(MaxParallel, MaxParallel);
        var tasks = entries.Select(async entry =>
        {
            await gate.WaitAsync(cancellationToken);
            try
            {
                return await CheckEntryAsync(entry, cancellationToken);
            }
            finally
            {
                gate.Release();
            }
        }).ToArray();

        var items = await Task.WhenAll(tasks);
        return new HistoryCheckResult(items);
    }

    private async Task<HistoryCheckItem> CheckEntryAsync(ChangeEntry entry, CancellationToken cancellationToken)
    {
        var executor = _executors[entry.Kind];
        try
        {
            var current = await executor.ReadCurrentStateAsync(entry, cancellationToken);
            if (current == entry.AppliedState)
                return new(entry.Id, entry.Action, "Aplicado, como registrado.", true);
            if (current == entry.OriginalState)
                return new(entry.Id, entry.Action,
                    entry.State == ChangeStatus.Restored
                        ? "Restaurado, como registrado."
                        : "Já está no estado original (restaurado ou alterado por fora).", true);
            if (entry.Kind == ChangeKind.TimerResolution)
                return new(entry.Id, entry.Action,
                    "Timer global; estado efetivo atual: " + current, true);
            return new(entry.Id, entry.Action,
                "Estado atual difere do registrado: " + current, false);
        }
        catch (Exception ex)
        {
            return new(entry.Id, entry.Action, "Falha ao verificar: " + ex.Message, false);
        }
    }
}
