using System.IO;
using Lunyx.App;
using Microsoft.Win32;

namespace Lunyx.Tests;

public class FeatureTests
{
    private static TweakDefinition RegistryTweak(string keyPath, string valueName,
        RegistryValueKind kind, object data) =>
        new("test." + valueName, "Teste " + valueName, "Teste", "descrição de teste",
            ChangeKind.RegistryValue, ChangeScope.TemporarySession, ChangeReversibility.Reversible,
            new RegistryTweakPayload("HKCU", keyPath, valueName, kind, data));

    [Fact]
    public async Task Registry_preview_shows_current_and_desired_without_writing()
    {
        using var data = new IsolatedDataRoot();
        using var sandbox = new SandboxKey();
        using (var key = Registry.CurrentUser.CreateSubKey(sandbox.Path))
            key.SetValue("cor", "azul", RegistryValueKind.String);

        var preview = await new RegistryValueExecutor().PreviewAsync(
            RegistryTweak(sandbox.Path, "cor", RegistryValueKind.String, "verde"));

        Assert.Contains("azul", preview.Current);
        Assert.Contains("verde", preview.Desired);
        Assert.False(preview.AlreadyMatches);

        using var check = Registry.CurrentUser.OpenSubKey(sandbox.Path);
        Assert.Equal("azul", check!.GetValue("cor"));
    }

    [Fact]
    public async Task History_check_reports_registered_state_and_detects_external_change()
    {
        using var data = new IsolatedDataRoot();
        using var sandbox = new SandboxKey();

        var entry = await new RegistryValueExecutor().ApplyAsync(
            RegistryTweak(sandbox.Path, "flag", RegistryValueKind.DWord, 1), "sessao-teste");
        await ChangeLedger.AddAsync(entry);

        var ok = await new HistoryVerificationService().CheckAsync();
        Assert.Single(ok.Items);
        Assert.True(ok.AllOk);

        using (var key = Registry.CurrentUser.OpenSubKey(sandbox.Path, writable: true))
            key!.SetValue("flag", 99, RegistryValueKind.DWord);

        var drift = await new HistoryVerificationService().CheckAsync();
        Assert.False(drift.AllOk);
        Assert.Equal(1, drift.ChangedCount);
    }

    [Fact]
    public void Cleanup_locations_are_absolute_and_distinct()
    {
        var locations = CleanupService.GetLocations();
        var paths = locations.SelectMany(location => location.Paths).ToArray();

        Assert.NotEmpty(locations);
        Assert.All(paths, path => Assert.True(Path.IsPathFullyQualified(path), path));
        Assert.Equal(paths.Length, paths.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Contains(locations, location => location.Label.Contains("Delivery Optimization"));
    }

    [Fact]
    public void Cleanup_defaults_are_safe()
    {
        var locations = CleanupService.GetLocations();

        Assert.All(locations.Where(location => location.Risk == CleanupRisk.Safe),
            location => Assert.True(location.SelectedByDefault, location.Label));
        Assert.All(locations.Where(location => location.Risk != CleanupRisk.Safe),
            location => Assert.False(location.SelectedByDefault, location.Label));
        Assert.DoesNotContain(locations.SelectMany(location => location.Paths),
            path => path.Contains(Path.Combine("Microsoft", "Windows", "Fonts"), StringComparison.OrdinalIgnoreCase));
        Assert.Contains(locations, location => location.Label == "Prefetch" && location.Risk == CleanupRisk.Advanced);
    }

    [Fact]
    public async Task Cleanup_handles_a_category_with_multiple_paths()
    {
        using var data = new IsolatedDataRoot();
        var rootA = Path.Combine(Path.GetTempPath(), "lunyx-multi-a-" + Guid.NewGuid().ToString("N"));
        var rootB = Path.Combine(Path.GetTempPath(), "lunyx-multi-b-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(rootA);
        Directory.CreateDirectory(rootB);
        try
        {
            var fileA = Path.Combine(rootA, "a.tmp");
            var fileB = Path.Combine(rootB, "b.tmp");
            await File.WriteAllTextAsync(fileA, "a");
            await File.WriteAllTextAsync(fileB, "b");
            File.SetLastWriteTime(fileA, DateTime.Now.AddDays(-2));
            File.SetLastWriteTime(fileB, DateTime.Now.AddDays(-2));

            var scan = await CleanupService.ScanAsync(
                new[] { new CleanupLocation("Multi", new[] { rootA, rootB }) });
            Assert.Equal(2, scan.Categories[0].FileCount);

            var result = await CleanupService.CleanAsync(scan, new[] { "Multi" });
            Assert.Equal(2, result.DeletedFiles);
            Assert.False(File.Exists(fileA));
            Assert.False(File.Exists(fileB));
        }
        finally
        {
            try { Directory.Delete(rootA, true); } catch { }
            try { Directory.Delete(rootB, true); } catch { }
        }
    }

    [Fact]
    public async Task Duplicate_scan_quarantine_restore_and_purge()
    {
        using var data = new IsolatedDataRoot();
        var root = Path.Combine(Path.GetTempPath(), "lunyx-dup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var a = Path.Combine(root, "a.txt");
            var b = Path.Combine(root, "b.txt");
            var c = Path.Combine(root, "c.txt");
            var d = Path.Combine(root, "sub", "d.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(d)!);
            await File.WriteAllTextAsync(a, "mesmo conteudo");
            await File.WriteAllTextAsync(b, "mesmo conteudo");
            await File.WriteAllTextAsync(c, "outro conteudo!");
            await File.WriteAllTextAsync(d, "mesmo conteudo");
            File.SetLastWriteTimeUtc(a, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            File.SetLastWriteTimeUtc(b, new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc));
            File.SetLastWriteTimeUtc(d, new DateTime(2026, 1, 3, 0, 0, 0, DateTimeKind.Utc));

            var scan = await DuplicateService.ScanAsync(root);
            Assert.Single(scan.Groups);
            Assert.Equal(a, scan.Groups[0].Keep);
            Assert.Equal(2, scan.DuplicateCount);

            var batch = await DuplicateService.QuarantineAsync(scan, root);
            Assert.Equal(2, batch.Manifest.Items.Count);
            Assert.True(File.Exists(a));
            Assert.False(File.Exists(b));
            Assert.False(File.Exists(d));
            Assert.True(File.Exists(c));

            var batches = await DuplicateService.ListBatchesAsync();
            Assert.Single(batches);
            var restored = await DuplicateService.RestoreAsync(batches[0]);
            Assert.Equal(2, restored);
            Assert.True(File.Exists(b));
            Assert.True(File.Exists(d));

            var scanAgain = await DuplicateService.ScanAsync(root);
            var secondBatch = await DuplicateService.QuarantineAsync(scanAgain, root);
            await DuplicateService.PurgeAsync(secondBatch);
            Assert.False(Directory.Exists(secondBatch.Directory));
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }

    [Fact]
    public async Task Cleanup_scan_and_clean_respect_selection_and_age()
    {
        using var data = new IsolatedDataRoot();
        var root = Path.Combine(Path.GetTempPath(), "lunyx-clean-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var oldFile = Path.Combine(root, "old.tmp");
            var newFile = Path.Combine(root, "new.tmp");
            await File.WriteAllTextAsync(oldFile, "velho");
            await File.WriteAllTextAsync(newFile, "novo");
            File.SetLastWriteTime(oldFile, DateTime.Now.AddDays(-2));

            var locations = new[] { new CleanupLocation("Teste", root) };
            var scan = await CleanupService.ScanAsync(locations);
            Assert.Single(scan.Categories);
            Assert.Equal(1, scan.Categories[0].FileCount);

            var nothing = await CleanupService.CleanAsync(scan, Array.Empty<string>());
            Assert.Equal(0, nothing.DeletedFiles);
            Assert.True(File.Exists(oldFile));

            var result = await CleanupService.CleanAsync(scan, new[] { "Teste" });
            Assert.Equal(1, result.DeletedFiles);
            Assert.False(File.Exists(oldFile));
            Assert.True(File.Exists(newFile));
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }

    [Fact]
    public async Task Cleanup_only_deletes_files_listed_in_the_scan()
    {
        using var data = new IsolatedDataRoot();
        var root = Path.Combine(Path.GetTempPath(), "lunyx-freeze-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var scanned = Path.Combine(root, "scanned.tmp");
            await File.WriteAllTextAsync(scanned, "a");
            File.SetLastWriteTime(scanned, DateTime.Now.AddDays(-2));

            var scan = await CleanupService.ScanAsync(new[] { new CleanupLocation("Teste", root) });
            Assert.Equal(1, scan.Categories[0].FileCount);

            var late = Path.Combine(root, "late.tmp");
            await File.WriteAllTextAsync(late, "b");
            File.SetLastWriteTime(late, DateTime.Now.AddDays(-2));

            var result = await CleanupService.CleanAsync(scan, new[] { "Teste" });

            Assert.Equal(1, result.DeletedFiles);
            Assert.False(File.Exists(scanned));
            Assert.True(File.Exists(late));
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }

    [Fact]
    public async Task Quarantine_skips_files_changed_after_scan()
    {
        using var data = new IsolatedDataRoot();
        var root = Path.Combine(Path.GetTempPath(), "lunyx-dup-changed-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var keep = Path.Combine(root, "a.txt");
            var changed = Path.Combine(root, "b.txt");
            await File.WriteAllTextAsync(keep, "mesmo conteudo");
            await File.WriteAllTextAsync(changed, "mesmo conteudo");
            File.SetLastWriteTimeUtc(keep, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            File.SetLastWriteTimeUtc(changed, new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc));

            var scan = await DuplicateService.ScanAsync(root);
            Assert.Single(scan.Groups);

            await File.WriteAllTextAsync(changed, "mudou depois da analise");

            var batch = await DuplicateService.QuarantineAsync(scan, root);

            Assert.Empty(batch.Manifest.Items);
            Assert.True(File.Exists(keep));
            Assert.True(File.Exists(changed));
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }

    [Fact]
    public void Benchmark_filter_matches_exact_process_name()
    {
        var path = Path.Combine(Path.GetTempPath(), "lunyx-bench-test-" + Guid.NewGuid().ToString("N") + ".csv");
        try
        {
            var lines = new List<string> { "Application,msBetweenPresents" };
            for (var index = 0; index < 10; index++) lines.Add($"game.exe,{10 + index}");
            for (var index = 0; index < 10; index++) lines.Add($"game2.exe,{50 + index}");
            File.WriteAllLines(path, lines);

            var result = BenchmarkService.ParseCsv(path, "game");

            Assert.Equal(10, result.Frames);
        }
        finally
        {
            try { File.Delete(path); } catch { }
        }
    }

    [Fact]
    public async Task Session_with_only_unbacked_failures_does_not_leave_journal()
    {
        using var data = new IsolatedDataRoot();
        var executor = new FakeExecutor { FailApply = true };
        var service = new GamingSessionService(
            new Dictionary<ChangeKind, IChangeExecutor> { [executor.Kind] = executor });
        var tweak = new TweakDefinition("a", "Fake a", "Teste", "", ChangeKind.Informational,
            ChangeScope.TemporarySession, ChangeReversibility.Reversible, new object());

        var result = await service.StartAsync(new[] { tweak });

        Assert.False(result.Success);
        Assert.Null(await GamingSessionService.ReadJournalAsync());
    }
}
