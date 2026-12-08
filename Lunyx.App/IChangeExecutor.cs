namespace Lunyx.App;

public interface IChangeExecutor
{
    ChangeKind Kind { get; }

    /// <summary>Valor atual e desejado antes de qualquer alteração (dry-run).</summary>
    Task<TweakPreview> PreviewAsync(TweakDefinition tweak, CancellationToken cancellationToken = default);

    /// <summary>Aplica o tweak depois de gravar o backup e devolve a entrada do ledger.</summary>
    Task<ChangeEntry> ApplyAsync(TweakDefinition tweak, string sessionId, CancellationToken cancellationToken = default);

    /// <summary>Estado atual no formato canônico usado para detectar conflito.</summary>
    Task<string> ReadCurrentStateAsync(ChangeEntry entry, CancellationToken cancellationToken = default);

    /// <summary>Confere a integridade do backup antes de qualquer restauração.</summary>
    Task VerifyBackupAsync(ChangeEntry entry, CancellationToken cancellationToken = default);

    /// <summary>Restaura exclusivamente a partir do backup; não decide conflito.</summary>
    Task RestoreFromBackupAsync(ChangeEntry entry, CancellationToken cancellationToken = default);
}
