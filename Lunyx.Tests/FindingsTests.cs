using Lunyx.App;

namespace Lunyx.Tests;

public class FindingsTests
{
    private static SystemSnapshot Snapshot(
        IReadOnlyList<DisplayAudit>? displays = null,
        HardwareAudit? hardware = null,
        double driveTotal = 0,
        double driveFree = 0,
        int startupEntries = 0,
        string powerPlan = "Não identificado",
        double cpuLoad = 0,
        bool windows10Eos = false) =>
        new()
        {
            WindowsName = "Windows 11 Pro",
            WindowsVersion = "24H2",
            Build = "26100",
            CpuName = "CPU",
            GpuName = "GPU",
            TotalRamGb = 32,
            AvailableRamGb = 20,
            SystemDrive = "C:",
            DriveTotalGb = driveTotal,
            DriveFreeGb = driveFree,
            StartupEntryCount = startupEntries,
            PowerPlan = powerPlan,
            CpuLoadPercent = cpuLoad,
            IsWindows10EndOfSupport = windows10Eos,
            Displays = displays ?? Array.Empty<DisplayAudit>(),
            Hardware = hardware ?? HardwareAudit.Empty
        };

    private static DisplayAudit Display(int currentHz, int maxHz) =>
        new(@"\\.\DISPLAY1", "Monitor 144 Hz", 1920, 1080, currentHz, maxHz, maxHz, 1920, 1080);

    private static HardwareAudit Modules(params MemoryModule[] modules) =>
        new(modules, 4, new DiskAuditInfo("C:", "SSD Model", "SSD"));

    [Fact]
    public void Monitor_below_max_refresh_is_the_first_finding()
    {
        var findings = FindingBuilder.Build(Snapshot(
            displays: new[] { Display(currentHz: 60, maxHz: 144) },
            startupEntries: 30,
            powerPlan: "Equilibrado"));

        var first = findings[0];

        Assert.Equal("display.refresh.\\\\.\\DISPLAY1", first.Id);
        Assert.Equal(FindingSeverity.Critical, first.Severity);
        Assert.Contains("60 Hz", first.Title);
        Assert.Equal(FindingSeverity.Critical, FindingBuilder.Top(findings)!.Severity);
    }

    [Fact]
    public void Critical_findings_come_before_warnings_and_info()
    {
        var findings = FindingBuilder.Build(Snapshot(
            displays: new[] { Display(currentHz: 60, maxHz: 144) },
            hardware: Modules(
                new MemoryModule("DIMM_A1", "BANK 0", 16, 3600, 2133),
                new MemoryModule("DIMM_B1", "BANK 1", 16, 3600, 2133)),
            startupEntries: 12));

        var severities = findings.Select(finding => finding.Severity).ToArray();

        Assert.Equal(FindingSeverity.Critical, severities[0]);
        Assert.True(severities.SequenceEqual(severities.OrderBy(severity => severity)));
        Assert.Contains(findings, finding => finding.Id == "ram.xmp");
    }

    [Fact]
    public void Disk_below_ten_percent_is_critical_and_low_space_links_to_cleanup()
    {
        var findings = FindingBuilder.Build(Snapshot(driveTotal: 1000, driveFree: 80));

        var disk = Assert.Single(findings, finding => finding.Id == "disk.free");

        Assert.Equal(FindingSeverity.Critical, disk.Severity);
        Assert.Equal(FindingActionKind.OpenCleanup, disk.Action);
    }

    [Fact]
    public void Single_channel_outranks_xmp_with_the_same_severity()
    {
        var findings = FindingBuilder.Build(Snapshot(hardware: Modules(
            new MemoryModule("DIMM_A1", "BANK 0", 16, 3600, 2133))));

        var ids = findings.Select(finding => finding.Id).ToArray();
        var single = Array.IndexOf(ids, "ram.single-channel");
        var xmp = Array.IndexOf(ids, "ram.xmp");

        Assert.True(single >= 0 && xmp >= 0);
        Assert.True(single < xmp, "single-channel deveria vir antes do XMP por impacto.");
    }

    [Fact]
    public void Windows_10_end_of_support_is_critical()
    {
        var findings = FindingBuilder.Build(Snapshot(windows10Eos: true));

        var finding = Assert.Single(findings, item => item.Id == "windows.eos");

        Assert.Equal(FindingSeverity.Critical, finding.Severity);
    }

    [Fact]
    public void Healthy_snapshot_returns_a_single_all_clear_finding()
    {
        var findings = FindingBuilder.Build(Snapshot(
            displays: new[] { Display(currentHz: 144, maxHz: 144) },
            hardware: Modules(
                new MemoryModule("DIMM_A1", "BANK 0", 16, 3200, 3200),
                new MemoryModule("DIMM_B1", "BANK 1", 16, 3200, 3200)),
            driveTotal: 1000,
            driveFree: 600,
            startupEntries: 4,
            powerPlan: "Alto desempenho"));

        var finding = Assert.Single(findings);

        Assert.Equal("all-clear", finding.Id);
        Assert.Equal(FindingSeverity.Info, finding.Severity);
    }

    [Fact]
    public void Top_is_null_without_findings()
    {
        Assert.Null(FindingBuilder.Top(Array.Empty<Finding>()));
    }
}
