using System.IO;
using System.Security.Cryptography;

namespace Lunyx.App;

public sealed record DuplicateGroup(string Hash, long Size, string Keep, IReadOnlyList<string> Duplicates);

public sealed record DuplicateScan(IReadOnlyList<DuplicateGroup> Groups)
{
    public int DuplicateCount => Groups.Sum(group => group.Duplicates.Count);
    public long ReclaimableBytes => Groups.Sum(group => group.Size * group.Duplicates.Count);

    public string Summary =>
        $"{DuplicateCount} cópia(s) em {Groups.Count} grupo(s), {ReclaimableBytes / 1024d / 1024d:F1} MB recuperáveis";
}

public sealed record QuarantineItem(string OriginalPath, string QuarantinedPath, long Size, string Hash);

public sealed record QuarantineManifest(
    string Id,
    DateTimeOffset CreatedAt,
    string SourceRoot,
    bool Complete,
    IReadOnlyList<QuarantineItem> Items);

public sealed record QuarantineBatch(string Directory, QuarantineManifest Manifest)
{
    public long TotalBytes => Manifest.Items.Sum(item => item.Size);
}

public static class DuplicateService
{
    public static Task<DuplicateScan> ScanAsync(string root, CancellationToken cancellationToken = default) =>
        Task.Run(async () =>
        {
            if (!Directory.Exists(root)) throw new DirectoryNotFoundException(root);

            var bySize = new Dictionary<long, List<string>>();
            foreach (var file in SafeFileWalker.EnumerateFiles(root))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var info = new FileInfo(file);
                    if (info.Length == 0) continue;
                    if (!bySize.TryGetValue(info.Length, out var list))
                        bySize[info.Length] = list = new List<string>();
                    list.Add(file);
                }
                catch { }
            }

            var groups = new List<DuplicateGroup>();
            foreach (var (size, files) in bySize.Where(pair => pair.Value.Count > 1))
            {
                var byHash = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                foreach (var file in files)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        var hash = await HashAsync(file, cancellationToken);
                        if (!byHash.TryGetValue(hash, out var list))
                            byHash[hash] = list = new List<string>();
                        list.Add(file);
                    }
                    catch { }
                }

                foreach (var (hash, copies) in byHash.Where(pair => pair.Value.Count > 1))
                {
                    var ordered = copies
                        .Select(path => (Path: path, Time: SafeLastWrite(path)))
                        .OrderBy(item => item.Time)
                        .ThenBy(item => item.Path, StringComparer.OrdinalIgnoreCase)
                        .Select(item => item.Path)
                        .ToArray();
                    groups.Add(new DuplicateGroup(hash, size, ordered[0], ordered.Skip(1).ToArray()));
                }
            }

            return new DuplicateScan(groups
                .OrderByDescending(group => group.Size * group.Duplicates.Count)
                .ToArray());
        }, cancellationToken);

    public static Task<QuarantineBatch> QuarantineAsync(DuplicateScan scan, string sourceRoot,
        CancellationToken cancellationToken = default) => Task.Run(async () =>
    {
        var id = DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..6];
        var directory = Path.Combine(AppPaths.QuarantineRoot, id);
        Directory.CreateDirectory(directory);

        var planned = new List<QuarantineItem>();
        foreach (var group in scan.Groups)
            foreach (var duplicate in group.Duplicates)
            {
                try
                {
                    var relative = Path.GetRelativePath(sourceRoot, duplicate);
                    if (relative.StartsWith("..", StringComparison.Ordinal)) relative = Path.GetFileName(duplicate);
                    planned.Add(new QuarantineItem(duplicate, Path.Combine(directory, "files", relative),
                        new FileInfo(duplicate).Length, group.Hash));
                }
                catch { }
            }

        var manifest = new QuarantineManifest(id, DateTimeOffset.Now, sourceRoot, false, planned);
        await WriteManifestAsync(directory, manifest);

        var moved = new List<QuarantineItem>();
        foreach (var item in planned)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (!File.Exists(item.OriginalPath)) continue;

                // O arquivo pode ter mudado entre a análise e a confirmação.
                var currentHash = await HashAsync(item.OriginalPath, cancellationToken);
                if (!string.Equals(currentHash, item.Hash, StringComparison.OrdinalIgnoreCase))
                {
                    AppLog.Warn($"Quarentena: {item.OriginalPath} mudou desde a análise; ignorado.");
                    continue;
                }

                var target = UniquePath(item.QuarantinedPath);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Move(item.OriginalPath, target);
                moved.Add(item with { QuarantinedPath = target });
            }
            catch (Exception ex)
            {
                AppLog.Warn($"Quarentena: falha ao mover {item.OriginalPath}: {ex.Message}");
            }
        }

        manifest = manifest with { Complete = true, Items = moved };
        await WriteManifestAsync(directory, manifest);
        if (moved.Count == 0) Directory.Delete(directory, true);
        return new QuarantineBatch(directory, manifest);
    }, cancellationToken);

    public static async Task<IReadOnlyList<QuarantineBatch>> ListBatchesAsync()
    {
        if (!Directory.Exists(AppPaths.QuarantineRoot)) return Array.Empty<QuarantineBatch>();
        var batches = new List<QuarantineBatch>();
        foreach (var directory in Directory.EnumerateDirectories(AppPaths.QuarantineRoot))
        {
            try
            {
                var manifest = await JsonFile.ReadAsync<QuarantineManifest>(Path.Combine(directory, "manifest.json"));
                if (manifest is not null) batches.Add(new QuarantineBatch(directory, manifest));
            }
            catch (Exception ex)
            {
                AppLog.Warn($"Quarentena ilegível em {directory}: {ex.Message}");
            }
        }
        return batches.OrderByDescending(batch => batch.Manifest.CreatedAt).ToArray();
    }

    public static Task<int> RestoreAsync(QuarantineBatch batch, CancellationToken cancellationToken = default) =>
        Task.Run(() =>
        {
            var restored = 0;
            foreach (var item in batch.Manifest.Items)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    if (!File.Exists(item.QuarantinedPath) || File.Exists(item.OriginalPath)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(item.OriginalPath)!);
                    File.Move(item.QuarantinedPath, item.OriginalPath);
                    restored++;
                }
                catch (Exception ex)
                {
                    AppLog.Warn($"Quarentena: falha ao restaurar {item.OriginalPath}: {ex.Message}");
                }
            }

            var remaining = batch.Manifest.Items.Count(item => File.Exists(item.QuarantinedPath));
            if (remaining == 0) Directory.Delete(batch.Directory, true);
            return restored;
        }, cancellationToken);

    public static Task PurgeAsync(QuarantineBatch batch) => Task.Run(() =>
    {
        if (Directory.Exists(batch.Directory)) Directory.Delete(batch.Directory, true);
    });

    private static async Task<string> HashAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            1 << 20, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexString(hash);
    }

    private static DateTime SafeLastWrite(string path)
    {
        try { return File.GetLastWriteTimeUtc(path); }
        catch { return DateTime.MaxValue; }
    }

    /// <summary>Evita colisão de caminho relativo sem descartar o arquivo em silêncio.</summary>
    private static string UniquePath(string path)
    {
        if (!File.Exists(path)) return path;
        var directory = Path.GetDirectoryName(path)!;
        var name = Path.GetFileNameWithoutExtension(path);
        var extension = Path.GetExtension(path);
        for (var index = 1; ; index++)
        {
            var candidate = Path.Combine(directory, $"{name} ({index}){extension}");
            if (!File.Exists(candidate)) return candidate;
        }
    }

    private static Task WriteManifestAsync(string directory, QuarantineManifest manifest) =>
        JsonFile.WriteAtomicAsync(Path.Combine(directory, "manifest.json"), manifest);
}
