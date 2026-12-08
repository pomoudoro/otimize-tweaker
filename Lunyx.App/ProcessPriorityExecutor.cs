using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Lunyx.App;

public sealed class ProcessPriorityExecutor : IChangeExecutor
{
    private const int ProcessIoPriority = 33;
    private const int IoPriorityHigh = 3;

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(IntPtr handle, int infoClass,
        out int value, int length, out int returnLength);

    [DllImport("ntdll.dll")]
    private static extern int NtSetInformationProcess(IntPtr handle, int infoClass,
        ref int value, int length);

    public ChangeKind Kind => ChangeKind.ProcessPriority;

    public Task<TweakPreview> PreviewAsync(TweakDefinition tweak, CancellationToken cancellationToken = default)
    {
        var payload = (ProcessPriorityTweakPayload)tweak.Payload;
        var state = TryRead(payload.ProcessId);
        return Task.FromResult(new TweakPreview(tweak.Id, tweak.Name,
            $"Processo {payload.ProcessName} ({payload.ProcessId})",
            state?.Canonical ?? "processo não encontrado",
            $"priority=High;io={IoPriorityHigh}"));
    }

    public async Task<ChangeEntry> ApplyAsync(TweakDefinition tweak, string sessionId,
        CancellationToken cancellationToken = default)
    {
        var payload = (ProcessPriorityTweakPayload)tweak.Payload;
        var original = TryRead(payload.ProcessId);
        if (original is null || !NameMatches(original.ProcessName, payload.ProcessName))
        {
            return new ChangeEntry
            {
                SessionId = sessionId,
                TweakId = tweak.Id,
                Kind = Kind,
                Action = tweak.Name,
                Category = tweak.Category,
                Scope = tweak.Scope,
                Reversibility = tweak.Reversibility,
                Target = $"Processo {payload.ProcessName} ({payload.ProcessId})",
                ValueName = "priority",
                AppliedState = $"priority=High;io={IoPriorityHigh}",
                Details = tweak.Description,
                State = ChangeStatus.Failed,
                Error = $"Processo {payload.ProcessName} ({payload.ProcessId}) não encontrado."
            };
        }

        var entryId = Guid.NewGuid();
        var backup = await BackupService.CreateProcessBackupAsync(entryId, original);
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
            Target = $"Processo {payload.ProcessName} ({payload.ProcessId})",
            ValueName = "priority",
            OriginalState = original.Canonical,
            AppliedState = $"priority=High;io={IoPriorityHigh}",
            BackupPath = backup,
            Details = tweak.Description
        };

        try
        {
            using var process = Process.GetProcessById(payload.ProcessId);
            if (!NameMatches(process.ProcessName, payload.ProcessName))
                throw new InvalidOperationException("O PID foi reutilizado por outro processo.");

            process.PriorityClass = ProcessPriorityClass.High;

            var ioNote = "";
            try { SetIoPriority(process, IoPriorityHigh); }
            catch (Exception ex) { ioNote = " Prioridade de I/O não aplicada: " + ex.Message; }

            var current = TryRead(payload.ProcessId)
                ?? throw new InvalidOperationException("Processo encerrou durante o ajuste.");
            var verified = string.Equals(current.Priority, "High", StringComparison.OrdinalIgnoreCase);

            return entry with
            {
                AppliedState = current.Canonical,
                Details = tweak.Description + ioNote,
                State = verified ? ChangeStatus.Verified : ChangeStatus.Failed,
                Error = verified ? "" : "Prioridade de CPU não confere: " + current.Canonical
            };
        }
        catch (Exception ex)
        {
            AppLog.Error($"Falha ao ajustar prioridade do processo {payload.ProcessId}", ex);
            return entry with { State = ChangeStatus.Failed, Error = ex.Message };
        }
    }

    public async Task<string> ReadCurrentStateAsync(ChangeEntry entry, CancellationToken cancellationToken = default)
    {
        var state = await ReadBackupAsync(entry);
        var current = TryRead(state.ProcessId);
        // Processo encerrado ou PID reutilizado: não há prioridade a restaurar.
        return current is not null && NameMatches(current.ProcessName, state.ProcessName)
            ? current.Canonical
            : entry.OriginalState;
    }

    public Task VerifyBackupAsync(ChangeEntry entry, CancellationToken cancellationToken = default) =>
        BackupService.VerifyAsync(entry.BackupPath);

    public async Task RestoreFromBackupAsync(ChangeEntry entry, CancellationToken cancellationToken = default)
    {
        var state = await ReadBackupAsync(entry);
        using var process = TryGetProcess(state.ProcessId, state.ProcessName);
        if (process is null) return;

        process.PriorityClass = Enum.TryParse<ProcessPriorityClass>(state.Priority, out var priority)
            ? priority
            : ProcessPriorityClass.Normal;
        try { SetIoPriority(process, state.IoPriority < 0 ? 2 : state.IoPriority); }
        catch (Exception ex) { AppLog.Warn("Não foi possível restaurar a prioridade de I/O: " + ex.Message); }
    }

    private static async Task<ProcessPriorityState> ReadBackupAsync(ChangeEntry entry)
    {
        await BackupService.VerifyAsync(entry.BackupPath);
        return await JsonFile.ReadAsync<ProcessPriorityState>(
                   System.IO.Path.Combine(entry.BackupPath, "process.json"))
               ?? throw new InvalidOperationException("Backup de processo inválido.");
    }

    private static Process? TryGetProcess(int id, string expectedName)
    {
        try
        {
            var process = Process.GetProcessById(id);
            if (NameMatches(process.ProcessName, expectedName)) return process;
            process.Dispose();
            return null;
        }
        catch { return null; }
    }

    private static bool NameMatches(string actual, string expected) =>
        string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase);

    private static ProcessPriorityState? TryRead(int id)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            var priority = process.PriorityClass.ToString();
            var status = NtQueryInformationProcess(process.Handle, ProcessIoPriority,
                out var io, sizeof(int), out _);
            return new ProcessPriorityState(id, process.ProcessName, priority, status == 0 ? io : -1);
        }
        catch
        {
            return null;
        }
    }

    private static void SetIoPriority(Process process, int ioPriority)
    {
        var value = ioPriority;
        var status = NtSetInformationProcess(process.Handle, ProcessIoPriority, ref value, sizeof(int));
        if (status != 0)
            throw new InvalidOperationException($"NtSetInformationProcess falhou: 0x{status:X8}");
    }
}
