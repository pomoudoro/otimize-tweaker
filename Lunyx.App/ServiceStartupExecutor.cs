using System.IO;
using System.Text.RegularExpressions;

namespace Lunyx.App;

public sealed class ServiceStartupExecutor : IChangeExecutor
{
    private static readonly Regex StartTypePattern = new(
        @"(AUTO_START|DEMAND_START|DISABLED|BOOT_START|SYSTEM_START)", RegexOptions.Compiled);

    public ChangeKind Kind => ChangeKind.ServiceStartup;

    public async Task<TweakPreview> PreviewAsync(TweakDefinition tweak, CancellationToken cancellationToken = default)
    {
        var payload = (ServiceTweakPayload)tweak.Payload;
        var current = await ReadStateAsync(payload.ServiceName, cancellationToken);
        return new TweakPreview(tweak.Id, tweak.Name, "Serviço " + payload.ServiceName,
            current.Canonical, Canonical(payload.DesiredStartMode));
    }

    public async Task<ChangeEntry> ApplyAsync(TweakDefinition tweak, string sessionId,
        CancellationToken cancellationToken = default)
    {
        var payload = (ServiceTweakPayload)tweak.Payload;
        var entryId = Guid.NewGuid();
        var original = await ReadStateAsync(payload.ServiceName, cancellationToken);
        var backup = await BackupService.CreateServiceBackupAsync(entryId, original);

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
            Target = "Serviço: " + payload.ServiceName,
            ValueName = "start",
            OriginalState = original.Canonical,
            AppliedState = Canonical(payload.DesiredStartMode),
            BackupPath = backup,
            Details = tweak.Description
        };

        try
        {
            if (payload.DesiredStartMode is ServiceStartMode.Disabled or ServiceStartMode.Manual)
                await ProcessRunner.RunAsync("sc.exe", new[] { "stop", payload.ServiceName }, cancellationToken);

            var config = await ProcessRunner.RunAsync("sc.exe",
                BuildConfigArguments(payload.ServiceName, payload.DesiredStartMode), cancellationToken);
            if (!config.Success)
                throw new InvalidOperationException("sc config falhou: " + (config.Error + config.Output).Trim());

            var current = await ReadStateAsync(payload.ServiceName, cancellationToken);
            var verified = current.Canonical == entry.AppliedState;
            return entry with
            {
                State = verified ? ChangeStatus.Verified : ChangeStatus.Failed,
                Error = verified ? "" : $"Leitura após aplicar: {current.Canonical}"
            };
        }
        catch (Exception ex)
        {
            AppLog.Error($"Falha ao aplicar serviço {payload.ServiceName}", ex);
            return entry with { State = ChangeStatus.Failed, Error = ex.Message };
        }
    }

    public async Task<string> ReadCurrentStateAsync(ChangeEntry entry, CancellationToken cancellationToken = default)
    {
        var name = ServiceNameFromEntry(entry);
        return (await ReadStateAsync(name, cancellationToken)).Canonical;
    }

    public Task VerifyBackupAsync(ChangeEntry entry, CancellationToken cancellationToken = default) =>
        BackupService.VerifyAsync(entry.BackupPath);

    public async Task RestoreFromBackupAsync(ChangeEntry entry, CancellationToken cancellationToken = default)
    {
        await VerifyBackupAsync(entry, cancellationToken);
        var state = await JsonFile.ReadAsync<ServiceState>(Path.Combine(entry.BackupPath, "service.json"))
            ?? throw new InvalidOperationException("Backup de serviço inválido.");

        var config = await ProcessRunner.RunAsync("sc.exe",
            new[] { "config", state.ServiceName, "start=", ScArgument(state.StartType, state.DelayedAutoStart) },
            cancellationToken);
        if (!config.Success)
            throw new InvalidOperationException("sc config falhou: " + (config.Error + config.Output).Trim());

        if (state.WasRunning)
            await ProcessRunner.RunAsync("sc.exe", new[] { "start", state.ServiceName }, cancellationToken);
    }

    public static string[] BuildConfigArguments(string serviceName, ServiceStartMode mode)
    {
        var (token, delayed) = Map(mode);
        return new[] { "config", serviceName, "start=", delayed ? "delayed-auto" : ScArgument(token, false) };
    }

    public static string Canonical(ServiceStartMode mode)
    {
        var (token, delayed) = Map(mode);
        return $"start={token};delayed={delayed}";
    }

    public static (string Token, bool Delayed) Map(ServiceStartMode mode) => mode switch
    {
        ServiceStartMode.Disabled => ("DISABLED", false),
        ServiceStartMode.Manual => ("DEMAND_START", false),
        ServiceStartMode.Automatic => ("AUTO_START", false),
        ServiceStartMode.AutomaticDelayed => ("AUTO_START", true),
        _ => ("DEMAND_START", false)
    };

    private static string ScArgument(string startType, bool delayed) => startType switch
    {
        "DEMAND_START" => "demand",
        "DISABLED" => "disabled",
        "AUTO_START" => delayed ? "delayed-auto" : "auto",
        "BOOT_START" => "boot",
        "SYSTEM_START" => "system",
        _ => "demand"
    };

    private static async Task<ServiceState> ReadStateAsync(string name, CancellationToken cancellationToken)
    {
        var qc = await ProcessRunner.RunAsync("sc.exe", new[] { "qc", name }, cancellationToken);
        if (!qc.Success)
            throw new InvalidOperationException($"sc qc {name} falhou: " + (qc.Error + qc.Output).Trim());

        var match = StartTypePattern.Match(qc.Output);
        if (!match.Success)
            throw new InvalidOperationException("Não foi possível ler o tipo de início de " + name);

        var delayed = qc.Output.Contains("DELAYED", StringComparison.OrdinalIgnoreCase);
        var query = await ProcessRunner.RunAsync("sc.exe", new[] { "query", name }, cancellationToken);
        var running = query.Output.Contains("RUNNING", StringComparison.OrdinalIgnoreCase);
        return new ServiceState(name, match.Groups[1].Value, delayed, running);
    }

    private static string ServiceNameFromEntry(ChangeEntry entry)
    {
        const string prefix = "Serviço: ";
        return entry.Target.StartsWith(prefix, StringComparison.Ordinal)
            ? entry.Target[prefix.Length..]
            : throw new ArgumentException("Alvo de serviço inválido: " + entry.Target);
    }
}
