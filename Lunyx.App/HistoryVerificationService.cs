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
    private readonly IReadOnlyDictionary<ChangeKind, IChangeExecutor> _executors;

    public HistoryVerificationService(IReadOnlyDictionary<ChangeKind, IChangeExecutor>? executors = null) =>
        _executors = executors ?? ExecutorRegistry.CreateDefault();

    public async Task<HistoryCheckResult> CheckAsync(CancellationToken cancellationToken = default)
    {
        var entries = await ChangeLedger.ReadAsync();
        var items = new List<HistoryCheckItem>();

        foreach (var entry in entries)
        {
            if (string.IsNullOrWhiteSpace(entry.BackupPath) ||
                !_executors.TryGetValue(entry.Kind, out var executor)) continue;

            try
            {
                var current = await executor.ReadCurrentStateAsync(entry, cancellationToken);
                if (current == entry.AppliedState)
                    items.Add(new(entry.Id, entry.Action, "Aplicado, como registrado.", true));
                else if (current == entry.OriginalState)
                    items.Add(new(entry.Id, entry.Action,
                        entry.State == ChangeStatus.Restored
                            ? "Restaurado, como registrado."
                            : "Já está no estado original (restaurado ou alterado por fora).", true));
                else if (entry.Kind == ChangeKind.TimerResolution)
                    items.Add(new(entry.Id, entry.Action,
                        "Timer global; estado efetivo atual: " + current, true));
                else
                    items.Add(new(entry.Id, entry.Action,
                        "Estado atual difere do registrado: " + current, false));
            }
            catch (Exception ex)
            {
                items.Add(new(entry.Id, entry.Action, "Falha ao verificar: " + ex.Message, false));
            }
        }

        return new HistoryCheckResult(items);
    }
}
