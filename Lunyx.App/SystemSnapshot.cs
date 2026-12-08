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
    public string Summary => $"{WindowsName} {WindowsVersion} (build {Build})\n" +
        $"CPU: {CpuName} — {LogicalProcessors} processadores lógicos\n" +
        $"GPU: {GpuName}\n" +
        $"Memória: {AvailableRamGb:F1} GB disponíveis de {TotalRamGb:F1} GB\n" +
        $"Unidade {SystemDrive}: {DriveFreeGb:F1} GB livres de {DriveTotalGb:F1} GB\n" +
        $"Inicialização: {StartupEntryCount} entradas de execução detectadas\n" +
        $"Plano de energia: {PowerPlan}\n" +
        $"Processos em execução: {RunningProcessCount}";
}