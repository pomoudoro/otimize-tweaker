using System.IO;

namespace Lunyx.App;

/// <summary>Serializa o acesso entre processos aos arquivos de estado do Lunyx.</summary>
public sealed class FileLock : IDisposable
{
    private readonly FileStream _stream;

    private FileLock(FileStream stream) => _stream = stream;

    public static async Task<FileLock> AcquireAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        AppPaths.EnsureDirectories();
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var stream = new FileStream(AppPaths.LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite,
                    FileShare.None, 1, FileOptions.None);
                return new FileLock(stream);
            }
            catch (IOException) when (DateTime.UtcNow < deadline)
            {
                await Task.Delay(100, cancellationToken);
            }
        }
    }

    public void Dispose() => _stream.Dispose();
}
