using System.IO;

namespace Lunyx.App;

public sealed record SessionJournal(string SessionId, DateTimeOffset StartedAt, string State, List<Guid> EntryIds);

public sealed record SessionResult(bool Success, string Message, IReadOnlyList<ChangeEntry> Entries);

public sealed class GamingSessionService
{
    private const string ActiveState = "Active";
    private const string EndingState = "Ending";
    private static readonly SemaphoreSlim OperationGate = new(1, 1);

    private readonly IReadOnlyDictionary<ChangeKind, IChangeExecutor> _executors;

    public GamingSessionService(IReadOnlyDictionary<ChangeKind, IChangeExecutor>? executors = null) =>
        _executors = executors ?? ExecutorRegistry.CreateDefault();

    public static async Task<SessionJournal?> ReadJournalAsync()
    {
        try
        {
            return await JsonFile.ReadAsync<SessionJournal>(AppPaths.SessionJournalPath);
        }
        catch (Exception ex)
        {
            AppLog.Error("Falha ao ler o journal da sessão", ex);
            return null;
        }
    }

    public static async Task WriteJournalAsync(SessionJournal journal)
    {
        using var fileLock = await FileLock.AcquireAsync(TimeSpan.FromSeconds(15));
        await JsonFile.WriteAtomicAsync(AppPaths.SessionJournalPath, journal);
    }

    public static async Task DeleteJournalAsync()
    {
        using var fileLock = await FileLock.AcquireAsync(TimeSpan.FromSeconds(15));
        if (File.Exists(AppPaths.SessionJournalPath)) File.Delete(AppPaths.SessionJournalPath);
    }

    public async Task<SessionResult> StartAsync(IReadOnlyList<TweakDefinition> tweaks,
        CancellationToken cancellationToken = default)
    {
        await OperationGate.WaitAsync(cancellationToken);
        try
        {
            if (await ReadJournalAsync() is not null)
                return new(false, "Já existe uma sessão aberta ou pendente de restauração.", Array.Empty<ChangeEntry>());

            var leftovers = (await ChangeLedger.ReadAsync()).Any(entry => entry.NeedsRestore);
            if (leftovers)
                return new(false, "Existem ajustes temporários antigos não restaurados. Encerre/restaure antes de abrir outra sessão.",
                    Array.Empty<ChangeEntry>());

            var journal = new SessionJournal(Guid.NewGuid().ToString("N"), DateTimeOffset.Now,
                ActiveState, new List<Guid>());
            await WriteJournalAsync(journal);
            AppLog.Info($"Gaming session iniciada: {journal.SessionId}");

            var entries = new List<ChangeEntry>();
            foreach (var tweak in tweaks)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!_executors.TryGetValue(tweak.Kind, out var executor))
                {
                    AppLog.Warn($"Sem executor para {tweak.Kind}; tweak {tweak.Id} ignorado.");
                    continue;
                }

                try
                {
                    var entry = await executor.ApplyAsync(tweak, journal.SessionId, cancellationToken);
                    entries.Add(entry);
                    journal.EntryIds.Add(entry.Id);
                    await WriteJournalAsync(journal);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    // Um executor que lança (por exemplo, falha ao gravar backup) não pode
                    // abortar a sessão inteira e deixar os demais ajustes sem aplicar.
                    AppLog.Error($"Falha ao aplicar {tweak.Id}", ex);
                    var failed = new ChangeEntry
                    {
                        SessionId = journal.SessionId,
                        TweakId = tweak.Id,
                        Kind = tweak.Kind,
                        Action = tweak.Name,
                        Category = tweak.Category,
                        Scope = tweak.Scope,
                        Reversibility = tweak.Reversibility,
                        State = ChangeStatus.Failed,
                        Error = ex.Message
                    };
                    entries.Add(failed);
                    journal.EntryIds.Add(failed.Id);
                    await WriteJournalAsync(journal);
                }
            }

            // Uma única escrita do ledger para a sessão inteira. O journal (já gravado
            // item a item) preserva o contexto se o processo cair no meio do caminho.
            var ledgerFailed = false;
            try
            {
                await ChangeLedger.AddRangeAsync(entries);
            }
            catch (Exception ex)
            {
                ledgerFailed = true;
                AppLog.Error("Falha ao gravar as entradas da sessão no histórico", ex);
            }

            var failures = entries.Count(entry => entry.State == ChangeStatus.Failed);
            if (!entries.Any(entry => entry.NeedsRestore))
                await DeleteJournalAsync();
            var message = failures == 0 && !ledgerFailed
                ? $"Sessão iniciada. {entries.Count} ajuste(s) aplicado(s) e verificado(s)."
                : $"Sessão iniciada com {failures} falha(s) de {entries.Count} ajuste(s)." +
                  (ledgerFailed ? " As entradas não foram gravadas no histórico; use o modo resgate se precisar restaurar." : "");
            return new(failures == 0 && !ledgerFailed, message, entries);
        }
        finally
        {
            OperationGate.Release();
        }
    }

    public async Task<SessionResult> EndAsync(bool force = false, CancellationToken cancellationToken = default)
    {
        await OperationGate.WaitAsync(cancellationToken);
        try
        {
            var journal = await ReadJournalAsync();
            if (journal is not null)
                await WriteJournalAsync(journal with { State = EndingState });

            var pending = (await ChangeLedger.ReadAsync())
                .Where(entry => entry.NeedsRestore)
                .OrderByDescending(entry => entry.CreatedAt)
                .ToArray();

            var restoreService = new RestoreService(_executors);
            var results = new List<ChangeEntry>();
            foreach (var entry in pending)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var result = await restoreService.RestoreAsync(entry.Id, force, cancellationToken);
                if (result.Entry is not null) results.Add(result.Entry);
            }

            var remaining = results.Count(entry => entry.State is not ChangeStatus.Restored);
            if (journal is not null)
            {
                // Mantém o journal quando sobra pendência: o contexto da sessão ajuda no resgate.
                if (remaining == 0) await DeleteJournalAsync();
                else await WriteJournalAsync(journal with { State = EndingState });
            }
            AppLog.Info($"Gaming session encerrada. Entradas processadas: {results.Count}");
            return new(remaining == 0,
                remaining == 0
                    ? $"Sessão encerrada. {results.Count} ajuste(s) restaurado(s)."
                    : $"Sessão encerrada com {remaining} ajuste(s) pendente(s). Veja o histórico.",
                results);
        }
        finally
        {
            OperationGate.Release();
        }
    }
}
