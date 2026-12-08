using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Lunyx.App;

public sealed class ScheduledTaskExecutor : IChangeExecutor
{
    private static readonly Regex EnabledPattern = new(
        @"<Enabled>\s*(?<value>true|false)\s*</Enabled>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public ChangeKind Kind => ChangeKind.ScheduledTask;

    public async Task<TweakPreview> PreviewAsync(TweakDefinition tweak, CancellationToken cancellationToken = default)
    {
        var payload = (ScheduledTaskTweakPayload)tweak.Payload;
        var enabled = IsEnabledFromXml(await QueryXmlAsync(payload.TaskPath, cancellationToken));
        return new TweakPreview(tweak.Id, tweak.Name, payload.TaskPath,
            $"enabled={enabled}", $"enabled={payload.Enable}");
    }

    public async Task<ChangeEntry> ApplyAsync(TweakDefinition tweak, string sessionId,
        CancellationToken cancellationToken = default)
    {
        var payload = (ScheduledTaskTweakPayload)tweak.Payload;
        var entryId = Guid.NewGuid();
        var xml = await QueryXmlAsync(payload.TaskPath, cancellationToken);
        var originalEnabled = IsEnabledFromXml(xml);
        var backup = await BackupService.CreateTaskBackupAsync(entryId, payload.TaskPath, xml);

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
            Target = payload.TaskPath,
            ValueName = "enabled",
            OriginalState = $"enabled={originalEnabled}",
            AppliedState = $"enabled={payload.Enable}",
            BackupPath = backup,
            Details = tweak.Description
        };

        try
        {
            await ChangeAsync(payload.TaskPath, payload.Enable, cancellationToken);
            var current = IsEnabledFromXml(await QueryXmlAsync(payload.TaskPath, cancellationToken));
            var verified = current == payload.Enable;
            return entry with
            {
                State = verified ? ChangeStatus.Verified : ChangeStatus.Failed,
                Error = verified ? "" : $"Leitura após aplicar: enabled={current}"
            };
        }
        catch (Exception ex)
        {
            AppLog.Error($"Falha ao alterar tarefa {payload.TaskPath}", ex);
            return entry with { State = ChangeStatus.Failed, Error = ex.Message };
        }
    }

    public async Task<string> ReadCurrentStateAsync(ChangeEntry entry, CancellationToken cancellationToken = default) =>
        "enabled=" + IsEnabledFromXml(await QueryXmlAsync(entry.Target, cancellationToken));

    public Task VerifyBackupAsync(ChangeEntry entry, CancellationToken cancellationToken = default) =>
        BackupService.VerifyAsync(entry.BackupPath);

    public async Task RestoreFromBackupAsync(ChangeEntry entry, CancellationToken cancellationToken = default)
    {
        await VerifyBackupAsync(entry, cancellationToken);
        var task = await JsonFile.ReadAsync<TaskBackup>(Path.Combine(entry.BackupPath, "task.json"))
            ?? throw new InvalidOperationException("Backup de tarefa inválido.");
        var xmlPath = Path.Combine(entry.BackupPath, "task.xml");

        var result = await ProcessRunner.RunAsync("schtasks.exe",
            new[] { "/create", "/tn", task.TaskPath, "/xml", xmlPath, "/f" }, cancellationToken);
        if (!result.Success)
            throw new InvalidOperationException("schtasks /create falhou: " + (result.Error + result.Output).Trim());
    }

    public static bool IsEnabledFromXml(string xml)
    {
        var match = EnabledPattern.Match(xml);
        return !match.Success || bool.Parse(match.Groups["value"].Value);
    }

    public static string[] BuildChangeArguments(string taskPath, bool enable) =>
        new[] { "/change", "/tn", taskPath, enable ? "/enable" : "/disable" };

    private static Task<ProcessResult> ChangeAsync(string taskPath, bool enable, CancellationToken cancellationToken) =>
        ProcessRunner.RunAsync("schtasks.exe", BuildChangeArguments(taskPath, enable), cancellationToken);

    private static async Task<string> QueryXmlAsync(string taskPath, CancellationToken cancellationToken)
    {
        var result = await ProcessRunner.RunBytesAsync("schtasks.exe",
            new[] { "/query", "/tn", taskPath, "/xml", "ONE" }, cancellationToken);
        if (result.ExitCode != 0)
            throw new InvalidOperationException("schtasks /query falhou: " +
                (result.Error + ProcessRunner.ConsoleEncoding.GetString(result.Output)).Trim());
        return DecodeXml(result.Output);
    }

    /// <summary>
    /// O schtasks declara UTF-16 no XML, mas na prática grava na página OEM do console.
    /// Respeita BOM quando existir e cai para OEM quando a declaração estiver errada.
    /// </summary>
    public static string DecodeXml(byte[] bytes)
    {
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        return ProcessRunner.ConsoleEncoding.GetString(bytes);
    }
}
