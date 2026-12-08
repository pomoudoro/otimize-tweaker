using System.IO;
using Lunyx.App;
using Microsoft.Win32;

namespace Lunyx.Tests;

public class SystemTweaksTests
{
    [Fact]
    public async Task Benchmark_csv_parses_metrics_and_filters_process()
    {
        var csv = Path.Combine(Path.GetTempPath(), "lunyx-bench-" + Guid.NewGuid().ToString("N") + ".csv");
        var lines = new List<string> { "Application,ProcessID,msBetweenPresents,TimeInSeconds" };
        for (var i = 0; i < 100; i++) lines.Add($"game.exe,42,10.0,{i * 0.01:F2}");
        lines.Add("game.exe,42,100.0,1.01");
        lines.Add("other.exe,43,5.0,1.02");
        await File.WriteAllLinesAsync(csv, lines);
        try
        {
            var result = BenchmarkService.ParseCsv(csv, "game.exe");

            Assert.Equal(101, result.Frames);
            Assert.Equal(1000d / ((100 * 10 + 100) / 101d), result.AverageFps, 3);
            Assert.Equal(1000d / 55d, result.OnePercentLowFps, 3);
            Assert.Equal(10d, result.PointOnePercentLowFps, 3);
        }
        finally
        {
            File.Delete(csv);
        }
    }

    [Fact]
    public async Task Benchmark_records_roundtrip()
    {
        using var data = new IsolatedDataRoot();
        var result = new BenchmarkResult(100, 60, 40, 30, 16.6, 25, 2.5);

        await BenchmarkService.AddRecordAsync(result, "game.exe");
        var records = await BenchmarkService.ListRecordsAsync();

        Assert.Single(records);
        Assert.Equal("game.exe", records[0].Process);
        Assert.Equal(60, records[0].Result.AverageFps);
    }

    [Fact]
    public void Find_presentmon_prefers_existing_candidate()
    {
        var exe = Path.Combine(Path.GetTempPath(), "pm-" + Guid.NewGuid().ToString("N") + ".exe");
        File.WriteAllText(exe, "");
        try
        {
            Assert.Equal(exe, BenchmarkService.FindPresentMon(exe));
        }
        finally
        {
            File.Delete(exe);
        }
    }

    [Fact]
    public async Task Remove_payload_deletes_value_and_restore_brings_it_back()
    {
        using var data = new IsolatedDataRoot();
        using var sandbox = new SandboxKey();
        using (var key = Registry.CurrentUser.CreateSubKey(sandbox.Path))
            key.SetValue("app", "cmd.exe", RegistryValueKind.String);

        var tweak = new TweakDefinition("t", "Remover", "Teste", "", ChangeKind.RegistryValue,
            ChangeScope.Permanent, ChangeReversibility.Reversible,
            new RegistryTweakPayload("HKCU", sandbox.Path, "app", RegistryValueKind.String, "", Remove: true));

        var entry = await new RegistryValueExecutor().ApplyAsync(tweak, "");
        Assert.Equal(ChangeStatus.Verified, entry.State);
        using (var key = Registry.CurrentUser.OpenSubKey(sandbox.Path))
            Assert.Null(key!.GetValue("app"));

        await ChangeLedger.AddAsync(entry);
        var result = await new RestoreService().RestoreAsync(entry.Id);

        Assert.True(result.Success);
        using var check = Registry.CurrentUser.OpenSubKey(sandbox.Path);
        Assert.Equal("cmd.exe", check!.GetValue("app"));
    }

    [Fact]
    public void Visual_effects_catalog_is_hkcu_and_complete()
    {
        var tweaks = VisualEffectsService.BuildPerformanceTweaks();

        Assert.Equal(7, tweaks.Count);
        Assert.All(tweaks, tweak =>
        {
            var payload = Assert.IsType<RegistryTweakPayload>(tweak.Payload);
            Assert.Equal("HKCU", payload.Hive);
            Assert.Equal(VisualEffectsService.Category, tweak.Category);
        });
    }

    [Fact]
    public void Graphics_hags_tweaks_use_expected_values()
    {
        Assert.True(GraphicsService.ReadHags() is null or >= 0);
        Assert.Equal(2, ((RegistryTweakPayload)GraphicsService.BuildHagsTweak(true).Payload).Data);
        Assert.Equal(1, ((RegistryTweakPayload)GraphicsService.BuildHagsTweak(false).Payload).Data);
    }

    [Fact]
    public void Startup_entries_read_and_disable_tweak_is_a_removal()
    {
        var entries = StartupService.ReadRunEntries();
        Assert.All(entries, entry => Assert.False(string.IsNullOrWhiteSpace(entry.Name)));

        var tweak = StartupService.BuildDisableTweak(
            new StartupEntry("x", "cmd", "HKCU", @"Software\Test", false));
        var payload = Assert.IsType<RegistryTweakPayload>(tweak.Payload);
        Assert.True(payload.Remove);
        Assert.Equal("HKCU", payload.Hive);
        Assert.Equal("x", payload.ValueName);
    }
}
