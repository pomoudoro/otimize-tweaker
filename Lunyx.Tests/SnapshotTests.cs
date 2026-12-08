using Lunyx.App;

namespace Lunyx.Tests;

public class SnapshotTests
{
    [Fact]
    public async Task Capture_includes_power_plan_and_session_registry_values()
    {
        using var data = new IsolatedDataRoot();

        var snapshot = await SystemStateSnapshotService.CaptureAsync();

        Assert.Contains(snapshot.Items, item => item.Key == "os.build");
        Assert.Contains(snapshot.Items, item => item.Key == "power.scheme");
        Assert.Contains(snapshot.Items, item => item.Key == "reboot.pending");
        Assert.Contains(snapshot.Items, item => item.Key.StartsWith("reg.session."));
    }

    [Fact]
    public void Diff_detects_changed_removed_and_new_items()
    {
        var before = new SystemStateSnapshot(DateTimeOffset.Now, new[]
        {
            new TrackedState("a", "A", "1"),
            new TrackedState("b", "B", "2"),
            new TrackedState("c", "C", "3")
        });
        var after = new SystemStateSnapshot(DateTimeOffset.Now, new[]
        {
            new TrackedState("a", "A", "1"),
            new TrackedState("b", "B", "mudou"),
            new TrackedState("d", "D", "novo")
        });

        var diff = SystemStateSnapshotService.Diff(before, after);

        Assert.Contains(diff, line => line.Contains("B: 2 → mudou"));
        Assert.Contains(diff, line => line.Contains("C: removido"));
        Assert.Contains(diff, line => line.Contains("D: novo"));
        Assert.DoesNotContain(diff, line => line.StartsWith("A:"));
    }

    [Fact]
    public async Task Save_list_and_retention_roundtrip()
    {
        using var data = new IsolatedDataRoot();

        for (var i = 0; i < 22; i++)
        {
            var snapshot = new SystemStateSnapshot(DateTimeOffset.Now.AddMilliseconds(i),
                new[] { new TrackedState("x", "X", i.ToString()) });
            await SystemStateSnapshotService.SaveAsync(snapshot);
        }

        var list = await SystemStateSnapshotService.ListAsync();

        Assert.Equal(20, list.Count);
        Assert.Equal("21", list[0].Snapshot.Items[0].Value);
    }
}
