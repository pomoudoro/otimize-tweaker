namespace Lunyx.App;

public sealed record RecoveryState(
    bool HasPending,
    int EntryCount,
    SessionJournal? Journal,
    IReadOnlyList<ChangeEntry> Entries)
{
    public string Summary => HasPending
        ? $"{EntryCount} ajuste(s) temporário(s) pendente(s) de restauração" +
          (Journal is null ? "." : $" (sessão de {Journal.StartedAt.LocalDateTime:dd/MM/yyyy HH:mm}).")
        : "Nenhum ajuste temporário pendente.";
}

public static class RecoveryService
{
    public static async Task<RecoveryState> InspectAsync()
    {
        var journal = await GamingSessionService.ReadJournalAsync();
        var entries = (await ChangeLedger.ReadAsync())
            .Where(entry => entry.NeedsRestore)
            .OrderByDescending(entry => entry.CreatedAt)
            .ToArray();
        return new RecoveryState(entries.Length > 0 || journal is not null, entries.Length, journal, entries);
    }
}
