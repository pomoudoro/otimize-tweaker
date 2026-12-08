namespace Lunyx.App;

public static class CleanupActionService
{
    /// <summary>Limpa as categorias escolhidas e registra o resultado no ledger como permanente.</summary>
    public static async Task<CleanupResult> RunAsync(CleanupScan scan, IReadOnlyCollection<string> selectedLabels,
        CancellationToken cancellationToken = default)
    {
        var selected = scan.Categories
            .Where(category => selectedLabels.Contains(category.Label, StringComparer.OrdinalIgnoreCase))
            .ToArray();
        var files = selected.Sum(category => category.FileCount);
        var bytes = selected.Sum(category => category.TotalBytes);

        var result = await CleanupService.CleanAsync(scan, selectedLabels);
        await ChangeLedger.AddAsync(new ChangeEntry
        {
            Action = "Limpeza de arquivos temporários",
            Category = "Armazenamento",
            Scope = ChangeScope.Permanent,
            Reversibility = ChangeReversibility.Irreversible,
            Kind = ChangeKind.FileDeletion,
            OriginalState = $"Categorias: {string.Join(", ", selected.Select(category => category.Label))}; " +
                            $"arquivos: {files}; estimativa: {bytes / 1024d / 1024d:F1} MB",
            AppliedState = result.Summary,
            State = ChangeStatus.Applied,
            Details = "Exclusão permanente nesta versão. Não é revertida ao encerrar sessão de jogo."
        });
        return result;
    }
}
