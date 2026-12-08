using System.IO;
using Lunyx.App;
using Microsoft.Win32;

namespace Lunyx.Tests;

public class BackupRestoreTests
{
    private static TweakDefinition RegistryTweak(string keyPath, string valueName,
        RegistryValueKind kind, object data) =>
        new("test." + valueName, "Teste " + valueName, "Teste", "descrição de teste",
            ChangeKind.RegistryValue, ChangeScope.TemporarySession, ChangeReversibility.Reversible,
            new RegistryTweakPayload("HKCU", keyPath, valueName, kind, data));

    private static object? ReadValue(string keyPath, string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(keyPath);
        return key?.GetValue(name);
    }

    [Fact]
    public async Task Apply_then_restore_returns_original_value()
    {
        using var data = new IsolatedDataRoot();
        using var sandbox = new SandboxKey();
        using (var key = Registry.CurrentUser.CreateSubKey(sandbox.Path))
            key.SetValue("cor", "azul", RegistryValueKind.String);

        var executor = new RegistryValueExecutor();
        var entry = await executor.ApplyAsync(
            RegistryTweak(sandbox.Path, "cor", RegistryValueKind.String, "verde"), "sessao-teste");
        await ChangeLedger.AddAsync(entry);

        Assert.Equal(ChangeStatus.Verified, entry.State);
        Assert.Equal("verde", ReadValue(sandbox.Path, "cor"));
        Assert.True(Directory.Exists(entry.BackupPath));

        var result = await new RestoreService().RestoreAsync(entry.Id);

        Assert.True(result.Success);
        Assert.Equal("azul", ReadValue(sandbox.Path, "cor"));
        Assert.Equal(ChangeStatus.Restored, (await ChangeLedger.FindAsync(entry.Id))!.State);
    }

    [Fact]
    public async Task Restore_removes_value_that_did_not_exist_before()
    {
        using var data = new IsolatedDataRoot();
        using var sandbox = new SandboxKey();

        var entry = await new RegistryValueExecutor().ApplyAsync(
            RegistryTweak(sandbox.Path, "novo", RegistryValueKind.DWord, 7), "sessao-teste");
        await ChangeLedger.AddAsync(entry);

        Assert.Equal(7, ReadValue(sandbox.Path, "novo"));

        var result = await new RestoreService().RestoreAsync(entry.Id);

        Assert.True(result.Success);
        Assert.Null(ReadValue(sandbox.Path, "novo"));
    }

    [Fact]
    public async Task External_change_is_reported_as_conflict_and_not_overwritten()
    {
        using var data = new IsolatedDataRoot();
        using var sandbox = new SandboxKey();
        using (var key = Registry.CurrentUser.CreateSubKey(sandbox.Path))
            key.SetValue("cor", "azul", RegistryValueKind.String);

        var entry = await new RegistryValueExecutor().ApplyAsync(
            RegistryTweak(sandbox.Path, "cor", RegistryValueKind.String, "verde"), "sessao-teste");
        await ChangeLedger.AddAsync(entry);

        using (var key = Registry.CurrentUser.OpenSubKey(sandbox.Path, writable: true))
            key!.SetValue("cor", "rosa", RegistryValueKind.String);

        var result = await new RestoreService().RestoreAsync(entry.Id);

        Assert.False(result.Success);
        Assert.True(result.Conflict);
        Assert.Equal("rosa", ReadValue(sandbox.Path, "cor"));
        Assert.Equal(ChangeStatus.Conflict, (await ChangeLedger.FindAsync(entry.Id))!.State);
    }

    [Fact]
    public async Task Missing_backup_fails_without_touching_the_system()
    {
        using var data = new IsolatedDataRoot();
        using var sandbox = new SandboxKey();
        using (var key = Registry.CurrentUser.CreateSubKey(sandbox.Path))
            key.SetValue("cor", "azul", RegistryValueKind.String);

        var entry = new ChangeEntry
        {
            Kind = ChangeKind.RegistryValue,
            Action = "Teste",
            Scope = ChangeScope.TemporarySession,
            Reversibility = ChangeReversibility.Reversible,
            Target = $"HKCU\\{sandbox.Path}",
            ValueName = "cor",
            State = ChangeStatus.Verified,
            BackupPath = Path.Combine(data.Root, "backup-inexistente")
        };
        await ChangeLedger.AddAsync(entry);

        var result = await new RestoreService().RestoreAsync(entry.Id);

        Assert.False(result.Success);
        Assert.Equal("azul", ReadValue(sandbox.Path, "cor"));
        Assert.Equal(ChangeStatus.RestoreFailed, (await ChangeLedger.FindAsync(entry.Id))!.State);
    }

    [Fact]
    public async Task Tampered_backup_is_refused()
    {
        using var data = new IsolatedDataRoot();
        using var sandbox = new SandboxKey();

        var entry = await new RegistryValueExecutor().ApplyAsync(
            RegistryTweak(sandbox.Path, "x", RegistryValueKind.String, "aplicado"), "sessao-teste");
        await ChangeLedger.AddAsync(entry);
        await File.WriteAllTextAsync(Path.Combine(entry.BackupPath, "registry.json"), "{}");

        var result = await new RestoreService().RestoreAsync(entry.Id);

        Assert.False(result.Success);
        Assert.Equal("aplicado", ReadValue(sandbox.Path, "x"));
        Assert.Equal(ChangeStatus.RestoreFailed, (await ChangeLedger.FindAsync(entry.Id))!.State);
    }

    [Fact]
    public async Task Irreversible_entry_is_refused()
    {
        using var data = new IsolatedDataRoot();
        var entry = new ChangeEntry
        {
            Action = "Limpeza",
            Scope = ChangeScope.Permanent,
            Reversibility = ChangeReversibility.Irreversible,
            State = ChangeStatus.Applied
        };
        await ChangeLedger.AddAsync(entry);

        var result = await new RestoreService().RestoreAsync(entry.Id);

        Assert.False(result.Success);
        Assert.Equal(ChangeStatus.Applied, (await ChangeLedger.FindAsync(entry.Id))!.State);
    }

    [Fact]
    public async Task Second_restore_is_a_no_op()
    {
        using var data = new IsolatedDataRoot();
        using var sandbox = new SandboxKey();
        var entry = await new RegistryValueExecutor().ApplyAsync(
            RegistryTweak(sandbox.Path, "y", RegistryValueKind.String, "depois"), "sessao-teste");
        await ChangeLedger.AddAsync(entry);

        var first = await new RestoreService().RestoreAsync(entry.Id);
        var second = await new RestoreService().RestoreAsync(entry.Id);

        Assert.True(first.Success);
        Assert.True(second.Success);
        Assert.Equal(ChangeStatus.Restored, (await ChangeLedger.FindAsync(entry.Id))!.State);
    }
}
