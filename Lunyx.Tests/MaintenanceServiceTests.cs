using Lunyx.App;

namespace Lunyx.Tests;

public class MaintenanceServiceTests
{
    [Fact]
    public async Task Maintenance_scan_covers_all_actions()
    {
        var scans = await new SystemMaintenanceService().ScanAllAsync();

        Assert.Equal(5, scans.Count);
        Assert.Equal(5, scans.Select(scan => scan.Id).Distinct().Count());
        Assert.All(scans, scan => Assert.False(string.IsNullOrWhiteSpace(scan.Name)));
        Assert.Contains(scans, scan => scan.Id == "recycle-bin");
        Assert.Contains(scans, scan => scan.Id == "hibernation");
        Assert.Contains(scans, scan => scan.Id == "reserved-storage");
        Assert.Contains(scans, scan => scan.Id == "dism-cleanup");
        Assert.Contains(scans, scan => scan.Id == "windows-old");
    }

    [Fact]
    public void Maintenance_argument_builders_are_exact()
    {
        Assert.Equal(new[] { "/h", "off" }, HibernationAction.BuildArguments(false));
        Assert.Equal(new[] { "/h", "on" }, HibernationAction.BuildArguments(true));

        Assert.Equal(new[] { "/online", "/set-reservedstoragestate", "/state:disabled" },
            ReservedStorageAction.BuildArguments(false));
        Assert.Equal(new[] { "/online", "/set-reservedstoragestate", "/state:enabled" },
            ReservedStorageAction.BuildArguments(true));

        Assert.Equal(new[] { "/online", "/cleanup-image", "/startcomponentcleanup" },
            DismCleanupAction.BuildArguments(false));
        Assert.Equal(new[] { "/online", "/cleanup-image", "/startcomponentcleanup", "/resetbase" },
            DismCleanupAction.BuildArguments(true));
    }

    [Fact]
    public async Task Hibernation_scan_reports_a_known_state()
    {
        var scan = await new HibernationAction().ScanAsync();

        Assert.Equal("hibernation", scan.Id);
        Assert.True(scan.State.StartsWith("Ativada") || scan.State.StartsWith("Desativada"), scan.State);
    }
}
