using Lunyx.App;
using Xunit.Abstractions;

namespace Lunyx.Tests;

public class DiagnosticsTests
{
    private readonly ITestOutputHelper _output;

    public DiagnosticsTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public void DisplayAudit_reads_real_modes_consistently()
    {
        var displays = DisplayAuditService.Audit();
        _output.WriteLine($"{displays.Count} display(s) ativo(s)");
        foreach (var display in displays) _output.WriteLine(display.Detail);

        Assert.All(displays, display =>
        {
            Assert.True(display.CurrentHz > 0, "Modo atual sem taxa de atualização.");
            Assert.True(display.MaxHz >= display.CurrentHz, "Máxima do painel abaixo da taxa atual.");
            Assert.True(display.Width > 0 && display.Height > 0, "Resolução atual inválida.");
        });
    }

    [Fact]
    public void DisplayAudit_warns_when_refresh_is_below_panel_max()
    {
        var display = new DisplayAudit(
            @"\\.\DISPLAY1", "Monitor 144 Hz", 1920, 1080, 60, 144, 144, 1920, 1080);

        var warning = Assert.Single(DisplayAuditService.BuildWarnings(new[] { display }));

        Assert.True(display.BelowMaxRefresh);
        Assert.Contains("144 Hz", warning);
        Assert.Contains("60 Hz", warning);
    }

    [Fact]
    public void DisplayAudit_does_not_warn_when_current_mode_is_max()
    {
        var display = new DisplayAudit(
            @"\\.\DISPLAY1", "Monitor", 2560, 1440, 144, 144, 144, 2560, 1440);

        Assert.Empty(DisplayAuditService.BuildWarnings(new[] { display }));
    }

    [Fact]
    public void HardwareAudit_parses_dual_channel_xmp_and_hdd()
    {
        const string json = """
            {"modules":[
              {"locator":"DIMM_A1","bank":"BANK 0","capacity":17179869184,"speed":3600,"configured":2133},
              {"locator":"DIMM_B1","bank":"BANK 2","capacity":17179869184,"speed":3600,"configured":2133}
            ],"slots":4,"diskModel":"ST1000DM010","diskMedia":"HDD"}
            """;

        var audit = HardwareAuditService.Parse(json);
        var warnings = string.Join("\n", audit.Warnings);

        Assert.Equal(2, audit.Modules.Count);
        Assert.Equal(32, audit.TotalGb);
        Assert.Contains("dual-channel", audit.MemorySummary);
        Assert.Contains("XMP/EXPO", audit.MemorySummary);
        Assert.Contains("XMP/EXPO", warnings);
        Assert.Contains("HDD", warnings);
    }

    [Fact]
    public void HardwareAudit_warns_about_single_module_and_low_ram()
    {
        const string json = """
            {"modules":{"locator":"DIMM_A1","bank":"BANK 0","capacity":8589934592,"speed":3200,"configured":3200},
             "slots":2,"diskModel":"","diskMedia":""}
            """;

        var audit = HardwareAuditService.Parse(json);
        var warnings = string.Join("\n", audit.Warnings);

        Assert.Contains("single-channel", audit.MemorySummary);
        Assert.Contains("Apenas 8 GB", warnings);
        Assert.Contains("single-channel", warnings);
    }

    [Fact]
    public void AnalysisInsights_surfaces_display_and_hardware_evidence()
    {
        var snapshot = new SystemSnapshot
        {
            WindowsName = "Windows",
            WindowsVersion = "11",
            Build = "26100",
            CpuName = "CPU de teste",
            GpuName = "GPU de teste",
            TotalRamGb = 32,
            AvailableRamGb = 20,
            DriveTotalGb = 1000,
            DriveFreeGb = 500,
            PowerPlan = "Alto desempenho",
            Displays = new[]
            {
                new DisplayAudit("d", "Monitor", 1920, 1080, 60, 144, 144, 1920, 1080)
            },
            Hardware = HardwareAuditService.Parse("""
                {"modules":[{"locator":"DIMM_A1","bank":"BANK 0","capacity":17179869184,"speed":3600,"configured":3600}],
                 "slots":2,"diskModel":"","diskMedia":""}
                """)
        };

        var text = string.Join("\n", AnalysisInsights.Build(snapshot));

        Assert.Contains("Monitor:", text);
        Assert.Contains("144 Hz", text);
        Assert.Contains("single-channel", text);
    }

    [Fact]
    public async Task SystemInspector_capture_reads_real_hardware_without_throwing()
    {
        using var data = new IsolatedDataRoot();

        var snapshot = await SystemInspector.CaptureAsync();

        Assert.True(snapshot.TotalRamGb > 0);
        Assert.Contains("Memória:", snapshot.Summary);
        Assert.NotNull(snapshot.Hardware);
    }

    [Fact]
    public void Benchmark_flags_fps_at_a_common_refresh_cap()
    {
        var comparison = new BenchmarkComparison(
            DateTimeOffset.Now,
            new BenchmarkResult(900, 143.8, 120, 90, 7, 8, 1),
            new BenchmarkResult(900, 144.1, 121, 91, 7, 8, 1),
            "ok", 3);

        Assert.Contains("144 Hz", comparison.FrameCapHint!);
        Assert.Contains("144 Hz", comparison.Summary);

        var uncapped = comparison with
        {
            Baseline = comparison.Baseline with { AverageFps = 97.3 },
            WithSession = comparison.WithSession with { AverageFps = 98.1 }
        };
        Assert.Null(uncapped.FrameCapHint);
    }
}
