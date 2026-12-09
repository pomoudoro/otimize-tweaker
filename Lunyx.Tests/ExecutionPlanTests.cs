using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using Lunyx.App;

namespace Lunyx.Tests;

public class ExecutionPlanTests
{
    [Fact]
    public void Session_presets_filter_by_intent()
    {
        var tweaks = TweakCatalog.BuildSessionTweaks();

        var competitive = SessionPresets.Filter(tweaks, SessionPreset.Competitive);
        Assert.Equal(tweaks.Count, competitive.Count);

        var balanced = SessionPresets.Filter(tweaks, SessionPreset.Balanced);
        Assert.DoesNotContain(balanced, tweak => tweak.Id == "session.power.ultimate");
        Assert.DoesNotContain(balanced, tweak => tweak.Id == "session.timer");
        Assert.Contains(balanced, tweak => tweak.Id == "session.gamedvr.enabled");

        var audio = SessionPresets.Filter(tweaks, SessionPreset.AudioProduction);
        Assert.DoesNotContain(audio, tweak => tweak.Id == "session.mmcss.responsiveness");
        Assert.DoesNotContain(audio, tweak => tweak.Id.StartsWith("session.mmcss.games.", StringComparison.Ordinal));
        Assert.DoesNotContain(audio, tweak => tweak.Id == "session.timer");
        Assert.Contains(audio, tweak => tweak.Id == "session.gamedvr.enabled");
    }

    [Fact]
    public void Catalog_tweaks_carry_evidence_tiers()
    {
        var byId = TweakCatalog.SessionTweaks.ToDictionary(tweak => tweak.Id);

        Assert.Equal(TweakEvidence.Proven, byId["session.gamedvr.enabled"].Evidence);
        Assert.Equal(TweakEvidence.Situational, byId["session.timer"].Evidence);
        Assert.Equal(TweakEvidence.Situational, byId["session.power.ultimate"].Evidence);
        Assert.Equal(TweakEvidence.PlaceboLikely, byId["session.mmcss.throttling"].Evidence);
        Assert.Equal(TweakEvidence.PlaceboLikely, byId["session.mmcss.games.sfio"].Evidence);
        Assert.Equal(TweakEvidence.LowImpact, byId["session.mmcss.games.priority"].Evidence);

        Assert.Equal("COMPROVADO", TweakEvidenceInfo.Label(TweakEvidence.Proven));
        Assert.Equal("EVIDÊNCIA FRACA", TweakEvidenceInfo.Label(TweakEvidence.PlaceboLikely));

        foreach (var tweak in TweakCatalog.BuildSessionTweaks()
                     .Where(tweak => tweak.Id.StartsWith("session.net.", StringComparison.Ordinal)))
            Assert.Equal(TweakEvidence.Situational, tweak.Evidence);
    }

    [Fact]
    public async Task Ledger_add_range_writes_once_and_dedupes_by_id()
    {
        using var data = new IsolatedDataRoot();
        var first = new ChangeEntry { Action = "Um" };
        var second = new ChangeEntry { Action = "Dois" };

        await ChangeLedger.AddRangeAsync(new[] { first, second });
        await ChangeLedger.AddRangeAsync(new[] { first });

        var entries = await ChangeLedger.ReadAsync();
        Assert.Equal(2, entries.Count);
        Assert.Contains(entries, entry => entry.Id == first.Id);
        Assert.Contains(entries, entry => entry.Id == second.Id);
    }

    [Fact]
    public void Real_process_provider_finds_current_process_by_name()
    {
        var path = Environment.ProcessPath;
        Assert.False(string.IsNullOrWhiteSpace(path));

        var found = new SystemGameProcessProvider().Find(path!);

        Assert.Contains(found, process => process.Id == Environment.ProcessId);
    }

    [Fact]
    public async Task Benchmark_ab_measures_baseline_and_session_and_always_ends()
    {
        using var data = new IsolatedDataRoot();
        var calls = 0;
        var ended = false;
        var baseline = new BenchmarkResult(1000, 100, 80, 60, 10, 12, 1);
        var withSession = new BenchmarkResult(1000, 110, 88, 66, 9.09, 11, 1);

        var comparison = await BenchmarkService.RunComparisonCoreAsync(
            () => Task.FromResult(++calls == 1 ? baseline : withSession),
            tweaks => Task.FromResult(new SessionResult(true, "sessão ok", Array.Empty<ChangeEntry>())),
            () => { ended = true; return Task.FromResult(new SessionResult(true, "fim", Array.Empty<ChangeEntry>())); },
            new[] { TweakCatalog.SessionTweaks[0] }, rounds: 1);

        Assert.Equal(2, calls);
        Assert.True(ended);
        Assert.Equal(10d, comparison.AverageFpsDeltaPercent, 6);
        Assert.Equal(10d, comparison.OnePercentLowDeltaPercent, 6);
        Assert.Single(await BenchmarkService.ListComparisonRecordsAsync());
    }

    [Fact]
    public async Task Benchmark_ab_alternates_order_and_reports_noise_floor()
    {
        using var data = new IsolatedDataRoot();
        var sessionOpen = false;
        var order = new List<bool>();
        var baseline = new[] { 100d, 101d, 99d };
        var withSession = new[] { 110d, 111d, 109d };
        var baselineIndex = 0;
        var sessionIndex = 0;

        var comparison = await BenchmarkService.RunComparisonCoreAsync(
            () =>
            {
                order.Add(sessionOpen);
                return Task.FromResult(sessionOpen
                    ? new BenchmarkResult(1000, withSession[sessionIndex++], 80, 60, 10, 12, 1)
                    : new BenchmarkResult(1000, baseline[baselineIndex++], 80, 60, 10, 12, 1));
            },
            tweaks => { sessionOpen = true; return Task.FromResult(new SessionResult(true, "sessão ok", Array.Empty<ChangeEntry>())); },
            () => { sessionOpen = false; return Task.FromResult(new SessionResult(true, "fim", Array.Empty<ChangeEntry>())); },
            new[] { TweakCatalog.SessionTweaks[0] }, rounds: 3);

        Assert.Equal(new[] { false, true, true, false, false, true }, order);
        Assert.Equal(3, comparison.Rounds);
        Assert.Equal(100d, comparison.Baseline.AverageFps, 6); // mediana, não média
        Assert.Equal(110d, comparison.WithSession.AverageFps, 6);
        Assert.Equal(10d, comparison.AverageFpsDeltaPercent, 6);
        Assert.Equal(2d, comparison.NoiseFloorPercent, 6); // (101 - 99) / 100
        Assert.False(comparison.WithinNoise);
        Assert.Contains("acima do ruído", comparison.Verdict);
        Assert.Contains("ruído", comparison.Summary);
    }

    [Fact]
    public async Task Benchmark_ab_flags_delta_within_noise()
    {
        using var data = new IsolatedDataRoot();
        var sessionOpen = false;
        var baseline = new[] { 100d, 101d, 99d };
        var withSession = new[] { 100.5d, 101.5d, 99.5d };
        var baselineIndex = 0;
        var sessionIndex = 0;

        var comparison = await BenchmarkService.RunComparisonCoreAsync(
            () => Task.FromResult(sessionOpen
                ? new BenchmarkResult(1000, withSession[sessionIndex++], 80, 60, 10, 12, 1)
                : new BenchmarkResult(1000, baseline[baselineIndex++], 80, 60, 10, 12, 1)),
            tweaks => { sessionOpen = true; return Task.FromResult(new SessionResult(true, "sessão ok", Array.Empty<ChangeEntry>())); },
            () => { sessionOpen = false; return Task.FromResult(new SessionResult(true, "fim", Array.Empty<ChangeEntry>())); },
            Array.Empty<TweakDefinition>(), rounds: 3);

        Assert.True(comparison.WithinNoise);
        Assert.Contains("dentro do ruído", comparison.Verdict);
        Assert.Contains("dentro do ruído", comparison.Summary);
    }

    [Fact]
    public async Task Benchmark_ab_ends_session_even_when_second_measurement_fails()
    {
        using var data = new IsolatedDataRoot();
        var calls = 0;
        var ended = false;

        await Assert.ThrowsAsync<InvalidOperationException>(() => BenchmarkService.RunComparisonCoreAsync(
            () =>
            {
                calls++;
                if (calls == 1) return Task.FromResult(new BenchmarkResult(1000, 100, 80, 60, 10, 12, 1));
                throw new InvalidOperationException("PresentMon falhou");
            },
            tweaks => Task.FromResult(new SessionResult(true, "ok", Array.Empty<ChangeEntry>())),
            () => { ended = true; return Task.FromResult(new SessionResult(true, "fim", Array.Empty<ChangeEntry>())); },
            Array.Empty<TweakDefinition>(), rounds: 1));

        Assert.True(ended);
        Assert.Empty(await BenchmarkService.ListComparisonRecordsAsync());
    }

    [Fact]
    public async Task Steam_discovery_finds_game_and_ignores_setup()
    {
        using var data = new IsolatedDataRoot();
        var library = Path.Combine(data.Root, "SteamLibrary");
        var steamApps = Path.Combine(library, "steamapps");
        var installDir = Path.Combine(steamApps, "common", "MeuJogo");
        Directory.CreateDirectory(installDir);

        var exe = Path.Combine(installDir, "meujogo.exe");
        await File.WriteAllBytesAsync(exe, new byte[] { 1, 2, 3 });
        await File.WriteAllBytesAsync(Path.Combine(installDir, "setup.exe"), new byte[64]);

        var manifest = Path.Combine(steamApps, "appmanifest_123.acf");
        await File.WriteAllTextAsync(manifest,
            "\"appid\" \"123\"\n\"name\" \"Meu Jogo\"\n\"installdir\" \"MeuJogo\"\n");
        await File.WriteAllTextAsync(Path.Combine(steamApps, "libraryfolders.vdf"),
            $"\"path\" \"{library.Replace("\\", "\\\\")}\"\n");

        var games = GameDiscoveryService.DiscoverSteam(steamRoot: library);

        var game = Assert.Single(games);
        Assert.Equal("Meu Jogo", game.Name);
        Assert.Equal(exe, game.ExecutablePath);
        Assert.Equal("Steam", game.Source);
        Assert.Null(GameDiscoveryService.FindExecutable(Path.Combine(data.Root, "vazio")));
    }

    [Fact]
    public async Task Epic_manifest_parsing_finds_launch_executable()
    {
        using var data = new IsolatedDataRoot();
        var installDir = Path.Combine(data.Root, "EpicGame");
        var binDir = Path.Combine(installDir, "Binaries", "Win64");
        Directory.CreateDirectory(binDir);
        var exe = Path.Combine(binDir, "epicgame.exe");
        await File.WriteAllBytesAsync(exe, new byte[] { 9 });

        var manifestPath = Path.Combine(data.Root, "game.item");
        await File.WriteAllTextAsync(manifestPath,
            "{\"DisplayName\":\"Epic Game\",\"InstallLocation\":\"" +
            installDir.Replace("\\", "\\\\") +
            "\",\"LaunchExecutable\":\"Binaries/Win64/epicgame.exe\"}");

        var candidate = GameDiscoveryService.ParseEpicManifest(manifestPath);

        Assert.NotNull(candidate);
        Assert.Equal("Epic Game", candidate!.Name);
        Assert.Equal(exe, candidate.ExecutablePath);
        Assert.Equal("Epic", candidate.Source);
    }

    [Fact]
    public async Task Report_html_escapes_content_and_includes_sections()
    {
        var entry = new ChangeEntry
        {
            Action = "<script>alert(1)</script>",
            Category = "Teste",
            Target = "HKCU\\Teste"
        };
        var comparison = new BenchmarkComparison(
            DateTimeOffset.Now,
            new BenchmarkResult(1000, 100, 80, 60, 10, 12, 1),
            new BenchmarkResult(1000, 110, 88, 66, 9.09, 11, 1),
            "ok", 3);

        var html = ReportService.BuildHtml(
            null, new[] { entry }, Array.Empty<BenchmarkRecord>(), new[] { comparison }, DateTimeOffset.Now);

        Assert.DoesNotContain("<script>alert(1)</script>", html);
        Assert.Contains("&lt;script&gt;", html);
        Assert.Contains("Histórico de alterações", html);
        Assert.Contains("Sem sessão:", html);
        // O separador decimal segue a cultura do SO; só o sinal e a magnitude são estáveis.
        Assert.Contains("+10", html);
        Assert.Contains("%", html);

        using var data = new IsolatedDataRoot();
        var path = Path.Combine(data.Root, "relatorio.html");
        await ReportService.ExportAsync(path);
        Assert.Contains("Lunyx — Relatório", await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task Update_check_parses_latest_release_with_fake_http()
    {
        var parsed = UpdateCheckService.ParseLatestRelease(
            "{\"tag_name\":\"v2.0.0\",\"html_url\":\"https://example.invalid/r\"}", "1.0.0");
        Assert.NotNull(parsed);
        Assert.Equal(new Version(2, 0, 0), parsed!.LatestVersion);
        Assert.True(parsed.IsNewer);
        Assert.Equal(new Version(1, 2), UpdateCheckService.ParseVersion("v1.2"));

        using var client = new HttpClient(new FakeReleaseHandler());
        var info = await UpdateCheckService.CheckAsync(client);
        Assert.NotNull(info);
        Assert.Equal(new Version(99, 0, 0), info!.LatestVersion);
    }

    private sealed class FakeReleaseHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    "{\"tag_name\":\"v99.0.0\",\"html_url\":\"https://example.invalid/novo\"}",
                    Encoding.UTF8, "application/json")
            });
    }
}
