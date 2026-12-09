using System.IO;
using System.Text;

namespace Lunyx.App;

/// <summary>Gera um relatório HTML único e local (snapshot + ledger + benchmarks) para suporte e comparação.</summary>
public static class ReportService
{
    public static async Task<string> ExportAsync(string path, SystemSnapshot? snapshot = null,
        CancellationToken cancellationToken = default)
    {
        var entries = await ChangeLedger.ReadAsync();
        var benchmarks = await BenchmarkService.ListRecordsAsync();
        var comparisons = await BenchmarkService.ListComparisonRecordsAsync();
        var html = BuildHtml(snapshot, entries, benchmarks, comparisons, DateTimeOffset.Now);
        await File.WriteAllTextAsync(path, html, new UTF8Encoding(true), cancellationToken);
        return path;
    }

    public static string BuildHtml(
        SystemSnapshot? snapshot,
        IReadOnlyList<ChangeEntry> entries,
        IReadOnlyList<BenchmarkRecord> benchmarks,
        IReadOnlyList<BenchmarkComparison> comparisons,
        DateTimeOffset generatedAt)
    {
        var html = new StringBuilder();
        html.AppendLine("<!DOCTYPE html><html lang=\"pt-BR\"><head><meta charset=\"utf-8\">");
        html.AppendLine("<title>Lunyx — Relatório do sistema</title>");
        html.AppendLine("<style>body{font-family:Segoe UI,sans-serif;background:#0b1220;color:#dce5f0;margin:40px}table{border-collapse:collapse;width:100%;margin:12px 0 28px}th,td{border:1px solid #223044;padding:6px 10px;text-align:left}th{background:#142331}pre{background:#0f1722;border:1px solid #223044;padding:12px;white-space:pre-wrap}h1{color:#72e0c1}h2{color:#72e0c1;margin-top:32px}</style></head><body>");
        html.AppendLine("<h1>Lunyx — Relatório do sistema</h1>");
        html.AppendLine($"<p>Gerado localmente em {Escape(generatedAt.ToString("dd/MM/yyyy HH:mm:ss"))}. Nenhum dado foi enviado para fora do computador.</p>");

        html.AppendLine("<h2>Sistema</h2>");
        if (snapshot is null)
        {
            html.AppendLine("<p>Nenhuma análise executada nesta sessão. Abra \"Analisar meu PC\" e exporte de novo para incluir o snapshot.</p>");
        }
        else
        {
            html.AppendLine("<table>");
            Row(html, "Windows", $"{snapshot.WindowsName} {snapshot.WindowsVersion} (build {snapshot.Build})");
            Row(html, "CPU", snapshot.CpuName);
            Row(html, "GPU", snapshot.GpuName);
            Row(html, "RAM", $"{snapshot.TotalRamGb:F1} GB ({snapshot.AvailableRamGb:F1} GB disponíveis)");
            if (!string.IsNullOrWhiteSpace(snapshot.DisplaySummary))
                Row(html, "Monitor", snapshot.DisplaySummary);
            if (!string.IsNullOrWhiteSpace(snapshot.HardwareSummary))
                Row(html, "RAM/disco", snapshot.HardwareSummary);
            Row(html, "Disco do sistema", $"{snapshot.SystemDrive}: {snapshot.DriveFreeGb:F1} GB livres de {snapshot.DriveTotalGb:F1} GB");
            Row(html, "Plano de energia", snapshot.PowerPlan);
            Row(html, "Entradas de inicialização", snapshot.StartupEntryCount.ToString());
            Row(html, "Processos ativos", snapshot.RunningProcessCount.ToString());
            html.AppendLine("</table>");
            html.AppendLine("<h3>Diagnóstico</h3><pre>" +
                Escape(string.Join("\n", AnalysisInsights.Build(snapshot))) + "</pre>");
            if (snapshot.TopProcesses.Count > 0)
            {
                html.AppendLine("<h3>Processos com maior memória</h3><pre>" +
                    Escape(string.Join("\n", snapshot.TopProcesses)) + "</pre>");
            }
        }

        html.AppendLine("<h2>Comparações A/B de benchmark</h2>");
        if (comparisons.Count == 0)
        {
            html.AppendLine("<p>Nenhuma comparação A/B registrada.</p>");
        }
        else
        {
            foreach (var comparison in comparisons.Reverse())
                html.AppendLine("<pre>" + Escape(comparison.Summary) + "</pre>");
        }

        html.AppendLine("<h2>Medições de benchmark</h2>");
        if (benchmarks.Count == 0)
        {
            html.AppendLine("<p>Nenhuma medição registrada.</p>");
        }
        else
        {
            html.AppendLine("<table><tr><th>Data</th><th>Processo</th><th>FPS médio</th><th>1% low</th><th>0,1% low</th></tr>");
            foreach (var record in benchmarks.Reverse())
            {
                html.AppendLine(
                    $"<tr><td>{Escape(record.At.LocalDateTime.ToString("dd/MM/yyyy HH:mm"))}</td><td>{Escape(record.Process)}</td>" +
                    $"<td>{record.Result.AverageFps:F1}</td><td>{record.Result.OnePercentLowFps:F1}</td>" +
                    $"<td>{record.Result.PointOnePercentLowFps:F1}</td></tr>");
            }
            html.AppendLine("</table>");
        }

        html.AppendLine("<h2>Histórico de alterações</h2>");
        if (entries.Count == 0)
        {
            html.AppendLine("<p>Nenhuma alteração registrada.</p>");
        }
        else
        {
            html.AppendLine("<table><tr><th>Data</th><th>Ação</th><th>Categoria</th><th>Escopo</th><th>Estado</th><th>Destino</th></tr>");
            foreach (var entry in entries)
            {
                html.AppendLine(
                    $"<tr><td>{Escape(entry.CreatedAt.LocalDateTime.ToString("dd/MM/yyyy HH:mm"))}</td>" +
                    $"<td>{Escape(entry.Action)}</td><td>{Escape(entry.Category)}</td>" +
                    $"<td>{Escape(entry.ScopeLabel)}</td><td>{Escape(entry.StateLabel)}</td>" +
                    $"<td>{Escape(entry.Target)}</td></tr>");
            }
            html.AppendLine("</table>");
        }

        html.AppendLine("</body></html>");
        return html.ToString();

        static void Row(StringBuilder builder, string label, string value) =>
            builder.AppendLine($"<tr><th>{Escape(label)}</th><td>{Escape(value)}</td></tr>");
    }

    // Escapa só o necessário para HTML; acentos ficam legíveis no arquivo UTF-8.
    private static string Escape(string? value) => (value ?? "")
        .Replace("&", "&amp;")
        .Replace("<", "&lt;")
        .Replace(">", "&gt;")
        .Replace("\"", "&quot;")
        .Replace("'", "&#39;");
}

