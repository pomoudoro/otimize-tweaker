using System.IO;
using System.Text;
using Lunyx.App;

namespace Lunyx.Tests;

public class PrivacyTests
{
    [Fact]
    public void Catalog_has_unique_ids_and_all_kinds()
    {
        var items = PrivacyCatalog.Items;

        Assert.NotEmpty(items);
        Assert.Equal(items.Count, items.Select(item => item.Tweak.Id).Distinct().Count());
        Assert.All(items, item => Assert.False(string.IsNullOrWhiteSpace(item.Group)));
        Assert.Contains(items, item => item.Recommended);
        Assert.Contains(items, item => item.Tweak.Kind == ChangeKind.ServiceStartup);
        Assert.Contains(items, item => item.Tweak.Kind == ChangeKind.ScheduledTask);
        Assert.Contains(items, item => item.Tweak.Kind == ChangeKind.RegistryValue);
    }

    [Fact]
    public void Service_mode_mapping_is_exact()
    {
        Assert.Equal("start=DISABLED;delayed=False", ServiceStartupExecutor.Canonical(ServiceStartMode.Disabled));
        Assert.Equal("start=AUTO_START;delayed=True", ServiceStartupExecutor.Canonical(ServiceStartMode.AutomaticDelayed));

        Assert.Equal(new[] { "config", "SysMain", "start=", "disabled" },
            ServiceStartupExecutor.BuildConfigArguments("SysMain", ServiceStartMode.Disabled));
        Assert.Equal(new[] { "config", "SysMain", "start=", "delayed-auto" },
            ServiceStartupExecutor.BuildConfigArguments("SysMain", ServiceStartMode.AutomaticDelayed));
    }

    [Fact]
    public void Task_xml_enabled_state_is_parsed()
    {
        Assert.True(ScheduledTaskExecutor.IsEnabledFromXml("<Task><Settings><Enabled>true</Enabled></Settings></Task>"));
        Assert.False(ScheduledTaskExecutor.IsEnabledFromXml("<Task><Settings><Enabled>false</Enabled></Settings></Task>"));
        Assert.True(ScheduledTaskExecutor.IsEnabledFromXml("<Task><Settings></Settings></Task>"));
        Assert.Equal(new[] { "/change", "/tn", @"\Teste\Tarefa", "/disable" },
            ScheduledTaskExecutor.BuildChangeArguments(@"\Teste\Tarefa", false));
    }

    [Fact]
    public void Catalog_text_has_no_mojibake()
    {
        var texts = PrivacyCatalog.Items
            .SelectMany(item => new[]
            {
                item.Group, item.Tweak.Id, item.Tweak.Name, item.Tweak.Category,
                item.Tweak.Description, item.Impact
            })
            .Append(PrivacyCatalog.Category);

        Assert.All(texts, text =>
        {
            Assert.DoesNotContain("Ã", text);
            Assert.DoesNotContain("Â", text);
            Assert.DoesNotContain("â€", text);
        });
    }

    [Fact]
    public void Task_xml_is_decoded_from_utf16_bom_or_oem()
    {
        const string xml = "<Task><Settings><Enabled>false</Enabled></Settings></Task>";

        var utf16 = new byte[] { 0xFF, 0xFE }.Concat(Encoding.Unicode.GetBytes(xml)).ToArray();
        Assert.False(ScheduledTaskExecutor.IsEnabledFromXml(ScheduledTaskExecutor.DecodeXml(utf16)));

        var oem = ProcessRunner.ConsoleEncoding.GetBytes(xml);
        Assert.False(ScheduledTaskExecutor.IsEnabledFromXml(ScheduledTaskExecutor.DecodeXml(oem)));

        // Nem toda página OEM tem ã (ex.: 437 en-US): o roundtrip de acento só é
        // exigível quando a própria página de código consegue representá-lo.
        const string accentedText = "<Description>ação</Description>";
        var accented = ProcessRunner.ConsoleEncoding.GetBytes(accentedText);
        if (ProcessRunner.ConsoleEncoding.GetString(accented) == accentedText)
            Assert.Contains("ação", ScheduledTaskExecutor.DecodeXml(accented));
        else
            Assert.Contains("o</Description>", ScheduledTaskExecutor.DecodeXml(accented));
    }

    [Fact]
    public async Task Scheduled_task_apply_and_restore_preserves_accented_xml()
    {
        using var data = new IsolatedDataRoot();
        var taskName = "LunyxTeste" + Guid.NewGuid().ToString("N")[..8];
        var taskPath = @"\" + taskName;
        var sourcePath = Path.Combine(Path.GetTempPath(), taskName + ".xml");
        var sid = System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value;
        var xml = $@"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.2"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <RegistrationInfo><Description>Teste de acentuação: ção, ã, é</Description></RegistrationInfo>
  <Triggers />
  <Principals><Principal id=""Author""><UserId>{sid}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>
  <Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><Enabled>true</Enabled></Settings>
  <Actions Context=""Author""><Exec><Command>cmd.exe</Command><Arguments>/c exit 0</Arguments></Exec></Actions>
</Task>";
        try
        {
            await File.WriteAllTextAsync(sourcePath, xml, Encoding.Unicode);
            var created = await ProcessRunner.RunAsync("schtasks.exe",
                new[] { "/create", "/tn", taskPath, "/xml", sourcePath, "/f" });
            Assert.True(created.Success, created.Error + created.Output);

            var tweak = new TweakDefinition("privacy.task.teste", "Teste de tarefa",
                PrivacyCatalog.Category, "", ChangeKind.ScheduledTask, ChangeScope.Permanent,
                ChangeReversibility.Reversible, new ScheduledTaskTweakPayload(taskPath, false));
            var executor = new ScheduledTaskExecutor();
            var entry = await executor.ApplyAsync(tweak, "sessao-teste");
            Assert.Equal(ChangeStatus.Verified, entry.State);

            await executor.RestoreFromBackupAsync(entry);

            var restored = await ProcessRunner.RunBytesAsync("schtasks.exe",
                new[] { "/query", "/tn", taskPath, "/xml", "ONE" });
            var restoredXml = ScheduledTaskExecutor.DecodeXml(restored.Output);
            // O schtasks converte para a página OEM do sistema: em en-US (437) o ã
            // já se perde na origem; o ç sobrevive e é o que o roundtrip garante aqui.
            Assert.Contains("ç", restoredXml);
            Assert.True(ScheduledTaskExecutor.IsEnabledFromXml(restoredXml));
        }
        finally
        {
            await ProcessRunner.RunAsync("schtasks.exe", new[] { "/delete", "/tn", taskPath, "/f" });
            try { File.Delete(sourcePath); } catch { }
        }
    }

    [Fact]
    public async Task Service_preview_reads_a_real_service_without_changing_it()
    {
        var tweak = new TweakDefinition("t", "Teste", "Teste", "", ChangeKind.ServiceStartup,
            ChangeScope.Permanent, ChangeReversibility.Reversible,
            new ServiceTweakPayload("Dnscache", ServiceStartMode.Disabled));

        var preview = await new ServiceStartupExecutor().PreviewAsync(tweak);

        Assert.Contains("start=", preview.Current);
        Assert.Equal("start=DISABLED;delayed=False", preview.Desired);
    }

    [Fact]
    public async Task Service_backup_roundtrip_is_verifiable()
    {
        using var data = new IsolatedDataRoot();
        var state = new ServiceState("Dnscache", "AUTO_START", false, true);

        var directory = await BackupService.CreateServiceBackupAsync(Guid.NewGuid(), state);
        await BackupService.VerifyAsync(directory);

        var read = await JsonFile.ReadAsync<ServiceState>(Path.Combine(directory, "service.json"));
        Assert.Equal(state, read);
    }
}
