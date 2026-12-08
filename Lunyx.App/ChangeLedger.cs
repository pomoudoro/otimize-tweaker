using System.IO;
using System.Text.Json;

namespace Lunyx.App;

public static class ChangeLedger
{
    private const int CurrentVersion = 2;
    private static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(15);

    private sealed record LedgerDocument(int Version, List<ChangeEntry> Entries);

    public static async Task<IReadOnlyList<ChangeEntry>> ReadAsync()
    {
        using var fileLock = await FileLock.AcquireAsync(LockTimeout);
        return (await ReadDocumentAsync()).Entries.OrderByDescending(x => x.CreatedAt).ToArray();
    }

    public static async Task<ChangeEntry?> FindAsync(Guid id)
    {
        using var fileLock = await FileLock.AcquireAsync(LockTimeout);
        return (await ReadDocumentAsync()).Entries.FirstOrDefault(x => x.Id == id);
    }

    public static async Task AddAsync(ChangeEntry entry)
    {
        using var fileLock = await FileLock.AcquireAsync(LockTimeout);
        var document = await ReadDocumentAsync();
        if (document.Entries.Any(x => x.Id == entry.Id)) return;
        document.Entries.Add(entry);
        await WriteDocumentAsync(document);
    }

    /// <summary>Grava vários itens com uma única escrita do ledger (evita reescrever o JSON por tweak).</summary>
    public static async Task AddRangeAsync(IReadOnlyList<ChangeEntry> entries)
    {
        if (entries.Count == 0) return;
        using var fileLock = await FileLock.AcquireAsync(LockTimeout);
        var document = await ReadDocumentAsync();
        var existing = document.Entries.Select(x => x.Id).ToHashSet();
        foreach (var entry in entries)
        {
            if (existing.Add(entry.Id)) document.Entries.Add(entry);
        }
        await WriteDocumentAsync(document);
    }

    public static async Task<ChangeEntry?> UpdateAsync(Guid id, Func<ChangeEntry, ChangeEntry> update)
    {
        using var fileLock = await FileLock.AcquireAsync(LockTimeout);
        var document = await ReadDocumentAsync();
        var index = document.Entries.FindIndex(x => x.Id == id);
        if (index < 0) return null;
        var updated = update(document.Entries[index]);
        document.Entries[index] = updated;
        await WriteDocumentAsync(document);
        return updated;
    }

    private static async Task<LedgerDocument> ReadDocumentAsync()
    {
        if (!File.Exists(AppPaths.LedgerPath)) return new LedgerDocument(CurrentVersion, new());

        try
        {
            var json = await File.ReadAllTextAsync(AppPaths.LedgerPath);
            if (string.IsNullOrWhiteSpace(json)) return new LedgerDocument(CurrentVersion, new());

            using var document = JsonDocument.Parse(json);
            List<ChangeEntry> entries;
            if (document.RootElement.ValueKind == JsonValueKind.Array)
            {
                // Formato antigo: array puro de entradas.
                entries = JsonSerializer.Deserialize<List<ChangeEntry>>(json, JsonFile.Options) ?? new();
            }
            else
            {
                entries = JsonSerializer.Deserialize<LedgerDocument>(json, JsonFile.Options)?.Entries ?? new();
            }

            return new LedgerDocument(CurrentVersion, entries.Select(Migrate).ToList());
        }
        catch (JsonException)
        {
            PreserveCorruptFile();
            return new LedgerDocument(CurrentVersion, new());
        }
    }

    private static ChangeEntry Migrate(ChangeEntry entry)
    {
        if (entry.State == ChangeStatus.Pending && !string.IsNullOrWhiteSpace(entry.Status))
            return entry with { State = ChangeStatus.Applied };
        return entry;
    }

    private static async Task WriteDocumentAsync(LedgerDocument document)
    {
        await JsonFile.WriteAtomicAsync(AppPaths.LedgerPath, document with { Version = CurrentVersion });
    }

    private static void PreserveCorruptFile()
    {
        if (!File.Exists(AppPaths.LedgerPath)) return;
        var copy = AppPaths.LedgerPath + ".corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
        File.Copy(AppPaths.LedgerPath, copy, false);
    }
}
