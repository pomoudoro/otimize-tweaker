using System.Diagnostics;

namespace Lunyx.App;

public sealed record BackgroundAppProfile(string ProcessName, string Label, string Category);

public sealed record BackgroundAppInstance(
    int ProcessId,
    string ProcessName,
    string Label,
    string Category,
    double MemoryMb,
    DateTimeOffset StartedAt)
{
    public string DisplayLine => $"{Label} — PID {ProcessId}, {MemoryMb:F0} MB";
}

/// <summary>
/// Apps conhecidos que disputam CPU/RAM/rede com o jogo e podem ser suspensos
/// sem derrubar áudio, voz ou o launcher. Somente leitura: nada é alterado aqui.
/// </summary>
public static class BackgroundAppAuditService
{
    public static IReadOnlyList<BackgroundAppProfile> Catalog { get; } = new BackgroundAppProfile[]
    {
        new("chrome", "Chrome", "Navegador"),
        new("msedge", "Edge", "Navegador"),
        new("firefox", "Firefox", "Navegador"),
        new("brave", "Brave", "Navegador"),
        new("opera", "Opera", "Navegador"),
        new("vivaldi", "Vivaldi", "Navegador"),

        new("OneDrive", "OneDrive", "Sincronização"),
        new("Dropbox", "Dropbox", "Sincronização"),
        new("GoogleDriveFS", "Google Drive", "Sincronização"),

        new("OneDriveStandaloneUpdater", "Atualizador do OneDrive", "Atualizador"),
        new("MicrosoftEdgeUpdate", "Atualizador do Edge", "Atualizador"),
        new("GoogleUpdate", "Atualizador do Google", "Atualizador"),
        new("AdobeARM", "Atualizador da Adobe", "Atualizador"),

        new("wallpaper64", "Wallpaper Engine", "Papel de parede"),
        new("wallpaper32", "Wallpaper Engine", "Papel de parede")
    };

    private static readonly Dictionary<string, BackgroundAppProfile> ByName = Catalog
        .GroupBy(profile => profile.ProcessName, StringComparer.OrdinalIgnoreCase)
        .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

    public static BackgroundAppProfile? Match(string processName) =>
        ByName.TryGetValue(processName.Trim(), out var profile) ? profile : null;

    public static IReadOnlyList<BackgroundAppInstance> Audit()
    {
        var found = new List<BackgroundAppInstance>();
        foreach (var process in Process.GetProcesses())
        {
            try
            {
                if (process.Id == Environment.ProcessId) continue;
                var profile = Match(process.ProcessName);
                if (profile is null) continue;

                found.Add(new BackgroundAppInstance(
                    process.Id,
                    process.ProcessName,
                    profile.Label,
                    profile.Category,
                    process.WorkingSet64 / 1048576d,
                    TryStartTime(process)));
            }
            catch { /* processo encerrou ou não permite leitura */ }
            finally { process.Dispose(); }
        }
        return found.OrderBy(app => app.Category).ThenBy(app => app.Label).ToArray();
    }

    public static string Describe(IReadOnlyList<BackgroundAppInstance> apps) => apps.Count == 0
        ? "Nenhum app conhecido de segundo plano detectado agora."
        : $"{apps.Count} app(s) detectado(s): " +
          string.Join(", ", apps.Select(app => $"{app.Label} ({app.MemoryMb:F0} MB)"));

    /// <summary>Monta um tweak de suspensão por processo detectado, para a sessão.</summary>
    public static IReadOnlyList<TweakDefinition> BuildSessionTweaks(int? excludeProcessId = null) =>
        Audit()
            .Where(app => app.ProcessId != excludeProcessId)
            .Select(app => new TweakDefinition(
                $"session.background.suspend.{app.ProcessId}",
                "Suspender " + app.Label,
                "Segundo plano",
                $"{app.Label} (PID {app.ProcessId}) fica suspenso durante a sessão e é retomado ao encerrar.",
                ChangeKind.ProcessSuspension,
                ChangeScope.TemporarySession,
                ChangeReversibility.Reversible,
                new SuspendProcessTweakPayload(
                    app.ProcessId, app.ProcessName, app.StartedAt.UtcTicks),
                TweakEvidence.Situational))
            .ToArray();

    private static DateTimeOffset TryStartTime(Process process)
    {
        try { return new DateTimeOffset(process.StartTime.ToUniversalTime(), TimeSpan.Zero); }
        catch { return DateTimeOffset.MinValue; }
    }
}
