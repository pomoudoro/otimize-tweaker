namespace Lunyx.App;

public enum HistoryFilter
{
    All,
    Temporary,
    Permanent,
    Restorable,
    Conflicts,
    Restored
}

public static class HistoryFilterService
{
    public static IReadOnlyList<ChangeEntry> Apply(IReadOnlyList<ChangeEntry> entries, HistoryFilter filter) =>
        filter switch
        {
            HistoryFilter.Temporary => entries.Where(entry => entry.Scope == ChangeScope.TemporarySession).ToArray(),
            HistoryFilter.Permanent => entries.Where(entry => entry.Scope == ChangeScope.Permanent).ToArray(),
            HistoryFilter.Restorable => entries.Where(entry => entry.CanRestore).ToArray(),
            HistoryFilter.Conflicts => entries.Where(entry => entry.State == ChangeStatus.Conflict).ToArray(),
            HistoryFilter.Restored => entries.Where(entry => entry.State == ChangeStatus.Restored).ToArray(),
            _ => entries
        };

    public static string Label(HistoryFilter filter) => filter switch
    {
        HistoryFilter.Temporary => "Temporárias",
        HistoryFilter.Permanent => "Permanentes",
        HistoryFilter.Restorable => "Restauráveis",
        HistoryFilter.Conflicts => "Conflitos",
        HistoryFilter.Restored => "Restauradas",
        _ => "Todos"
    };
}
