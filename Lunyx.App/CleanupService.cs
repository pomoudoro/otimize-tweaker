using System.IO;

namespace Lunyx.App;

public enum CleanupRisk { Safe, Advanced, Irreversible }

public sealed record CleanupLocation(
    string Label,
    IReadOnlyList<string> Paths,
    CleanupRisk Risk = CleanupRisk.Safe,
    bool SelectedByDefault = true,
    string Warning = "")
{
    public CleanupLocation(string label, string path, CleanupRisk risk = CleanupRisk.Safe,
        bool selectedByDefault = true, string warning = "")
        : this(label, new[] { path }, risk, selectedByDefault, warning) { }
}

public sealed record CleanupCategoryResult(
    string Label,
    IReadOnlyList<string> Paths,
    int FileCount,
    long TotalBytes,
    CleanupRisk Risk,
    bool SelectedByDefault,
    string Warning,
    IReadOnlyList<string>? Files = null)
{
    public string SizeLabel => $"{TotalBytes / 1024d / 1024d:F1} MB";
    public string Path => Paths.Count == 0 ? "" : Paths.Count == 1 ? Paths[0] : $"{Paths[0]} (+{Paths.Count - 1})";
}

public sealed record CleanupScan(DateTime Cutoff, IReadOnlyList<CleanupCategoryResult> Categories)
{
    public int FileCount => Categories.Sum(category => category.FileCount);
    public long TotalBytes => Categories.Sum(category => category.TotalBytes);
    public string SizeLabel => $"{TotalBytes / 1024d / 1024d:F1} MB";
    public IReadOnlyList<string> Locations =>
        Categories.Select(category => $"{category.Label}: {category.Path}").ToArray();
}

public sealed record CleanupResult(int DeletedFiles, long FreedBytes, int SkippedFiles)
{
    public string Summary => $"Arquivos removidos: {DeletedFiles}\nEspaço liberado: {FreedBytes / 1024d / 1024d:F1} MB\nArquivos ignorados (em uso/sem permissão): {SkippedFiles}";
}

public static class CleanupService
{
    public static IReadOnlyList<CleanupLocation> GetLocations()
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

        var locations = new List<CleanupLocation>
        {
            new("Temp do usuário", Path.GetTempPath()),
            new("Temp do Windows", Path.Combine(windows, "Temp")),
            new("Cache do Windows Update", Path.Combine(windows, "SoftwareDistribution", "Download")),
            new("Delivery Optimization", new[]
            {
                Path.Combine(windows, @"ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization"),
                Path.Combine(programData, @"Microsoft\Windows\DeliveryOptimization\Cache")
            }),
            new("Relatórios de erro (usuário)", Path.Combine(local, @"Microsoft\Windows\WER")),
            new("Relatórios de erro (sistema)", Path.Combine(programData, @"Microsoft\Windows\WER")),
            new("Crash dumps", Path.Combine(local, "CrashDumps")),
            new("Minidumps do kernel", Path.Combine(windows, "Minidump")),
            new("LiveKernelReports", Path.Combine(windows, "LiveKernelReports")),
            new("Logs do CBS", Path.Combine(windows, @"Logs\CBS")),
            new("Logs do DISM", Path.Combine(windows, @"Logs\DISM")),
            new("Logs de instalação (Panther)", Path.Combine(windows, "Panther")),
            new("Despejo de memória (MEMORY.DMP)", Path.Combine(windows, "MEMORY.DMP"))
        };

        AddBrowserCaches(locations, local);
        AddGpuCaches(locations, local, programData);
        AddExplorerCaches(locations, local);

        var fontCache = Path.Combine(windows, @"ServiceProfiles\LocalService\AppData\Local\FontCache");
        if (Directory.Exists(fontCache))
            locations.Add(new("Cache de fontes", fontCache, CleanupRisk.Advanced, false,
                "Pare o serviço FontCache; o cache é recriado (pode haver flicker de texto)."));

        if (Directory.Exists(Path.Combine(windows, "Prefetch")))
            locations.Add(new("Prefetch", Path.Combine(windows, "Prefetch"), CleanupRisk.Advanced, false,
                "Perde o plano de boot; pouco ganho em SSD."));

        var storeCache = Path.Combine(local, @"Packages\Microsoft.WindowsStore_8wekyb3d8bbwe\LocalCache");
        if (Directory.Exists(storeCache))
            locations.Add(new("Cache da Microsoft Store", storeCache, CleanupRisk.Advanced, false,
                "A Store recria o cache; prefira wsreset se a Store estiver com problema."));

        return locations;
    }

    public static Task<CleanupScan> ScanAsync(IReadOnlyList<CleanupLocation>? locations = null) => Task.Run(() =>
    {
        var cutoff = DateTime.Now.AddHours(-24);
        var results = new List<CleanupCategoryResult>();
        foreach (var location in locations ?? GetLocations())
        {
            var files = new List<string>();
            long bytes = 0;
            foreach (var path in location.Paths) ScanPath(path, cutoff, files, ref bytes);
            results.Add(new CleanupCategoryResult(location.Label, location.Paths, files.Count, bytes,
                location.Risk, location.SelectedByDefault, location.Warning, files));
        }
        return new CleanupScan(cutoff, results);
    });

    public static Task<CleanupResult> CleanAsync(CleanupScan scan, IReadOnlyCollection<string> selectedLabels) =>
        Task.Run(() =>
        {
            var selected = selectedLabels.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var deleted = 0;
            var skipped = 0;
            long bytes = 0;

            foreach (var category in scan.Categories.Where(category => selected.Contains(category.Label)))
            {
                // A lista do scan é congelada: nada criado depois entra na exclusão.
                if (category.Files is not null)
                {
                    foreach (var file in category.Files)
                        CleanFile(file, scan.Cutoff, ref deleted, ref skipped, ref bytes);
                    continue;
                }

                foreach (var path in category.Paths)
                    CleanPath(path, scan.Cutoff, ref deleted, ref skipped, ref bytes);
            }

            return new CleanupResult(deleted, bytes, skipped);
        });

    private static void ScanPath(string path, DateTime cutoff, List<string> files, ref long bytes)
    {
        if (File.Exists(path))
        {
            try
            {
                var info = new FileInfo(path);
                if (info.LastWriteTime < cutoff) { files.Add(path); bytes += info.Length; }
            }
            catch { }
            return;
        }

        foreach (var file in SafeFileWalker.EnumerateFiles(path))
            try
            {
                var info = new FileInfo(file);
                if (info.LastWriteTime < cutoff) { files.Add(file); bytes += info.Length; }
            }
            catch { }
    }

    private static void CleanFile(string file, DateTime cutoff, ref int deleted, ref int skipped, ref long bytes)
    {
        try
        {
            if (!File.Exists(file)) return;
            var info = new FileInfo(file);
            if (info.LastWriteTime >= cutoff) return;
            var size = info.Length;
            info.Delete();
            deleted++;
            bytes += size;
        }
        catch { skipped++; }
    }

    private static void CleanPath(string path, DateTime cutoff, ref int deleted, ref int skipped, ref long bytes)
    {
        if (File.Exists(path))
        {
            try
            {
                var info = new FileInfo(path);
                if (info.LastWriteTime >= cutoff) return;
                var size = info.Length;
                info.Delete();
                deleted++;
                bytes += size;
            }
            catch { skipped++; }
            return;
        }

        foreach (var file in SafeFileWalker.EnumerateFiles(path))
            try
            {
                var info = new FileInfo(file);
                if (info.LastWriteTime >= cutoff) continue;
                var size = info.Length;
                info.Delete();
                deleted++;
                bytes += size;
            }
            catch { skipped++; }
    }

    private static void AddBrowserCaches(List<CleanupLocation> locations, string local)
    {
        AddChromiumCaches(locations, "Chrome", Path.Combine(local, @"Google\Chrome\User Data"));
        AddChromiumCaches(locations, "Edge", Path.Combine(local, @"Microsoft\Edge\User Data"));
        AddChromiumCaches(locations, "Brave", Path.Combine(local, @"BraveSoftware\Brave-Browser\User Data"));
        AddChromiumCaches(locations, "Opera", Path.Combine(local, @"Opera Software\Opera Stable"));

        var firefoxProfiles = Path.Combine(local, @"Mozilla\Firefox\Profiles");
        if (!Directory.Exists(firefoxProfiles)) return;
        var firefox = Directory.GetDirectories(firefoxProfiles)
            .Select(profile => Path.Combine(profile, "cache2"))
            .Where(Directory.Exists).ToArray();
        if (firefox.Length > 0)
            locations.Add(new("Cache do Firefox", firefox, CleanupRisk.Advanced, false,
                "Feche o Firefox antes; apenas o cache é removido."));
    }

    private static void AddChromiumCaches(List<CleanupLocation> locations, string browser, string userData)
    {
        if (!Directory.Exists(userData)) return;

        var profiles = new List<string> { userData };
        try { profiles.AddRange(Directory.GetDirectories(userData)); } catch { }

        var cachePaths = new List<string>();
        foreach (var profile in profiles)
            foreach (var sub in new[] { "Cache", "Code Cache", "GPUCache", Path.Combine("Service Worker", "CacheStorage") })
            {
                var path = Path.Combine(profile, sub);
                if (Directory.Exists(path)) cachePaths.Add(path);
            }

        if (cachePaths.Count > 0)
            locations.Add(new($"Cache do {browser}", cachePaths, CleanupRisk.Advanced, false,
                $"Feche o {browser} antes; cookies, histórico e senhas não são tocados."));
    }

    private static void AddGpuCaches(List<CleanupLocation> locations, string local, string programData)
    {
        AddIfExists(locations, "Cache de shader NVIDIA", new[]
        {
            Path.Combine(local, @"NVIDIA\DXCache"),
            Path.Combine(local, @"NVIDIA\GLCache"),
            Path.Combine(programData, @"NVIDIA Corporation\NV_Cache")
        }, "Pode causar stutter na primeira execução do jogo.");

        AddIfExists(locations, "Cache de shader AMD", new[]
        {
            Path.Combine(local, @"AMD\DxCache"),
            Path.Combine(local, @"AMD\GLCache")
        }, "Pode causar stutter na primeira execução do jogo.");

        AddIfExists(locations, "Cache de shader Intel", new[]
        {
            Path.Combine(local, @"Intel\ShaderCache")
        }, "Pode causar stutter na primeira execução do jogo.");
    }

    private static void AddExplorerCaches(List<CleanupLocation> locations, string local)
    {
        var explorer = Path.Combine(local, @"Microsoft\Windows\Explorer");
        if (!Directory.Exists(explorer)) return;

        var files = new List<string>();
        try
        {
            files.AddRange(Directory.GetFiles(explorer, "thumbcache_*.db"));
            files.AddRange(Directory.GetFiles(explorer, "iconcache_*.db"));
        }
        catch { }

        if (files.Count > 0)
            locations.Add(new("Cache de miniaturas e ícones", files, CleanupRisk.Advanced, false,
                "Reinicie o Explorer para liberar os arquivos; em uso, são ignorados."));
    }

    private static void AddIfExists(List<CleanupLocation> locations, string label,
        IEnumerable<string> paths, string warning)
    {
        var existing = paths.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (existing.Length > 0)
            locations.Add(new(label, existing, CleanupRisk.Advanced, false, warning));
    }
}
