using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Lunyx.App;

public sealed record MemoryModule(string Locator, string Bank, double Gb, int SpeedMtps, int ConfiguredMtps);

public sealed record DiskAuditInfo(string Drive, string Model, string Media)
{
    public bool IsHdd => Media.Contains("HDD", StringComparison.OrdinalIgnoreCase);

    public string Label => string.IsNullOrWhiteSpace(Model)
        ? $"{Drive} ({Media})"
        : $"{Drive} {Model} · {Media}";
}

/// <summary>Configuração de RAM e tipo do disco do sistema, lida sem alterar nada.</summary>
public sealed record HardwareAudit(IReadOnlyList<MemoryModule> Modules, int Slots, DiskAuditInfo? SystemDisk)
{
    public static HardwareAudit Empty { get; } = new(Array.Empty<MemoryModule>(), 0, null);

    public double TotalGb => Modules.Sum(module => module.Gb);

    public string MemorySummary
    {
        get
        {
            if (Modules.Count == 0) return "";
            var parts = new List<string> { $"{Modules.Count} módulo(s) · {TotalGb:F0} GB" };
            if (Slots > 0) parts.Add($"{Modules.Count}/{Slots} slots");

            var configured = Modules.Max(module => module.ConfiguredMtps);
            var rated = Modules.Max(module => module.SpeedMtps);
            if (configured > 0 && rated > 0 && configured < rated - 100)
                parts.Add($"{configured} MT/s (módulos suportam {rated}: XMP/EXPO desligado)");
            else if (configured > 0)
                parts.Add($"{configured} MT/s");
            else if (rated > 0)
                parts.Add($"{rated} MT/s");

            parts.Add(DetectChannel(Modules));
            return string.Join(" · ", parts);
        }
    }

    public IReadOnlyList<string> Warnings
    {
        get
        {
            var warnings = new List<string>();
            if (Modules.Count == 0) return warnings;

            if (TotalGb > 0 && TotalGb < 16)
                warnings.Add(
                    $"Apenas {TotalGb:F0} GB de RAM. Jogos atuais e navegador/overlay juntos costumam passar disso; " +
                    "o sintoma é stutter e 1% low baixo, não FPS médio.");

            var configured = Modules.Max(module => module.ConfiguredMtps);
            var rated = Modules.Max(module => module.SpeedMtps);
            if (configured > 0 && rated > 0 && configured < rated - 100)
                warnings.Add(
                    $"A RAM está em {configured} MT/s, mas os módulos suportam {rated} MT/s. " +
                    "Ative XMP/EXPO na BIOS: é ganho real em jogos CPU-bound, principalmente em Ryzen.");

            if (Modules.Count == 1 && TotalGb <= 16)
                warnings.Add(
                    "Um único módulo de memória: o PC roda em single-channel, o que derruba o 1% low em jogos. " +
                    "Um segundo módulo igual é o upgrade mais barato para stutter.");

            if (SystemDisk is { } disk && disk.IsHdd)
                warnings.Add(
                    $"O sistema está em HDD ({disk.Model}). Texturas, streaming e carregamento sofrem; " +
                    "SSD é o upgrade com maior efeito percebido.");

            return warnings;
        }
    }

    public string Describe() => string.Join(" · ", new[]
    {
        MemorySummary,
        SystemDisk?.Label ?? ""
    }.Where(part => !string.IsNullOrWhiteSpace(part)));

    private static string DetectChannel(IReadOnlyList<MemoryModule> modules)
    {
        if (modules.Count == 1) return "single-channel (1 módulo)";

        var channels = modules
            .Select(module => ChannelKey(module.Locator + " " + module.Bank))
            .Where(key => key is not null)
            .Distinct()
            .Count();
        if (channels >= 2) return "dual-channel";

        // Rótulos diferentes com módulos de mesma capacidade são o padrão de dois canais.
        var distinctLocators = modules.Select(module => module.Locator)
            .Where(locator => !string.IsNullOrWhiteSpace(locator))
            .Distinct()
            .Count();
        return distinctLocators >= 2
            ? "provável dual-channel"
            : "canal não identificado";
    }

    private static string? ChannelKey(string text)
    {
        var channel = Regex.Match(text.ToUpperInvariant(), @"CHANNEL\s*([A-D])");
        if (channel.Success) return channel.Groups[1].Value;

        var slot = Regex.Match(text.ToUpperInvariant(), @"(?:^|[_\s-])([A-D])[12](?:$|[_\s-])");
        return slot.Success ? slot.Groups[1].Value : null;
    }
}

/// <summary>
/// Consulta WMI/CIM via PowerShell por ser somente leitura e não exigir pacote extra.
/// Se falhar, devolve vazio: o diagnóstico continua funcionando sem esses dados.
/// </summary>
public static class HardwareAuditService
{
    // A consulta custa uma inicialização do PowerShell; o disco de uma raiz não muda
    // no meio da sessão, então o resultado é reaproveitado por raiz (C:\, D:\...).
    private static readonly ConcurrentDictionary<string, Task<DiskAuditInfo?>> DiskCache =
        new(StringComparer.OrdinalIgnoreCase);

    private const string CaptureScript = """
        [Console]::OutputEncoding=[System.Text.Encoding]::UTF8
        $ErrorActionPreference='SilentlyContinue'
        $modules = @(Get-CimInstance Win32_PhysicalMemory | ForEach-Object {
          [pscustomobject]@{
            locator=[string]$_.DeviceLocator
            bank=[string]$_.BankLabel
            capacity=[double]$_.Capacity
            speed=[int]$_.Speed
            configured=[int]$_.ConfiguredClockSpeed
          }
        })
        $array = Get-CimInstance Win32_PhysicalMemoryArray | Select-Object -First 1
        $slots = 0
        if ($array -and $array.MemoryDevices) { $slots = [int]$array.MemoryDevices }
        $letter = $env:SystemDrive.TrimEnd(':')
        $partition = Get-Partition -DriveLetter $letter -ErrorAction SilentlyContinue | Select-Object -First 1
        $disk = $null
        if ($partition) { $disk = Get-PhysicalDisk -DeviceNumber $partition.DiskNumber -ErrorAction SilentlyContinue | Select-Object -First 1 }
        $model = ''
        $media = ''
        if ($disk) { $model = [string]$disk.FriendlyName; $media = [string]$disk.MediaType }
        [pscustomobject]@{
          modules = $modules
          slots = $slots
          diskModel = $model
          diskMedia = $media
        } | ConvertTo-Json -Depth 4 -Compress
        """;

    public static async Task<HardwareAudit> CaptureAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var json = await RunPowerShellAsync(CaptureScript, cancellationToken);
            return json is null ? HardwareAudit.Empty : Parse(json);
        }
        catch (Exception ex)
        {
            AppLog.Warn("Auditoria de hardware falhou: " + ex.Message);
            return HardwareAudit.Empty;
        }
    }

    /// <summary>Descobre o disco físico de um caminho (ex.: executável do jogo).</summary>
    public static async Task<DiskAuditInfo?> DescribeDiskForPathAsync(string path,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            if (string.IsNullOrWhiteSpace(root)) root = path;
            var task = DiskCache.GetOrAdd(root, _ => CaptureDiskCoreAsync(path));
            var result = await task.WaitAsync(cancellationToken);
            // Resultado vazio pode ser um WMI lento/indisponível; não congela null para sempre.
            if (result is null) DiskCache.TryRemove(root, out _);
            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Auditoria de disco falhou para {path}: {ex.Message}");
            return null;
        }
    }

    private static async Task<DiskAuditInfo?> CaptureDiskCoreAsync(string path)
    {
        try
        {
            var escaped = path.Replace("'", "''");
            var script = $$"""
                [Console]::OutputEncoding=[System.Text.Encoding]::UTF8
                $ErrorActionPreference='SilentlyContinue'
                $path = '{{escaped}}'
                $root = [IO.Path]::GetPathRoot($path)
                $letter = $root.TrimEnd('\').TrimEnd(':')
                $partition = Get-Partition -DriveLetter $letter -ErrorAction SilentlyContinue | Select-Object -First 1
                $disk = $null
                if ($partition) { $disk = Get-PhysicalDisk -DeviceNumber $partition.DiskNumber -ErrorAction SilentlyContinue | Select-Object -First 1 }
                $model = ''
                $media = ''
                if ($disk) { $model = [string]$disk.FriendlyName; $media = [string]$disk.MediaType }
                [pscustomobject]@{ drive = $root; diskModel = $model; diskMedia = $media } | ConvertTo-Json -Compress
                """;
            var json = await RunPowerShellAsync(script, CancellationToken.None);
            if (json is null) return null;

            using var document = JsonDocument.Parse(json);
            var rootElement = document.RootElement;
            return new DiskAuditInfo(
                GetString(rootElement, "drive"),
                GetString(rootElement, "diskModel"),
                GetString(rootElement, "diskMedia"));
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Auditoria de disco falhou para {path}: {ex.Message}");
            return null;
        }
    }

    /// <summary>Parse puro do JSON emitido pelo script; exposto para teste.</summary>
    public static HardwareAudit Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        var modules = new List<MemoryModule>();
        if (root.TryGetProperty("modules", out var modulesElement))
        {
            if (modulesElement.ValueKind == JsonValueKind.Array)
                foreach (var item in modulesElement.EnumerateArray()) AddModule(modules, item);
            else if (modulesElement.ValueKind == JsonValueKind.Object)
                AddModule(modules, modulesElement);
        }

        var slots = 0;
        if (root.TryGetProperty("slots", out var slotsElement) &&
            slotsElement.TryGetInt32(out var parsedSlots))
            slots = parsedSlots;

        var model = GetString(root, "diskModel");
        var media = GetString(root, "diskMedia");
        var disk = string.IsNullOrWhiteSpace(media) && string.IsNullOrWhiteSpace(model)
            ? null
            : new DiskAuditInfo(Environment.GetFolderPath(Environment.SpecialFolder.Windows)[..2], model, media);

        return new HardwareAudit(modules, slots, disk);
    }

    private static void AddModule(List<MemoryModule> modules, JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object) return;
        var gigabytes = GetDouble(item, "capacity") / 1073741824d;
        modules.Add(new MemoryModule(
            GetString(item, "locator"),
            GetString(item, "bank"),
            gigabytes,
            GetInt(item, "speed"),
            GetInt(item, "configured")));
    }

    private static async Task<string?> RunPowerShellAsync(string script, CancellationToken cancellationToken)
    {
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        var result = await ProcessRunner.RunBytesAsync("powershell.exe", new[]
        {
            "-NoProfile", "-NonInteractive", "-EncodedCommand", encoded
        }, timeout.Token);
        if (result.ExitCode != 0) return null;
        var text = Encoding.UTF8.GetString(result.Output).Trim();
        return text.Length == 0 ? null : text;
    }

    private static string GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.String or JsonValueKind.Number
            ? value.ToString()
            : "";

    private static int GetInt(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.TryGetInt32(out var number) ? number : 0;

    private static double GetDouble(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.TryGetDouble(out var number) ? number : 0;
}
