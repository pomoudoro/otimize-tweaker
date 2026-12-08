using Microsoft.Win32;

namespace Lunyx.App;

public sealed class RegistryValueExecutor : IChangeExecutor
{
    public ChangeKind Kind => ChangeKind.RegistryValue;

    public Task<TweakPreview> PreviewAsync(TweakDefinition tweak, CancellationToken cancellationToken = default)
    {
        var payload = (RegistryTweakPayload)tweak.Payload;
        var current = RegistryValueSnapshot.Capture(payload.Hive, payload.KeyPath, payload.ValueName);
        if (payload.Remove)
            return Task.FromResult(new TweakPreview(tweak.Id, tweak.Name,
                $"{payload.Hive}\\{payload.KeyPath}", current.Friendly, "(removido)"));
        var desired = RegistryValueSnapshot.Describe(payload.Hive, payload.KeyPath, payload.ValueName,
            payload.Kind, payload.Data);
        return Task.FromResult(new TweakPreview(tweak.Id, tweak.Name,
            $"{payload.Hive}\\{payload.KeyPath}", current.Friendly, desired.Friendly));
    }

    public async Task<ChangeEntry> ApplyAsync(TweakDefinition tweak, string sessionId,
        CancellationToken cancellationToken = default)
    {
        if (tweak.Payload is not RegistryTweakPayload payload)
            throw new ArgumentException("Payload inválido para tweak de registro.", nameof(tweak));

        var entryId = Guid.NewGuid();
        var target = $"{payload.Hive}\\{payload.KeyPath}";
        var original = RegistryValueSnapshot.Capture(payload.Hive, payload.KeyPath, payload.ValueName);
        var backupPath = await BackupService.CreateRegistryBackupAsync(entryId, original);
        var desired = payload.Remove
            ? new RegistryValueSnapshot(payload.Hive, payload.KeyPath, payload.ValueName, true, false, "", "")
            : RegistryValueSnapshot.Describe(payload.Hive, payload.KeyPath, payload.ValueName,
                payload.Kind, payload.Data);

        var entry = new ChangeEntry
        {
            Id = entryId,
            SessionId = sessionId,
            TweakId = tweak.Id,
            Kind = Kind,
            Action = tweak.Name,
            Category = tweak.Category,
            Scope = tweak.Scope,
            Reversibility = tweak.Reversibility,
            Target = target,
            ValueName = payload.ValueName,
            OriginalState = original.Canonical,
            AppliedState = desired.Canonical,
            BackupPath = backupPath,
            Details = tweak.Description
        };

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            desired.Apply();
            var current = RegistryValueSnapshot.Capture(payload.Hive, payload.KeyPath, payload.ValueName);
            var verified = current.Canonical == desired.Canonical;
            return entry with
            {
                State = verified ? ChangeStatus.Verified : ChangeStatus.Failed,
                Error = verified ? "" : $"Leitura após aplicar não confere. Atual: {current.Canonical}"
            };
        }
        catch (Exception ex)
        {
            AppLog.Error($"Falha ao aplicar tweak de registro {tweak.Id}", ex);
            return entry with { State = ChangeStatus.Failed, Error = ex.Message };
        }
    }

    public Task<string> ReadCurrentStateAsync(ChangeEntry entry, CancellationToken cancellationToken = default)
    {
        var (hive, keyPath) = SplitTarget(entry.Target);
        return Task.FromResult(
            RegistryValueSnapshot.Capture(hive, keyPath, entry.ValueName).Canonical);
    }

    public async Task RestoreFromBackupAsync(ChangeEntry entry, CancellationToken cancellationToken = default)
    {
        await VerifyBackupAsync(entry, cancellationToken);
        var snapshot = await JsonFile.ReadAsync<RegistryValueSnapshot>(
            System.IO.Path.Combine(entry.BackupPath, "registry.json"))
            ?? throw new InvalidOperationException("Backup de registro inválido.");
        cancellationToken.ThrowIfCancellationRequested();
        snapshot.Apply();
    }

    public Task VerifyBackupAsync(ChangeEntry entry, CancellationToken cancellationToken = default) =>
        BackupService.VerifyAsync(entry.BackupPath);

    private static (string Hive, string KeyPath) SplitTarget(string target)
    {
        var index = target.IndexOf('\\');
        if (index <= 0) throw new ArgumentException($"Alvo de registro inválido: {target}");
        return (target[..index], target[(index + 1)..]);
    }
}
