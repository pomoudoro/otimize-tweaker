namespace Lunyx.App;

public sealed class SystemSnapshot
{
    public string WindowsName { get; init; } = "Windows";
    public string WindowsVersion { get; init; } = "Desconhecida";
    public string Build { get; init; } = "—";
    public string CpuName { get; init; } = "Não identificado";
    public int LogicalProcessors { get; init; }
    public double CpuLoadPercent { get; init; }
    public double TotalRamGb { get; init; }
    public double AvailableRamGb { get; init; }
    public string GpuName { get; init; } = "Não identificado";
    public string SystemDrive { get; init; } = "C:";
    public double DriveTotalGb { get; init; }
    public double DriveFreeGb { get; init; }
    public int StartupEntryCount { get; init; }
    public string PowerPlan { get; init; } = "Não identificado";
    public int RunningProcessCount { get; init; }
    public IReadOnlyList<string> TopProcesses { get; init; } = Array.Empty<string>();
    public bool IsWindows10 { get; init; }
    public bool IsWindows10EndOfSupport { get; init; }

    /// <summary>Modo atual de cada monitor ativo versus o máximo suportado pelo painel.</summary>
    public IReadOnlyList<DisplayAudit> Displays { get; init; } = Array.Empty<DisplayAudit>();

    /// <summary>Módulos de RAM e tipo do disco do sistema (vazio se o WMI não responder).</summary>
    public HardwareAudit Hardware { get; init; } = HardwareAudit.Empty;

    public string DisplaySummary => DisplayAuditService.DescribeMain(Displays);

    public string HardwareSummary => Hardware.Describe();

    public string Summary
    {
        get
        {
            var lines = new List<string>
            {
                $"{WindowsName} {WindowsVersion} (build {Build})",
                $"CPU: {CpuName} — {LogicalProcessors} processadores lógicos",
                $"GPU: {GpuName}",
                $"Memória: {AvailableRamGb:F1} GB disponíveis de {TotalRamGb:F1} GB",
                $"Unidade {SystemDrive}: {DriveFreeGb:F1} GB livres de {DriveTotalGb:F1} GB",
                $"Inicialização: {StartupEntryCount} entradas de execução detectadas",
                $"Plano de energia: {PowerPlan}",
                $"Processos em execução: {RunningProcessCount}"
            };
            if (!string.IsNullOrWhiteSpace(DisplaySummary)) lines.Add("Monitor: " + DisplaySummary);
            if (!string.IsNullOrWhiteSpace(HardwareSummary)) lines.Add("RAM/disco: " + HardwareSummary);
            return string.Join("\n", lines);
        }
    }
}
