using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace Lunyx.App;

public sealed record ProcessResult(int ExitCode, string Output, string Error)
{
    public bool Success => ExitCode == 0;
}

public static class ProcessRunner
{
    /// <summary>
    /// Ferramentas de console do Windows (sc, powercfg, netsh, schtasks) escrevem na
    /// página de código OEM do sistema, não em UTF-8.
    /// </summary>
    public static Encoding ConsoleEncoding { get; } = CreateConsoleEncoding();

    public static async Task<ProcessResult> RunAsync(string fileName, IEnumerable<string> arguments,
        CancellationToken cancellationToken = default)
    {
        var (exitCode, output, error) = await RunBytesAsync(fileName, arguments, cancellationToken);
        return new ProcessResult(exitCode, ConsoleEncoding.GetString(output), error);
    }

    public static async Task<(int ExitCode, byte[] Output, string Error)> RunBytesAsync(
        string fileName, IEnumerable<string> arguments, CancellationToken cancellationToken = default)
    {
        var startInfo = new ProcessStartInfo(fileName)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardErrorEncoding = ConsoleEncoding
        };
        foreach (var argument in arguments) startInfo.ArgumentList.Add(argument);

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Não foi possível iniciar {fileName}.");
        var outputTask = ReadAllBytesAsync(process.StandardOutput.BaseStream, cancellationToken);
        var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);
        try
        {
            await process.WaitForExitAsync(cancellationToken);
            return (process.ExitCode, await outputTask, await errorTask);
        }
        finally
        {
            // Cancelar a espera não encerra o processo filho; DISM/takeown continuariam rodando.
            if (cancellationToken.IsCancellationRequested)
            {
                try { if (!process.HasExited) process.Kill(true); } catch { }
            }
        }
    }

    private static async Task<byte[]> ReadAllBytesAsync(Stream stream, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, cancellationToken);
        return buffer.ToArray();
    }

    private static Encoding CreateConsoleEncoding()
    {
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
        }
        catch
        {
            return Encoding.UTF8;
        }
    }
}
