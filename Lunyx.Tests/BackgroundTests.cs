using System.Diagnostics;
using Lunyx.App;

namespace Lunyx.Tests;

public class BackgroundTests
{
    [Fact]
    public void Catalog_matches_known_apps_and_ignores_voice_and_launchers()
    {
        Assert.Equal("Navegador", BackgroundAppAuditService.Match("chrome")!.Category);
        Assert.Equal("Sincronização", BackgroundAppAuditService.Match("OneDrive")!.Category);

        // Voz, música e launchers ficam de fora: suspender derrubaria o jogo ou a chamada.
        Assert.Null(BackgroundAppAuditService.Match("Discord"));
        Assert.Null(BackgroundAppAuditService.Match("Spotify"));
        Assert.Null(BackgroundAppAuditService.Match("steam"));
        Assert.Null(BackgroundAppAuditService.Match("explorer"));
    }

    [Fact]
    public void Catalog_has_no_duplicate_process_names()
    {
        var duplicates = BackgroundAppAuditService.Catalog
            .GroupBy(profile => profile.ProcessName, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToArray();

        Assert.Empty(duplicates);
    }

    [Fact]
    public async Task Suspension_executor_round_trips_a_real_process()
    {
        using var data = new IsolatedDataRoot();
        using var process = Process.Start(new ProcessStartInfo(
            "cmd.exe", "/c ping -n 120 127.0.0.1 > nul")
        {
            UseShellExecute = false,
            CreateNoWindow = true
        })!;

        try
        {
            var start = process.StartTime.ToUniversalTime();
            var tweak = new TweakDefinition(
                "test.suspend", "Suspender cmd", "Teste",
                "Processo de teste da suspensão.",
                ChangeKind.ProcessSuspension, ChangeScope.TemporarySession,
                ChangeReversibility.Reversible,
                new SuspendProcessTweakPayload(process.Id, process.ProcessName, start.Ticks));

            var executor = new ProcessSuspensionExecutor();
            var entry = await executor.ApplyAsync(tweak, "test-session");

            Assert.True(entry.State is ChangeStatus.Applied or ChangeStatus.Verified, entry.Error);
            Assert.False(string.IsNullOrWhiteSpace(entry.BackupPath));
            Assert.Equal("suspenso", await executor.ReadCurrentStateAsync(entry));

            await executor.RestoreFromBackupAsync(entry);

            Assert.Equal("em execução", await executor.ReadCurrentStateAsync(entry));
            Assert.False(process.HasExited);
        }
        finally
        {
            try
            {
                if (!process.HasExited) process.Kill(true);
            }
            catch { }
        }
    }
}
