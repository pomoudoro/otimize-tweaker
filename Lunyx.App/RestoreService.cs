using System.IO;

namespace Lunyx.App;

public sealed record RestoreResult(bool Success, bool Conflict, string Message, ChangeEntry? Entry);

public sealed class RestoreService
{
    private readonly IReadOnlyDictionary<ChangeKind, IChangeExecutor> _executors;

    public RestoreService(IReadOnlyDictionary<ChangeKind, IChangeExecutor>? executors = null) =>
        _executors = executors ?? ExecutorRegistry.CreateDefault();

    public async Task<RestoreResult> RestoreAsync(Guid entryId, bool force = false,
        CancellationToken cancellationToken = default)
    {
        var entry = await ChangeLedger.FindAsync(entryId);
        if (entry is null) return new(false, false, "Entrada não encontrada no histórico.", null);

        if (entry.Reversibility != ChangeReversibility.Reversible)
            return new(false, false, "Esta ação é irreversível e não pode ser restaurada.", entry);

        if (entry.State == ChangeStatus.Restored)
            return new(true, false, "Esta entrada já foi restaurada.", entry);

        if (string.IsNullOrWhiteSpace(entry.BackupPath) || !Directory.Exists(entry.BackupPath))
        {
            var failed = await ChangeLedger.UpdateAsync(entryId, x => x with
            {
                State = ChangeStatus.RestoreFailed,
                Error = "Backup ausente. Nada foi alterado."
            });
            return new(false, false, "Backup ausente. Nada foi alterado.", failed);
        }

        if (!_executors.TryGetValue(entry.Kind, out var executor))
            return new(false, false, $"Não existe executor de restauração para {entry.Kind}.", entry);

        try
        {
            await executor.VerifyBackupAsync(entry, cancellationToken);
            var current = await executor.ReadCurrentStateAsync(entry, cancellationToken);

            if (current == entry.OriginalState)
            {
                var already = await ChangeLedger.UpdateAsync(entryId, x => x with
                {
                    State = ChangeStatus.Restored,
                    RestoredAt = DateTimeOffset.Now,
                    Error = ""
                });
                return new(true, false, "O sistema já estava no estado original; entrada marcada como restaurada.", already);
            }

            // O timer é um recurso global e volátil: outro processo pode tê-lo alterado
            // sem que isso seja um conflito de valor. A restauração só libera a requisição.
            var bestEffort = entry.Kind == ChangeKind.TimerResolution;

            if (!bestEffort && !force && current != entry.AppliedState)
            {
                var conflict = await ChangeLedger.UpdateAsync(entryId, x => x with
                {
                    State = ChangeStatus.Conflict,
                    Error = $"O estado atual difere do que o Lunyx aplicou. Atual: {current}"
                });
                return new(false, true,
                    "Conflito: o valor foi alterado por outro programa ou por você. Nada foi sobrescrito.", conflict);
            }

            await executor.RestoreFromBackupAsync(entry, cancellationToken);
            var after = await executor.ReadCurrentStateAsync(entry, cancellationToken);
            if (after == entry.OriginalState || bestEffort)
            {
                var restored = await ChangeLedger.UpdateAsync(entryId, x => x with
                {
                    State = ChangeStatus.Restored,
                    RestoredAt = DateTimeOffset.Now,
                    Error = ""
                });
                return new(true, false, "Restaurado ao estado original.", restored);
            }

            var mismatch = await ChangeLedger.UpdateAsync(entryId, x => x with
            {
                State = ChangeStatus.RestoreFailed,
                Error = $"Restauração aplicada, mas o estado final não confere. Atual: {after}; esperado: {entry.OriginalState}"
            });
            return new(false, false, "Restauração aplicada, mas a verificação final falhou.", mismatch);
        }
        catch (Exception ex)
        {
            AppLog.Error($"Falha ao restaurar entrada {entryId}", ex);
            var failed = await ChangeLedger.UpdateAsync(entryId, x => x with
            {
                State = ChangeStatus.RestoreFailed,
                Error = ex.Message
            });
            return new(false, false, "Falha ao restaurar: " + ex.Message, failed);
        }
    }
}
