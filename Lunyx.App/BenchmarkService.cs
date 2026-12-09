using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json.Serialization;

namespace Lunyx.App;

public sealed record BenchmarkResult(
    int Frames,
    double AverageFps,
    double OnePercentLowFps,
    double PointOnePercentLowFps,
    double AverageFrameTimeMs,
    double P99FrameTimeMs,
    double StdDevMs)
{
    public string Summary =>
        $"Frames: {Frames}\nFPS médio: {AverageFps:F1}\n1% low: {OnePercentLowFps:F1}\n0,1% low: {PointOnePercentLowFps:F1}\n" +
        $"Frametime médio: {AverageFrameTimeMs:F2} ms\nP99: {P99FrameTimeMs:F2} ms\nDesvio padrão: {StdDevMs:F2} ms";
}

public sealed record BenchmarkRecord(DateTimeOffset At, string Process, BenchmarkResult Result)
{
    public string DisplayLine =>
        $"{At.LocalDateTime:dd/MM HH:mm} | {Process} | {Result.AverageFps:F1} FPS | " +
        $"1% low {Result.OnePercentLowFps:F1} | 0,1% low {Result.PointOnePercentLowFps:F1}";
}

/// <summary>Delta A/B: baseline sem sessão versus mesma medição com a sessão aplicada.</summary>
/// <remarks>
/// Cada lado é medido em <see cref="Rounds"/> rodadas alternadas. O valor publicado é a
/// mediana por métrica; o ruído é o maior intervalo entre repetições, em % da mediana.
/// Um delta menor que o ruído não é tratado como ganho.
/// </remarks>
public sealed record BenchmarkComparison(
    DateTimeOffset At,
    BenchmarkResult Baseline,
    BenchmarkResult WithSession,
    string SessionMessage,
    int TweakCount,
    IReadOnlyList<BenchmarkResult>? BaselineRuns = null,
    IReadOnlyList<BenchmarkResult>? SessionRuns = null)
{
    [JsonIgnore]
    public IReadOnlyList<BenchmarkResult> BaselineSamples => BaselineRuns ?? Array.Empty<BenchmarkResult>();

    [JsonIgnore]
    public IReadOnlyList<BenchmarkResult> SessionSamples => SessionRuns ?? Array.Empty<BenchmarkResult>();

    /// <summary>Rodadas completas (medição sem sessão + medição com sessão).</summary>
    [JsonIgnore]
    public int Rounds => Math.Min(BaselineSamples.Count, SessionSamples.Count);

    [JsonIgnore]
    public double AverageFpsDeltaPercent => Percent(Baseline.AverageFps, WithSession.AverageFps);

    [JsonIgnore]
    public double OnePercentLowDeltaPercent => Percent(Baseline.OnePercentLowFps, WithSession.OnePercentLowFps);

    [JsonIgnore]
    public double PointOnePercentLowDeltaPercent => Percent(Baseline.PointOnePercentLowFps, WithSession.PointOnePercentLowFps);

    /// <summary>Maior variação entre repetições do FPS médio, em % da mediana. 0 = rodada única.</summary>
    [JsonIgnore]
    public double NoiseFloorPercent => Rounds < 2
        ? 0
        : Math.Max(SpreadPercent(BaselineSamples, run => run.AverageFps),
                   SpreadPercent(SessionSamples, run => run.AverageFps));

    [JsonIgnore]
    public bool WithinNoise => Rounds >= 2 && Math.Abs(AverageFpsDeltaPercent) <= NoiseFloorPercent;

    private static readonly double[] CommonRefreshCaps =
        { 30, 60, 72, 75, 90, 100, 120, 144, 165, 180, 240, 360 };

    /// <summary>
    /// Heurística de VSync/cap: FPS médio praticamente idêntico a uma taxa comum de monitor.
    /// Não prova a causa, por isso o texto pede para verificar — não afirma.
    /// </summary>
    [JsonIgnore]
    public string? FrameCapHint
    {
        get
        {
            var fps = Baseline.AverageFps;
            if (fps <= 0) return null;
            foreach (var cap in CommonRefreshCaps)
            {
                if (Math.Abs(fps - cap) / cap > 0.01) continue;
                return $"O FPS médio ficou em {fps:F1}, praticamente no limite de {cap} Hz. " +
                       "Se o monitor é mais rápido, verifique VSync, cap de FPS no jogo ou no driver antes de comparar ajustes.";
            }
            return null;
        }
    }

    [JsonIgnore]
    public string Verdict => Rounds < 2
        ? "Medição única: sem estimativa de ruído. Repita o teste para confirmar."
        : WithinNoise
            ? "Delta dentro do ruído entre repetições: não há evidência de ganho real neste teste."
            : AverageFpsDeltaPercent > 0
                ? "Delta acima do ruído: ganho consistente nas repetições."
                : "Delta negativo acima do ruído: considere desmarcar estes ajustes.";

    public string Summary
    {
        get
        {
            var rounds = Math.Max(1, Rounds);
            var noise = Rounds < 2
                ? "Ruído entre repetições: não medido (rodada única)"
                : $"Ruído entre repetições: ±{NoiseFloorPercent:F1}% no FPS médio";
            return
                $"A/B em {At.LocalDateTime:dd/MM/yyyy HH:mm} ({TweakCount} ajuste(s), {rounds} rodada(s) por lado)\n" +
                $"Sem sessão: {Baseline.AverageFps:F1} FPS · 1% low {Baseline.OnePercentLowFps:F1} · 0,1% low {Baseline.PointOnePercentLowFps:F1}\n" +
                $"Com sessão: {WithSession.AverageFps:F1} FPS · 1% low {WithSession.OnePercentLowFps:F1} · 0,1% low {WithSession.PointOnePercentLowFps:F1}\n" +
                $"Delta: FPS {(AverageFpsDeltaPercent >= 0 ? "+" : "")}{AverageFpsDeltaPercent:F1}% · " +
                $"1% low {(OnePercentLowDeltaPercent >= 0 ? "+" : "")}{OnePercentLowDeltaPercent:F1}% · " +
                $"0,1% low {(PointOnePercentLowDeltaPercent >= 0 ? "+" : "")}{PointOnePercentLowDeltaPercent:F1}%\n" +
                noise + "\n" + Verdict +
                (FrameCapHint is null ? "" : "\n" + FrameCapHint);
        }
    }

    private static double Percent(double before, double after) =>
        before == 0 ? 0 : (after - before) / before * 100d;

    private static double SpreadPercent(IReadOnlyList<BenchmarkResult> runs,
        Func<BenchmarkResult, double> metric)
    {
        if (runs.Count < 2) return 0;
        var values = runs.Select(metric).ToArray();
        var median = Median(values);
        return median <= 0 ? 0 : (values.Max() - values.Min()) / median * 100d;
    }

    internal static double Median(IEnumerable<double> values)
    {
        var sorted = values.OrderBy(value => value).ToArray();
        if (sorted.Length == 0) return 0;
        var middle = sorted.Length / 2;
        return sorted.Length % 2 == 0 ? (sorted[middle - 1] + sorted[middle]) / 2d : sorted[middle];
    }
}

public static class BenchmarkService
{
    public static string? FindPresentMon(params string?[] candidates)
    {
        foreach (var candidate in candidates)
            if (!string.IsNullOrWhiteSpace(candidate) && File.Exists(candidate)) return candidate;

        var local = Path.Combine(AppPaths.RootDirectory, "Tools", "PresentMon.exe");
        if (File.Exists(local)) return local;
        var bundled = Path.Combine(AppContext.BaseDirectory, "PresentMon.exe");
        return File.Exists(bundled) ? bundled : null;
    }

    public static async Task<BenchmarkResult> RunAsync(string presentMonPath, string processName,
        TimeSpan duration, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(presentMonPath))
            throw new FileNotFoundException("PresentMon não encontrado.", presentMonPath);
        if (string.IsNullOrWhiteSpace(processName))
            throw new ArgumentException("Informe o nome do processo do jogo.", nameof(processName));

        var output = Path.Combine(Path.GetTempPath(), "lunyx-bench-" + Guid.NewGuid().ToString("N") + ".csv");
        try
        {
            // PresentMon 2.x usa opções com dois hífens; a 1.x usava um.
            var prefix = await UsesLongOptionsAsync(presentMonPath, cancellationToken) ? "--" : "-";
            var startInfo = new ProcessStartInfo(presentMonPath)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            foreach (var argument in new[]
                     {
                         prefix + "process_name", processName,
                         prefix + "output_file", output,
                         prefix + "stop_existing_session"
                     })
                startInfo.ArgumentList.Add(argument);

            using var process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("Não foi possível iniciar o PresentMon.");
            var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var stderr = process.StandardError.ReadToEndAsync(cancellationToken);
            try
            {
                await Task.Delay(duration, cancellationToken);
            }
            finally
            {
                try { if (!process.HasExited) process.Kill(true); } catch { }
            }

            // Um processo que ignora Kill não pode travar a interface para sempre.
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException) { }

            var error = await stderr;
            var outputText = await stdout;

            if (!File.Exists(output))
                throw new InvalidOperationException("PresentMon não gerou o CSV. " +
                    (string.IsNullOrWhiteSpace(error) ? outputText.Trim() : error.Trim()));
            return ParseCsv(output, processName);
        }
        finally
        {
            try { File.Delete(output); } catch { }
        }
    }

    private static async Task<bool> UsesLongOptionsAsync(string presentMonPath, CancellationToken cancellationToken)
    {
        try
        {
            var help = await ProcessRunner.RunAsync(presentMonPath, new[] { "--help" }, cancellationToken);
            var text = help.Output + help.Error;
            if (text.Contains("--process_name", StringComparison.OrdinalIgnoreCase)) return true;
            if (text.Contains("-process_name", StringComparison.OrdinalIgnoreCase)) return false;
        }
        catch { }
        return true; // PresentMon 2.x é a versão atual.
    }

    public static BenchmarkResult ParseCsv(string path, string? applicationFilter = null)
    {
        var lines = File.ReadAllLines(path);
        if (lines.Length < 2) throw new InvalidDataException("CSV vazio.");

        var header = SplitCsv(lines[0]);
        var msIndex = Array.FindIndex(header,
            column => column.Trim().Equals("msBetweenPresents", StringComparison.OrdinalIgnoreCase));
        var appIndex = Array.FindIndex(header,
            column => column.Trim().Equals("Application", StringComparison.OrdinalIgnoreCase));
        if (msIndex < 0) throw new InvalidDataException("Coluna msBetweenPresents não encontrada.");

        var frames = new List<double>();
        for (var i = 1; i < lines.Length; i++)
        {
            var fields = SplitCsv(lines[i]);
            if (fields.Length <= msIndex) continue;
            if (applicationFilter is not null && appIndex >= 0 &&
                !MatchesApplication(fields[appIndex], applicationFilter)) continue;
            if (double.TryParse(fields[msIndex], NumberStyles.Float, CultureInfo.InvariantCulture, out var ms) && ms > 0)
                frames.Add(ms);
        }

        if (frames.Count < 10)
            throw new InvalidDataException($"Poucos frames válidos: {frames.Count}.");
        frames.Sort();

        var mean = frames.Average();
        var p99 = Percentile(frames, 0.99);
        var std = Math.Sqrt(frames.Sum(frame => (frame - mean) * (frame - mean)) / frames.Count);
        return new BenchmarkResult(
            frames.Count,
            1000d / mean,
            1000d / AverageWorst(frames, 0.01),
            1000d / AverageWorst(frames, 0.001),
            mean,
            p99,
            std);
    }

    public static async Task AddRecordAsync(BenchmarkResult result, string process)
    {
        var records = (await ListRecordsAsync()).ToList();
        records.Add(new BenchmarkRecord(DateTimeOffset.Now, process, result));
        await JsonFile.WriteAtomicAsync(AppPaths.BenchmarkPath, records.TakeLast(50).ToArray());
    }

    public static async Task<IReadOnlyList<BenchmarkRecord>> ListRecordsAsync() =>
        await JsonFile.ReadAsync<BenchmarkRecord[]>(AppPaths.BenchmarkPath) ?? Array.Empty<BenchmarkRecord>();

    /// <summary>Rodadas padrão por lado no A/B. Ímpar para que o teste comece e termine sem sessão.</summary>
    public const int DefaultRounds = 3;

    /// <summary>Compara o mesmo processo sem sessão (A) e com a sessão aplicada (B).</summary>
    public static async Task<BenchmarkComparison> RunComparisonAsync(string presentMonPath, string processName,
        IReadOnlyList<TweakDefinition> tweaks, TimeSpan durationPerRun, int rounds = DefaultRounds,
        CancellationToken cancellationToken = default)
    {
        // O EndAsync do fluxo restauraria qualquer pendência; por isso o A/B exige sessão limpa.
        if ((await RecoveryService.InspectAsync()).HasPending)
            throw new InvalidOperationException("Já existe sessão pendente. Encerre e restaure antes do teste A/B.");

        var session = new GamingSessionService();
        return await RunComparisonCoreAsync(
            () => RunAsync(presentMonPath, processName, durationPerRun, cancellationToken),
            selected => session.StartAsync(selected, cancellationToken),
            () => session.EndAsync(cancellationToken: cancellationToken),
            tweaks, rounds, cancellationToken);
    }

    /// <summary>
    /// Núcleo testável do A/B: repete N rodadas alternando a ordem (A/B, B/A, A/B…),
    /// sempre encerra a sessão e publica a mediana com o ruído entre repetições.
    /// </summary>
    public static async Task<BenchmarkComparison> RunComparisonCoreAsync(
        Func<Task<BenchmarkResult>> measureAsync,
        Func<IReadOnlyList<TweakDefinition>, Task<SessionResult>> startAsync,
        Func<Task<SessionResult>> endAsync,
        IReadOnlyList<TweakDefinition> tweaks,
        int rounds = DefaultRounds,
        CancellationToken cancellationToken = default)
    {
        rounds = Math.Clamp(rounds, 1, 5);
        var baselineRuns = new List<BenchmarkResult>(rounds);
        var sessionRuns = new List<BenchmarkResult>(rounds);
        var sessionMessage = "";

        async Task<BenchmarkResult> MeasureWithSessionAsync()
        {
            var session = await startAsync(tweaks);
            sessionMessage = session.Message;
            try
            {
                return await measureAsync();
            }
            finally
            {
                // Mesmo se a medição com sessão falhar, a sessão não fica aberta.
                await endAsync();
            }
        }

        for (var round = 0; round < rounds; round++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Alterna a ordem para que deriva térmica/background não favoreça sempre o lado B.
            if (round % 2 == 1)
            {
                sessionRuns.Add(await MeasureWithSessionAsync());
                baselineRuns.Add(await measureAsync());
            }
            else
            {
                baselineRuns.Add(await measureAsync());
                sessionRuns.Add(await MeasureWithSessionAsync());
            }
        }

        var comparison = new BenchmarkComparison(
            DateTimeOffset.Now,
            MedianOf(baselineRuns), MedianOf(sessionRuns),
            sessionMessage, tweaks.Count, baselineRuns, sessionRuns);
        await AddComparisonAsync(comparison);
        cancellationToken.ThrowIfCancellationRequested();
        return comparison;
    }

    private static BenchmarkResult MedianOf(IReadOnlyList<BenchmarkResult> runs) => runs.Count switch
    {
        0 => new BenchmarkResult(0, 0, 0, 0, 0, 0, 0),
        1 => runs[0],
        _ => new BenchmarkResult(
            (int)Math.Round(BenchmarkComparison.Median(runs.Select(run => (double)run.Frames))),
            BenchmarkComparison.Median(runs.Select(run => run.AverageFps)),
            BenchmarkComparison.Median(runs.Select(run => run.OnePercentLowFps)),
            BenchmarkComparison.Median(runs.Select(run => run.PointOnePercentLowFps)),
            BenchmarkComparison.Median(runs.Select(run => run.AverageFrameTimeMs)),
            BenchmarkComparison.Median(runs.Select(run => run.P99FrameTimeMs)),
            BenchmarkComparison.Median(runs.Select(run => run.StdDevMs)))
    };

    public static async Task AddComparisonAsync(BenchmarkComparison comparison)
    {
        var records = (await ListComparisonRecordsAsync()).ToList();
        records.Add(comparison);
        await JsonFile.WriteAtomicAsync(AppPaths.BenchmarkComparisonPath, records.TakeLast(50).ToArray());
    }

    public static async Task<IReadOnlyList<BenchmarkComparison>> ListComparisonRecordsAsync() =>
        await JsonFile.ReadAsync<BenchmarkComparison[]>(AppPaths.BenchmarkComparisonPath)
        ?? Array.Empty<BenchmarkComparison>();

    private static bool MatchesApplication(string value, string filter)
    {
        var candidate = Path.GetFileNameWithoutExtension(value.Trim());
        var expected = Path.GetFileNameWithoutExtension(filter.Trim());
        return string.Equals(candidate, expected, StringComparison.OrdinalIgnoreCase);
    }

    private static double Percentile(IReadOnlyList<double> sorted, double percentile)
    {
        var index = (int)Math.Ceiling(percentile * sorted.Count) - 1;
        return sorted[Math.Clamp(index, 0, sorted.Count - 1)];
    }

    private static double AverageWorst(IReadOnlyList<double> sorted, double fraction)
    {
        var count = Math.Max(1, (int)Math.Ceiling(sorted.Count * fraction));
        var total = 0d;
        for (var i = sorted.Count - count; i < sorted.Count; i++) total += sorted[i];
        return total / count;
    }

    private static string[] SplitCsv(string line)
    {
        var fields = new List<string>();
        var current = new System.Text.StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"') { current.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else current.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == ',') { fields.Add(current.ToString()); current.Clear(); }
            else current.Append(c);
        }
        fields.Add(current.ToString());
        return fields.ToArray();
    }
}
