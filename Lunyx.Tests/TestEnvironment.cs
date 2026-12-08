using System.IO;
using Lunyx.App;
using Microsoft.Win32;

namespace Lunyx.Tests;

/// <summary>Isola ledger, backups e logs em uma pasta temporária por teste.</summary>
public sealed class IsolatedDataRoot : IDisposable
{
    private readonly string? _previous;

    public IsolatedDataRoot()
    {
        Root = Path.Combine(Path.GetTempPath(), "lunyx-tests-" + Guid.NewGuid().ToString("N"));
        _previous = Environment.GetEnvironmentVariable("LUNYX_DATA_ROOT");
        Environment.SetEnvironmentVariable("LUNYX_DATA_ROOT", Root);
        AppPaths.EnsureDirectories();
    }

    public string Root { get; }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("LUNYX_DATA_ROOT", _previous);
        try
        {
            if (Directory.Exists(Root)) Directory.Delete(Root, true);
        }
        catch
        {
            // Limpeza best effort: não falha o teste.
        }
    }
}

/// <summary>Chave HKCU descartável para não tocar em configurações reais.</summary>
public sealed class SandboxKey : IDisposable
{
    public SandboxKey()
    {
        Path = @"Software\Lunyx\Sandbox\" + Guid.NewGuid().ToString("N");
    }

    public string Path { get; }

    public void Dispose()
    {
        try { Registry.CurrentUser.DeleteSubKeyTree(Path, throwOnMissingSubKey: false); }
        catch { }
    }
}

public sealed class FakeExecutor : IChangeExecutor
{
    private readonly Dictionary<Guid, string> _backupByEntry = new();

    public ChangeKind Kind => ChangeKind.Informational;
    public string Current { get; set; } = "original";
    public bool FailRestore { get; set; }
    public bool FailApply { get; set; }

    public Task<TweakPreview> PreviewAsync(TweakDefinition tweak, CancellationToken cancellationToken = default) =>
        Task.FromResult(new TweakPreview(tweak.Id, tweak.Name, "fake://" + tweak.Id, Current, Current + "+applied"));

    public Task<ChangeEntry> ApplyAsync(TweakDefinition tweak, string sessionId,
        CancellationToken cancellationToken = default)
    {
        if (FailApply)
            return Task.FromResult(new ChangeEntry
            {
                SessionId = sessionId,
                TweakId = tweak.Id,
                Kind = Kind,
                Action = tweak.Name,
                Category = tweak.Category,
                Scope = tweak.Scope,
                Reversibility = tweak.Reversibility,
                Target = "fake://" + tweak.Id,
                State = ChangeStatus.Failed,
                Error = "falha simulada"
            });

        var id = Guid.NewGuid();
        var directory = Path.Combine(AppPaths.BackupRoot, id.ToString("N"));
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "fake.txt"), Current);
        _backupByEntry[id] = Current;

        var entry = new ChangeEntry
        {
            Id = id,
            SessionId = sessionId,
            TweakId = tweak.Id,
            Kind = Kind,
            Action = tweak.Name,
            Category = tweak.Category,
            Scope = tweak.Scope,
            Reversibility = tweak.Reversibility,
            Target = "fake://" + tweak.Id,
            OriginalState = Current,
            AppliedState = Current + "+applied",
            BackupPath = directory,
            State = ChangeStatus.Verified,
            Details = tweak.Description
        };
        Current = AppliedStateFor(entry);
        return Task.FromResult(entry);
    }

    public Task<string> ReadCurrentStateAsync(ChangeEntry entry, CancellationToken cancellationToken = default) =>
        Task.FromResult(Current);

    public Task VerifyBackupAsync(ChangeEntry entry, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    public Task RestoreFromBackupAsync(ChangeEntry entry, CancellationToken cancellationToken = default)
    {
        if (FailRestore) throw new InvalidOperationException("restore simulado falhou");
        Current = entry.OriginalState;
        return Task.CompletedTask;
    }

    private static string AppliedStateFor(ChangeEntry entry) => entry.OriginalState + "+applied";
}
