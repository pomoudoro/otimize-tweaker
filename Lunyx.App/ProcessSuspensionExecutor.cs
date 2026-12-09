using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace Lunyx.App;

/// <summary>
/// Suspende processos de segundo plano durante a sessão e os retoma no encerramento.
/// O backup guarda PID, nome e horário de início; se o PID for reutilizado, nada é tocado.
/// </summary>
public sealed class ProcessSuspensionExecutor : IChangeExecutor
{
    [DllImport("ntdll.dll")]
    private static extern int NtSuspendProcess(IntPtr processHandle);

    [DllImport("ntdll.dll")]
    private static extern int NtResumeProcess(IntPtr processHandle);

    public ChangeKind Kind => ChangeKind.ProcessSuspension;

    public Task<TweakPreview> PreviewAsync(TweakDefinition tweak, CancellationToken cancellationToken = default)
    {
        var payload = (SuspendProcessTweakPayload)tweak.Payload;
        using var process = TryGetProcess(payload);
        var current = process is null ? "processo não encontrado"
            : TryIsSuspended(process) == true ? "já está suspenso"
            : "em execução";
        return Task.FromResult(new TweakPreview(tweak.Id, tweak.Name,
            $"Processo {payload.ProcessName} ({payload.ProcessId})",
            current, "suspenso durante a sessão"));
    }

    public async Task<ChangeEntry> ApplyAsync(TweakDefinition tweak, string sessionId,
        CancellationToken cancellationToken = default)
    {
        var payload = (SuspendProcessTweakPayload)tweak.Payload;
        using var process = TryGetProcess(payload);
        if (process is null)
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
                ValueName = "suspension",
                Details = tweak.Description,
                State = ChangeStatus.Failed,
                Error = $"Processo {payload.ProcessName} ({payload.ProcessId}) não encontrado ou PID reutilizado."
            };
        }

        if (TryIsSuspended(process) == true)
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
                ValueName = "suspension",
                OriginalState = "suspenso",
                AppliedState = "suspenso",
                Details = tweak.Description,
                State = ChangeStatus.Failed,
                Error = "O processo já estava suspenso antes da sessão; nada foi alterado."
            };
        }

        var entryId = Guid.NewGuid();
        var backup = await BackupService.CreateSuspensionBackupAsync(entryId,
            new SuspendedProcessState(payload.ProcessId, payload.ProcessName, payload.StartTimeUtcTicks));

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
            ValueName = "suspension",
            OriginalState = "em execução",
            AppliedState = "suspenso",
            BackupPath = backup,
            Details = tweak.Description
        };

        try
        {
            var status = NtSuspendProcess(process.Handle);
            if (status != 0)
                throw new InvalidOperationException($"NtSuspendProcess falhou: 0x{status:X8}");

            // Os threads refletem o estado alguns milissegundos depois da chamada.
            await Task.Delay(80, cancellationToken);
            var verified = TryIsSuspended(process);
            return entry with
            {
                State = verified == true ? ChangeStatus.Verified : ChangeStatus.Applied,
                Error = verified == true ? "" : "Suspensão enviada, mas o estado dos threads não confirmou."
            };
        }
        catch (Exception ex)
        {
            AppLog.Error($"Falha ao suspender o processo {payload.ProcessId}", ex);
            return entry with { State = ChangeStatus.Failed, Error = ex.Message };
        }
    }

    public async Task<string> ReadCurrentStateAsync(ChangeEntry entry, CancellationToken cancellationToken = default)
    {
        var state = await ReadBackupAsync(entry);
        using var process = TryGetProcess(state);
        if (process is null) return "em execução";
        // Se os threads não puderem ser lidos, assume suspenso para a restauração agir.
        return TryIsSuspended(process) == false ? "em execução" : "suspenso";
    }

    public Task VerifyBackupAsync(ChangeEntry entry, CancellationToken cancellationToken = default) =>
        BackupService.VerifyAsync(entry.BackupPath);

    public async Task RestoreFromBackupAsync(ChangeEntry entry, CancellationToken cancellationToken = default)
    {
        var state = await ReadBackupAsync(entry);
        using var process = TryGetProcess(state);
        if (process is null) return;

        // NtResumeProcess é seguro para a suspensão que este backup criou. Se os threads
        // não puderem ser lidos, ainda assim tenta retomar em vez de deixar o app congelado.
        if (TryIsSuspended(process) == false) return;

        var status = NtResumeProcess(process.Handle);
        if (status != 0)
            throw new InvalidOperationException($"NtResumeProcess falhou: 0x{status:X8}");

        // Dá tempo de o estado dos threads voltar antes da verificação do RestoreService.
        await Task.Delay(80, cancellationToken);
    }

    private static async Task<SuspendedProcessState> ReadBackupAsync(ChangeEntry entry)
    {
        await BackupService.VerifyAsync(entry.BackupPath);
        return await JsonFile.ReadAsync<SuspendedProcessState>(
                   Path.Combine(entry.BackupPath, "suspended-process.json"))
               ?? throw new InvalidOperationException("Backup de suspensão inválido.");
    }

    private static Process? TryGetProcess(SuspendProcessTweakPayload payload) =>
        TryGetProcess(new SuspendedProcessState(payload.ProcessId, payload.ProcessName, payload.StartTimeUtcTicks));

    private static Process? TryGetProcess(SuspendedProcessState state)
    {
        try
        {
            var process = Process.GetProcessById(state.ProcessId);
            if (!string.Equals(process.ProcessName, state.ProcessName, StringComparison.OrdinalIgnoreCase))
            {
                process.Dispose();
                return null;
            }

            if (state.StartTimeUtcTicks > 0)
            {
                try
                {
                    if (process.StartTime.ToUniversalTime().Ticks != state.StartTimeUtcTicks)
                    {
                        process.Dispose();
                        return null;
                    }
                }
                catch
                {
                    // Sem acesso ao horário de início: nome + PID ainda são a melhor checagem.
                }
            }
            return process;
        }
        catch { return null; }
    }

    private static bool? TryIsSuspended(Process process)
    {
        try
        {
            foreach (ProcessThread thread in process.Threads)
            {
                if (thread.ThreadState == System.Diagnostics.ThreadState.Wait &&
                    thread.WaitReason == ThreadWaitReason.Suspended)
                    return true;
            }
            return false;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Não foi possível ler os threads do processo {process.Id}: {ex.Message}");
            return null;
        }
    }
}
