using System.IO;
using System.Runtime.InteropServices;

namespace Lunyx.App;

public sealed class TimerResolutionExecutor : IChangeExecutor
{
    public ChangeKind Kind => ChangeKind.TimerResolution;

    [DllImport("ntdll.dll")]
    private static extern int NtQueryTimerResolution(out uint minimum, out uint maximum, out uint current);

    [DllImport("ntdll.dll")]
    private static extern int NtSetTimerResolution(uint desired,
        [MarshalAs(UnmanagedType.U1)] bool set, out uint actual);

    public Task<TweakPreview> PreviewAsync(TweakDefinition tweak, CancellationToken cancellationToken = default)
    {
        var payload = (TimerResolutionTweakPayload)tweak.Payload;
        var (_, _, current) = Query();
        return Task.FromResult(new TweakPreview(tweak.Id, tweak.Name, "Resolução do timer",
            $"{current / 10000d:F2} ms", $"{payload.Desired100Ns / 10000d:F2} ms"));
    }

    public async Task<ChangeEntry> ApplyAsync(TweakDefinition tweak, string sessionId,
        CancellationToken cancellationToken = default)
    {
        var payload = (TimerResolutionTweakPayload)tweak.Payload;
        var entryId = Guid.NewGuid();
        var (minimum, maximum, current) = Query();

        // O backup precisa existir antes da alteração. Se ele falhar, nada foi aplicado.
        var state = new TimerResolutionState(minimum, maximum, current, payload.Desired100Ns, current);
        var backup = await BackupService.CreateTimerBackupAsync(entryId, state);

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
            Target = "Resolução do timer do sistema",
            ValueName = "current",
            OriginalState = Canonical(current),
            AppliedState = Canonical(payload.Desired100Ns),
            BackupPath = backup,
            Details = tweak.Description
        };

        var status = NtSetTimerResolution(payload.Desired100Ns, true, out _);
        if (status != 0)
            return entry with { State = ChangeStatus.Failed, Error = $"NtSetTimerResolution falhou: 0x{status:X8}" };

        var (_, _, after) = Query();
        var verified = after <= payload.Desired100Ns;
        return entry with
        {
            State = verified ? ChangeStatus.Verified : ChangeStatus.Failed,
            AppliedState = Canonical(after),
            Error = verified ? "" : $"Resolução efetiva após aplicar: {after} (pedido {payload.Desired100Ns})"
        };
    }

    public Task<string> ReadCurrentStateAsync(ChangeEntry entry, CancellationToken cancellationToken = default)
    {
        var (_, _, current) = Query();
        return Task.FromResult(Canonical(current));
    }

    public Task VerifyBackupAsync(ChangeEntry entry, CancellationToken cancellationToken = default) =>
        BackupService.VerifyAsync(entry.BackupPath);

    public async Task RestoreFromBackupAsync(ChangeEntry entry, CancellationToken cancellationToken = default)
    {
        await VerifyBackupAsync(entry, cancellationToken);
        var state = await JsonFile.ReadAsync<TimerResolutionState>(Path.Combine(entry.BackupPath, "timer.json"))
            ?? throw new InvalidOperationException("Backup de timer inválido.");

        // Libera a requisição feita pelo Lunyx. O valor efetivo é global: se outro
        // processo também pediu timer fino, ele continua fino — isso não é falha nossa.
        var status = NtSetTimerResolution(state.Requested, false, out _);
        if (status != 0)
            throw new InvalidOperationException($"NtSetTimerResolution falhou ao liberar: 0x{status:X8}");
    }

    public static string Canonical(uint effective100Ns) => $"effective={effective100Ns}";

    private static (uint Minimum, uint Maximum, uint Current) Query()
    {
        var status = NtQueryTimerResolution(out var minimum, out var maximum, out var current);
        if (status != 0)
            throw new InvalidOperationException($"NtQueryTimerResolution falhou: 0x{status:X8}");
        return (minimum, maximum, current);
    }
}
