using System.IO;
using System.Text.RegularExpressions;

namespace Lunyx.App;

public sealed class PowerPlanExecutor : IChangeExecutor
{
    private static readonly Guid BalancedScheme = Guid.Parse("381b4222-f694-41f0-9685-ff5bb260df2e");
    private static readonly Regex GuidPattern = new(
        @"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}",
        RegexOptions.Compiled);
    private static readonly Regex NamePattern = new(@"\(([^)]*)\)", RegexOptions.Compiled);

    public ChangeKind Kind => ChangeKind.PowerPlan;

    public async Task<TweakPreview> PreviewAsync(TweakDefinition tweak, CancellationToken cancellationToken = default)
    {
        var active = await ReadActiveAsync(cancellationToken);
        var preferred = Guid.Parse(((PowerPlanTweakPayload)tweak.Payload).PreferredSchemeId);
        var current = $"{active.Name} ({active.Id})";
        return new TweakPreview(tweak.Id, tweak.Name, "Plano de energia ativo",
            current, active.Id == preferred ? current : $"Ultimate Performance ({preferred})");
    }

    public static async Task<(Guid Id, string Name)> ReadActiveAsync(CancellationToken cancellationToken = default)
    {
        var result = await ProcessRunner.RunAsync("powercfg.exe", new[] { "/getactivescheme" }, cancellationToken);
        if (!result.Success)
            throw new InvalidOperationException("powercfg /getactivescheme falhou: " + result.Error.Trim());
        return ParseScheme(result.Output);
    }

    public async Task<ChangeEntry> ApplyAsync(TweakDefinition tweak, string sessionId,
        CancellationToken cancellationToken = default)
    {
        var entryId = Guid.NewGuid();
        var original = await ReadActiveAsync(cancellationToken);
        var backupPath = await BackupService.CreatePowerPlanBackupAsync(entryId, original.Id, original.Name);
        var preferred = Guid.Parse(((PowerPlanTweakPayload)tweak.Payload).PreferredSchemeId);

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
            Target = "Plano de energia ativo",
            OriginalState = $"scheme={original.Id}",
            AppliedState = $"scheme={preferred}",
            BackupPath = backupPath,
            Details = tweak.Description
        };

        try
        {
            var target = await EnsureSchemeAsync(preferred, cancellationToken);
            entry = entry with { AppliedState = $"scheme={target}" };
            await SetActiveAsync(target, cancellationToken);
            var current = await ReadActiveAsync(cancellationToken);
            var verified = current.Id == target;
            return entry with
            {
                State = verified ? ChangeStatus.Verified : ChangeStatus.Failed,
                Error = verified ? "" : $"Plano ativo após aplicar: {current.Id}"
            };
        }
        catch (Exception ex)
        {
            AppLog.Error($"Falha ao aplicar plano de energia {tweak.Id}", ex);
            return entry with { State = ChangeStatus.Failed, Error = ex.Message };
        }
    }

    public async Task<string> ReadCurrentStateAsync(ChangeEntry entry, CancellationToken cancellationToken = default)
    {
        var active = await ReadActiveAsync(cancellationToken);
        return $"scheme={active.Id}";
    }

    public async Task RestoreFromBackupAsync(ChangeEntry entry, CancellationToken cancellationToken = default)
    {
        await VerifyBackupAsync(entry, cancellationToken);
        var backup = await JsonFile.ReadAsync<PowerPlanBackup>(Path.Combine(entry.BackupPath, "power.json"))
            ?? throw new InvalidOperationException("Backup de plano de energia inválido.");

        if (await TrySetActiveAsync(backup.ActiveScheme, cancellationToken)) return;

        var exported = Path.Combine(entry.BackupPath, "active-plan.pow");
        if (File.Exists(exported))
        {
            await ProcessRunner.RunAsync("powercfg.exe", new[] { "/import", exported }, cancellationToken);
            if (await TrySetActiveAsync(backup.ActiveScheme, cancellationToken)) return;
        }

        if (await TrySetActiveAsync(BalancedScheme, cancellationToken))
            throw new InvalidOperationException(
                "O plano original não existe mais. O plano Equilibrado foi ativado como fallback.");

        throw new InvalidOperationException("Não foi possível reativar nenhum plano de energia.");
    }

    private static async Task<Guid> EnsureSchemeAsync(Guid preferred, CancellationToken cancellationToken)
    {
        var list = await ProcessRunner.RunAsync("powercfg.exe", new[] { "/list" }, cancellationToken);
        if (list.Output.Contains(preferred.ToString(), StringComparison.OrdinalIgnoreCase))
            return preferred;

        var duplicate = await ProcessRunner.RunAsync("powercfg.exe",
            new[] { "-duplicatescheme", preferred.ToString() }, cancellationToken);
        var match = GuidPattern.Match(duplicate.Output);
        if (!duplicate.Success || !match.Success)
            throw new InvalidOperationException(
                "O plano Ultimate Performance não existe e não pôde ser criado (requer administrador): " +
                (duplicate.Error + duplicate.Output).Trim());
        return Guid.Parse(match.Value);
    }

    private static async Task SetActiveAsync(Guid scheme, CancellationToken cancellationToken)
    {
        var result = await ProcessRunner.RunAsync("powercfg.exe",
            new[] { "/setactive", scheme.ToString() }, cancellationToken);
        if (!result.Success)
            throw new InvalidOperationException("powercfg /setactive falhou: " + result.Error.Trim());
    }

    private static async Task<bool> TrySetActiveAsync(Guid scheme, CancellationToken cancellationToken)
    {
        try
        {
            var result = await ProcessRunner.RunAsync("powercfg.exe",
                new[] { "/setactive", scheme.ToString() }, cancellationToken);
            return result.Success;
        }
        catch
        {
            return false;
        }
    }

    public Task VerifyBackupAsync(ChangeEntry entry, CancellationToken cancellationToken = default) =>
        BackupService.VerifyAsync(entry.BackupPath);

    private static (Guid Id, string Name) ParseScheme(string output)
    {
        var match = GuidPattern.Match(output);
        if (!match.Success)
            throw new InvalidOperationException("Não foi possível interpretar a saída do powercfg: " + output.Trim());
        var guid = Guid.Parse(match.Value);
        var rest = output[(match.Index + match.Length)..];
        var name = NamePattern.Match(rest);
        return (guid, name.Success ? name.Groups[1].Value.Trim() : "");
    }
}
