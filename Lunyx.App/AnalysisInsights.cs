namespace Lunyx.App;

/// <summary>Vereditos em linguagem simples a partir de um <see cref="SystemSnapshot"/> (puro/testável).</summary>
public static class AnalysisInsights
{
    public static IReadOnlyList<string> Build(SystemSnapshot s)
    {
        ArgumentNullException.ThrowIfNull(s);

        var lines = new List<string>
        {
            $"Seu PC: {s.WindowsName} {s.WindowsVersion} (build {s.Build}), CPU {s.CpuName}, GPU {s.GpuName}"
        };

        if (!string.IsNullOrWhiteSpace(s.DisplaySummary))
            lines.Add("Monitor: " + s.DisplaySummary);
        if (!string.IsNullOrWhiteSpace(s.HardwareSummary))
            lines.Add("RAM/disco: " + s.HardwareSummary);

        var alerts = new List<string>();

        if (s.IsWindows10EndOfSupport)
            alerts.Add("Seu Windows 10 está fora do suporte padrão. Mantenha os updates de segurança disponíveis e avalie a migração para uma versão com suporte.");

        // Taxa de atualização e resolução: causa imediata de FPS baixo e barata de corrigir.
        alerts.AddRange(DisplayAuditService.BuildWarnings(s.Displays));

        // RAM em single-channel/XMP desligado e sistema em HDD: explicam stutter e 1% low.
        alerts.AddRange(s.Hardware.Warnings);

        if (s.DriveTotalGb > 0 && s.DriveFreeGb / s.DriveTotalGb < 0.15)
            alerts.Add($"Pouco espaço livre no disco do sistema ({s.SystemDrive}): apenas {s.DriveFreeGb:F1} GB livres de {s.DriveTotalGb:F1} GB. Libere espaço na página Otimizar.");

        if (s.StartupEntryCount > 10)
            alerts.Add($"Muitos programas abrem junto com o Windows ({s.StartupEntryCount}). Revise na página Otimizar.");

        if (s.CpuLoadPercent >= 80)
            alerts.Add($"Uso de CPU alto neste momento (amostra): {s.CpuLoadPercent:F0}%. Feche programas pesados antes de medir de novo.");

        if (s.PowerPlan.Contains("Equilibrado", StringComparison.OrdinalIgnoreCase)
            || s.PowerPlan.Contains("Balanced", StringComparison.OrdinalIgnoreCase))
            alerts.Add("Plano Equilibrado economiza energia; na sessão de jogo o Lunyx usa Ultimate temporariamente.");
        else if (s.PowerPlan.Contains("Ultimate", StringComparison.OrdinalIgnoreCase))
            alerts.Add("Plano Ultimate Performance ativo: bom para jogos, maior consumo.");

        if (s.TotalRamGb > 0 && s.AvailableRamGb < s.TotalRamGb * 0.15)
            alerts.Add($"Pouca memória livre agora: {s.AvailableRamGb:F1} GB de {s.TotalRamGb:F1} GB.");

        if (alerts.Count == 0)
            alerts.Add("Nenhum alerta grave encontrado nesta leitura.");

        lines.AddRange(alerts);
        return lines;
    }
}
