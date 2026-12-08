using System.IO;
using Lunyx.App;

namespace Lunyx.Tests;

public class LedgerTests
{
    [Fact]
    public async Task Add_read_and_update_roundtrip()
    {
        using var data = new IsolatedDataRoot();
        var entry = new ChangeEntry
        {
            Action = "Teste",
            Category = "Teste",
            Scope = ChangeScope.TemporarySession,
            Reversibility = ChangeReversibility.Reversible,
            State = ChangeStatus.Verified
        };

        await ChangeLedger.AddAsync(entry);
        var read = await ChangeLedger.ReadAsync();
        Assert.Single(read);
        Assert.Equal(entry.Id, read[0].Id);

        var updated = await ChangeLedger.UpdateAsync(entry.Id, e => e with { State = ChangeStatus.Restored });
        Assert.NotNull(updated);
        Assert.Equal(ChangeStatus.Restored, updated!.State);

        var reread = await ChangeLedger.FindAsync(entry.Id);
        Assert.Equal(ChangeStatus.Restored, reread!.State);
    }

    [Fact]
    public async Task Legacy_array_format_is_migrated()
    {
        using var data = new IsolatedDataRoot();
        var id = Guid.NewGuid();
        var legacy = """
        [
          {
            "Id": "%ID%",
            "CreatedAt": "2026-01-02T03:04:05+00:00",
            "Action": "Limpeza de arquivos temporários",
            "Category": "Armazenamento",
            "Scope": 0,
            "Reversibility": 1,
            "OriginalState": "antes",
            "AppliedState": "depois",
            "BackupPath": "",
            "Status": "Concluída",
            "Details": "legado"
          }
        ]
        """.Replace("%ID%", id.ToString());

        Directory.CreateDirectory(AppPaths.DataDirectory);
        await File.WriteAllTextAsync(AppPaths.LedgerPath, legacy);

        var entries = await ChangeLedger.ReadAsync();
        Assert.Single(entries);
        Assert.Equal(ChangeStatus.Applied, entries[0].State);
        Assert.Equal("Concluída", entries[0].Status);
        Assert.False(entries[0].CanRestore);
    }

    [Fact]
    public async Task Corrupt_ledger_is_preserved_and_read_returns_empty()
    {
        using var data = new IsolatedDataRoot();
        Directory.CreateDirectory(AppPaths.DataDirectory);
        await File.WriteAllTextAsync(AppPaths.LedgerPath, "{ isso não é json");

        var entries = await ChangeLedger.ReadAsync();

        Assert.Empty(entries);
        Assert.Single(Directory.GetFiles(AppPaths.DataDirectory, "change-ledger.json.corrupt-*"));
    }

    [Fact]
    public async Task Update_of_unknown_id_returns_null()
    {
        using var data = new IsolatedDataRoot();
        var result = await ChangeLedger.UpdateAsync(Guid.NewGuid(), e => e);
        Assert.Null(result);
    }
}
