using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace Lunyx.App;

public enum ChangeScope { Permanent, TemporarySession }
public enum ChangeReversibility { Reversible, Irreversible, NotApplicable }
public enum ChangeKind { Informational, RegistryValue, PowerPlan, ServiceStartup, ScheduledTask, FileDeletion, TimerResolution, ProcessPriority, ProcessSuspension }

public enum ChangeStatus
{
    Pending,
    Applied,
    Verified,
    Failed,
    Restored,
    RestoreFailed,
    Conflict
}

public sealed record ChangeEntry
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.Now;
    public string SessionId { get; init; } = "";
    public string TweakId { get; init; } = "";
    public ChangeKind Kind { get; init; } = ChangeKind.Informational;
    public string Action { get; init; } = "";
    public string Category { get; init; } = "";
    public ChangeScope Scope { get; init; }
    public ChangeReversibility Reversibility { get; init; }
    public string Target { get; init; } = "";
    public string ValueName { get; init; } = "";
    public string OriginalState { get; init; } = "";
    public string AppliedState { get; init; } = "";
    public string BackupPath { get; init; } = "";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string Status { get; init; } = ""; // campo legado, mantido para migrar históricos antigos
    public ChangeStatus State { get; init; } = ChangeStatus.Pending;
    public string Details { get; init; } = "";
    public string Error { get; init; } = "";
    public DateTimeOffset? RestoredAt { get; init; }

    [JsonIgnore]
    public bool NeedsRestore => Scope == ChangeScope.TemporarySession
        && (State is ChangeStatus.Applied or ChangeStatus.Verified
               or ChangeStatus.RestoreFailed or ChangeStatus.Conflict
           || (State == ChangeStatus.Failed && !string.IsNullOrWhiteSpace(BackupPath)));

    [JsonIgnore]
    public bool CanRestore => Reversibility == ChangeReversibility.Reversible
        && State is ChangeStatus.Applied or ChangeStatus.Verified
            or ChangeStatus.Failed or ChangeStatus.RestoreFailed or ChangeStatus.Conflict
        && !string.IsNullOrWhiteSpace(BackupPath);

    [JsonIgnore]
    public string ScopeLabel => Scope == ChangeScope.TemporarySession ? "Sessão temporária" : "Permanente";

    [JsonIgnore]
    public string ReversibilityLabel => Reversibility switch
    {
        ChangeReversibility.Reversible => "Reversível",
        ChangeReversibility.Irreversible => "Irreversível",
        _ => "Informativo"
    };

    [JsonIgnore]
    public string StateLabel => State switch
    {
        ChangeStatus.Pending => "Pendente",
        ChangeStatus.Applied => "Aplicada",
        ChangeStatus.Verified => "Verificada",
        ChangeStatus.Failed => "Falhou",
        ChangeStatus.Restored => "Restaurada",
        ChangeStatus.RestoreFailed => "Falha ao restaurar",
        ChangeStatus.Conflict => "Conflito",
        _ => "Desconhecido"
    };

    [JsonIgnore]
    public string DisplayLine =>
        $"{CreatedAt.LocalDateTime:dd/MM/yyyy HH:mm} | {ScopeLabel} | {Action} | {ReversibilityLabel} | {StateLabel}";
}

public sealed record RegistryTweakPayload(string Hive, string KeyPath, string ValueName,
    RegistryValueKind Kind, object Data, bool Remove = false);

public sealed record PowerPlanTweakPayload(string PreferredSchemeId);

public enum ServiceStartMode { Disabled, Manual, Automatic, AutomaticDelayed }

public sealed record ServiceTweakPayload(string ServiceName, ServiceStartMode DesiredStartMode);

public sealed record ServiceState(string ServiceName, string StartType, bool DelayedAutoStart, bool WasRunning)
{
    public string Canonical => $"start={StartType};delayed={DelayedAutoStart}";
}

public sealed record ScheduledTaskTweakPayload(string TaskPath, bool Enable);

public sealed record TaskBackup(string TaskPath);

public sealed record TimerResolutionTweakPayload(uint Desired100Ns);

public sealed record TimerResolutionState(uint Minimum, uint Maximum, uint Current, uint Requested, uint Applied);

public sealed record ProcessPriorityTweakPayload(int ProcessId, string ProcessName);

public sealed record ProcessPriorityState(int ProcessId, string ProcessName, string Priority, int IoPriority)
{
    public string Canonical => $"priority={Priority};io={IoPriority}";
}

/// <summary>Processo alvo da suspensão temporária. Os ticks evitam atingir um PID reutilizado.</summary>
public sealed record SuspendProcessTweakPayload(int ProcessId, string ProcessName, long StartTimeUtcTicks);

public sealed record SuspendedProcessState(int ProcessId, string ProcessName, long StartTimeUtcTicks);

/// <summary>Quanto de evidência existe de que o tweak muda desempenho na prática.</summary>
public enum TweakEvidence
{
    /// <summary>Overhead real removido (captura de tela, serviço em segundo plano).</summary>
    Proven,
    /// <summary>Ajuda em alguns cenários (CPU-bound, rede, clocks) e é neutro em outros.</summary>
    Situational,
    /// <summary>Efeito pequeno ou indireto na maioria dos PCs.</summary>
    LowImpact,
    /// <summary>Placebo provável no Windows 10/11 atual; mantido por compatibilidade.</summary>
    PlaceboLikely
}

public static class TweakEvidenceInfo
{
    public static string Label(TweakEvidence evidence) => evidence switch
    {
        TweakEvidence.Proven => "COMPROVADO",
        TweakEvidence.Situational => "SITUACIONAL",
        TweakEvidence.LowImpact => "BAIXO IMPACTO",
        TweakEvidence.PlaceboLikely => "EVIDÊNCIA FRACA",
        _ => "SITUACIONAL"
    };
}

public sealed record TweakDefinition(
    string Id,
    string Name,
    string Category,
    string Description,
    ChangeKind Kind,
    ChangeScope Scope,
    ChangeReversibility Reversibility,
    object Payload,
    TweakEvidence Evidence = TweakEvidence.Situational);

public sealed record TweakPreview(string TweakId, string Name, string Target, string Current, string Desired)
{
    public bool AlreadyMatches => string.Equals(Current, Desired, StringComparison.Ordinal);

    public string DisplayLine => AlreadyMatches
        ? $"{Name}: já está no valor desejado ({Current})"
        : $"{Name}: {Current} → {Desired}";
}
