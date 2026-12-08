using System.IO;
using Lunyx.App;

namespace Lunyx.Tests;

public class UxPlanTests
{
    [Fact]
    public void AnalysisInsights_warns_about_disk_startup_and_windows10_end_of_support()
    {
        var snapshot = new SystemSnapshot
        {
            WindowsName = "Windows",
            WindowsVersion = "10 Pro 22H2",
            Build = "19045",
            CpuName = "CPU de teste",
            GpuName = "GPU de teste",
            IsWindows10EndOfSupport = true,
            DriveTotalGb = 500,
            DriveFreeGb = 50,
            StartupEntryCount = 14,
            CpuLoadPercent = 20,
            TotalRamGb = 32,
            AvailableRamGb = 16,
            PowerPlan = "Alto desempenho"
        };

        var lines = AnalysisInsights.Build(snapshot);
        var text = string.Join("\n", lines);

        Assert.StartsWith("Seu PC: Windows", lines[0]);
        Assert.Contains("fora do suporte padrão", text);
        Assert.Contains("Pouco espaço livre no disco do sistema", text);
        Assert.Contains("Muitos programas abrem junto com o Windows (14)", text);
        Assert.DoesNotContain("Nenhum alerta grave", text);
    }

    [Fact]
    public void AnalysisInsights_clean_snapshot_reports_no_serious_alert()
    {
        var snapshot = new SystemSnapshot
        {
            WindowsName = "Windows",
            WindowsVersion = "11 Pro 23H2",
            Build = "22631",
            CpuName = "CPU de teste",
            GpuName = "GPU de teste",
            IsWindows10EndOfSupport = false,
            DriveTotalGb = 500,
            DriveFreeGb = 250,
            StartupEntryCount = 3,
            CpuLoadPercent = 20,
            TotalRamGb = 32,
            AvailableRamGb = 16,
            PowerPlan = "Alto desempenho"
        };

        var lines = AnalysisInsights.Build(snapshot);

        Assert.Contains(lines, line => line.Contains("Nenhum alerta grave"));
    }

    [Fact]
    public void Riot_installs_parsing_derives_shipping_from_valorant_exe()
    {
        var paths = GameDiscoveryService.ParseRiotClientInstalls(
            """{"valorant.live":"C:/Riot Games/VALORANT/live/VALORANT.exe","rc_default":"C:/Riot Games/Riot Client/RiotClient.exe"}""");

        var path = Assert.Single(paths);
        Assert.EndsWith("VALORANT-Win64-Shipping.exe", path);
        Assert.Contains(@"\live\ShooterGame\Binaries\Win64\", path);
    }

    [Fact]
    public void Riot_discovery_keeps_only_existing_shipping_candidates()
    {
        var directory = Path.Combine(Path.GetTempPath(), "lunyx-riot-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var existing = Path.Combine(directory, "VALORANT-Win64-Shipping.exe");
            File.WriteAllBytes(existing, new byte[] { 1 });
            var missing = Path.Combine(directory, "nao-existe.exe");

            var games = GameDiscoveryService.DiscoverRiot(new[] { existing, missing });

            var game = Assert.Single(games);
            Assert.Equal("Valorant", game.Name);
            Assert.Equal(existing, game.ExecutablePath);
            Assert.Equal("Riot", game.Source);
        }
        finally
        {
            try { Directory.Delete(directory, true); } catch { }
        }
    }

    [Fact]
    public void HistoryItem_hides_target_from_meta_and_shows_it_in_details()
    {
        var item = new HistoryItem(new ChangeEntry
        {
            Action = "Teste",
            Target = @"HKCU\Software\Teste",
            Details = "detalhe do ajuste"
        });

        Assert.DoesNotContain("HKCU", item.Meta);
        Assert.Contains("HKCU", item.Details);
        Assert.Contains(@"Destino: HKCU\Software\Teste", item.Details);
    }

    [Fact]
    public async Task PowerPlan_preview_omits_guid_and_parentheses()
    {
        var tweak = TweakCatalog.SessionTweaks.First(t => t.Id == "session.power.ultimate");

        var preview = await new PowerPlanExecutor().PreviewAsync(tweak);

        const string guidPattern =
            @"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}";
        Assert.DoesNotContain("(", preview.Current);
        Assert.DoesNotContain("(", preview.Desired);
        Assert.DoesNotMatch(guidPattern, preview.Current);
        Assert.DoesNotMatch(guidPattern, preview.Desired);
    }
}
