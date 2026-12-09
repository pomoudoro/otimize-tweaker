namespace Lunyx.App;

public enum FindingSeverity
{
    Critical,
    Warning,
    Info
}

public enum FindingActionKind
{
    None,
    OpenDiagnosis,
    OpenCleanup,
    OpenGaming
}

/// <summary>
/// Um achado acionável do diagnóstico. A ordem importa: o primeiro é a próxima ação.
/// </summary>
public sealed record Finding(
    string Id,
    FindingSeverity Severity,
    string Title,
    string Evidence,
    string WhyItMatters,
    string ActionLabel,
    FindingActionKind Action,
    int Impact)
{
    public string SeverityLabel => Severity switch
    {
        FindingSeverity.Critical => "PRIORIDADE",
        FindingSeverity.Warning => "ATENÇÃO",
        _ => "INFORMAÇÃO"
    };

    public bool IsCritical => Severity == FindingSeverity.Critical;
}

/// <summary>
/// Transforma um <see cref="SystemSnapshot"/> em achados ordenados por severidade e impacto.
/// Puro e testável: não lê hardware, não altera nada.
/// </summary>
public static class FindingBuilder
{
    public static IReadOnlyList<Finding> Build(SystemSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var findings = new List<Finding>();

        // --- monitores ---------------------------------------------------------
        foreach (var display in snapshot.Displays)
        {
            if (display.BelowMaxRefresh)
            {
                findings.Add(new Finding(
                    "display.refresh." + display.Device,
                    FindingSeverity.Critical,
                    $"{display.Monitor} está em {display.CurrentHz} Hz",
                    $"O painel suporta {display.MaxHzAtResolution} Hz em {display.Width}×{display.Height}.",
                    "É o ganho mais barato que existe: sem risco e sem custo. Enquanto a taxa estiver limitada, todo o resto do ajuste rende menos.",
                    "Como corrigir",
                    FindingActionKind.OpenDiagnosis,
                    100));
            }
            else if (display.BelowNativeResolution)
            {
                findings.Add(new Finding(
                    "display.resolution." + display.Device,
                    FindingSeverity.Info,
                    $"{display.Monitor} em resolução reduzida",
                    $"Atual {display.Width}×{display.Height}; máxima {display.MaxWidth}×{display.MaxHeight}.",
                    "Pode ser intencional (jogo renderizando abaixo do nativo). Confirme antes de mudar.",
                    "Revisar",
                    FindingActionKind.OpenDiagnosis,
                    20));
            }
        }

        // --- sistema -----------------------------------------------------------
        if (snapshot.IsWindows10EndOfSupport)
        {
            findings.Add(new Finding(
                "windows.eos",
                FindingSeverity.Critical,
                "Windows 10 fora do suporte padrão",
                "O suporte padrão terminou em 14/10/2025.",
                "Sem atualizações de segurança, jogos e drivers deixam de receber correções. Avalie as opções oficiais de migração.",
                "Entender",
                FindingActionKind.OpenDiagnosis,
                90));
        }

        // --- memória e disco ---------------------------------------------------
        var hardware = snapshot.Hardware;
        var modules = hardware.Modules;
        if (modules.Count > 0)
        {
            var configured = modules.Max(module => module.ConfiguredMtps);
            var rated = modules.Max(module => module.SpeedMtps);

            if (configured > 0 && rated > 0 && configured < rated - 100)
            {
                findings.Add(new Finding(
                    "ram.xmp",
                    FindingSeverity.Warning,
                    $"RAM em {configured} MT/s (suporta {rated})",
                    "XMP/EXPO está desligado na BIOS.",
                    "Ganho real em jogos limitados por CPU, principalmente em Ryzen. Custa uma visita à BIOS, não dinheiro.",
                    "Como ativar",
                    FindingActionKind.OpenDiagnosis,
                    70));
            }

            if (modules.Count == 1 && hardware.TotalGb <= 16)
            {
                findings.Add(new Finding(
                    "ram.single-channel",
                    FindingSeverity.Warning,
                    "Memória em single-channel",
                    $"Apenas 1 módulo instalado ({hardware.TotalGb:F0} GB).",
                    "Single-channel derruba o 1% low e aparece como engasgo, não como FPS médio baixo. Um segundo módulo igual é o upgrade mais barato.",
                    "Entender",
                    FindingActionKind.OpenDiagnosis,
                    75));
            }

            if (hardware.TotalGb > 0 && hardware.TotalGb < 16)
            {
                findings.Add(new Finding(
                    "ram.capacity",
                    FindingSeverity.Warning,
                    $"Apenas {hardware.TotalGb:F0} GB de RAM",
                    "Jogos atuais com navegador ou overlay passam disso com facilidade.",
                    "O sintoma é stutter e 1% low baixo. Feche abas e apps antes de jogar.",
                    "Ver apps",
                    FindingActionKind.OpenGaming,
                    60));
            }

            if (hardware.SystemDisk is { IsHdd: true } disk)
            {
                findings.Add(new Finding(
                    "disk.hdd",
                    FindingSeverity.Warning,
                    "Windows instalado em HDD",
                    disk.Label,
                    "Texturas, streaming e carregamento sofrem. SSD é o upgrade com maior efeito percebido.",
                    "Entender",
                    FindingActionKind.OpenDiagnosis,
                    80));
            }
        }

        if (snapshot.DriveTotalGb > 0)
        {
            var freeRatio = snapshot.DriveFreeGb / snapshot.DriveTotalGb;
            if (freeRatio < 0.15)
            {
                findings.Add(new Finding(
                    "disk.free",
                    freeRatio < 0.10 ? FindingSeverity.Critical : FindingSeverity.Warning,
                    $"Pouco espaço livre em {snapshot.SystemDrive}",
                    $"{snapshot.DriveFreeGb:F0} GB livres de {snapshot.DriveTotalGb:F0} GB ({freeRatio:P0}).",
                    "Disco quase cheio degrada cache, atualizações e instalação de jogos.",
                    "Liberar espaço",
                    FindingActionKind.OpenCleanup,
                    freeRatio < 0.10 ? 65 : 55));
            }
        }

        // --- inicialização e carga --------------------------------------------
        if (snapshot.StartupEntryCount > 10)
        {
            findings.Add(new Finding(
                "startup.many",
                snapshot.StartupEntryCount > 20 ? FindingSeverity.Warning : FindingSeverity.Info,
                $"{snapshot.StartupEntryCount} programas na inicialização",
                "Programas que abrem junto com o Windows.",
                "Aumenta o tempo de boot e a memória ocupada antes do jogo. Desative só o que você reconhece.",
                "Revisar lista",
                FindingActionKind.OpenCleanup,
                snapshot.StartupEntryCount > 20 ? 45 : 30));
        }

        if (snapshot.CpuLoadPercent >= 85)
        {
            findings.Add(new Finding(
                "cpu.load",
                FindingSeverity.Info,
                $"CPU ocupada agora ({snapshot.CpuLoadPercent:F0}%)",
                "Amostra momentânea da leitura.",
                "Antes de medir FPS, feche o que está consumindo CPU — senão o número não representa o jogo.",
                "Ver processos",
                FindingActionKind.OpenGaming,
                40));
        }

        if (snapshot.PowerPlan.Contains("Equilibrado", StringComparison.OrdinalIgnoreCase)
            || snapshot.PowerPlan.Contains("Balanced", StringComparison.OrdinalIgnoreCase))
        {
            findings.Add(new Finding(
                "power.balanced",
                FindingSeverity.Info,
                "Plano de energia Equilibrado",
                snapshot.PowerPlan,
                "Para o dia a dia está correto. Na sessão de jogo o Lunyx troca temporariamente e restaura ao encerrar.",
                "Abrir modo jogo",
                FindingActionKind.OpenGaming,
                15));
        }

        if (findings.Count == 0)
        {
            findings.Add(new Finding(
                "all-clear",
                FindingSeverity.Info,
                "Nenhum gargalo evidente nesta leitura",
                "Hardware, monitor, memória, disco e inicialização dentro do esperado.",
                "O próximo passo é medir o jogo de verdade. Sem número, otimização é chute.",
                "Medir FPS",
                FindingActionKind.OpenGaming,
                0));
        }

        return findings
            .OrderBy(finding => finding.Severity)
            .ThenByDescending(finding => finding.Impact)
            .ToArray();
    }

    /// <summary>Achado que vira a próxima ação da tela inicial; nulo se não houver.</summary>
    public static Finding? Top(IReadOnlyList<Finding> findings) =>
        findings.Count == 0 ? null : findings[0];
}
