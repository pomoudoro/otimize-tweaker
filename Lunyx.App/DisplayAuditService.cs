using System.Runtime.InteropServices;

namespace Lunyx.App;

/// <summary>Estado de um monitor ativo: resolução/taxa atual versus o que o painel suporta.</summary>
public sealed record DisplayAudit(
    string Device,
    string Monitor,
    int Width,
    int Height,
    int CurrentHz,
    int MaxHzAtResolution,
    int MaxHz,
    int MaxWidth,
    int MaxHeight)
{
    public bool BelowMaxRefresh => MaxHzAtResolution > CurrentHz + 1;
    public bool BelowNativeResolution => MaxWidth > Width || MaxHeight > Height;

    public string Label => $"{Monitor} — {Width}×{Height} @ {CurrentHz} Hz";

    public string Detail => BelowMaxRefresh
        ? $"{Label} (painel suporta até {MaxHzAtResolution} Hz nesta resolução)"
        : Label;
}

/// <summary>Leitura somente-leitura do modo de vídeo atual. Não altera nada.</summary>
public static class DisplayAuditService
{
    private const int EnumCurrentSettings = -1;
    private const int DisplayDeviceAttachedToDesktop = 0x1;
    private const int DisplayDeviceMirroringDriver = 0x8;
    private const int MaxModes = 4096;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        public short SpecVersion;
        public short DriverVersion;
        public short Size;
        public short DriverExtra;
        public int Fields;
        public int PositionX;
        public int PositionY;
        public int DisplayOrientation;
        public int DisplayFixedOutput;
        public short Color;
        public short Duplex;
        public short YResolution;
        public short TrueTypeOption;
        public short Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FormName;
        public short LogPixels;
        public int BitsPerPel;
        public int PelsWidth;
        public int PelsHeight;
        public int DisplayFlags;
        public int DisplayFrequency;
        public int IcmMethod;
        public int IcmIntent;
        public int MediaType;
        public int DitherType;
        public int Reserved1;
        public int Reserved2;
        public int PanningWidth;
        public int PanningHeight;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevices(string? device, uint deviceNumber,
        ref DisplayDevice displayDevice, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string deviceName, int modeNumber, ref DevMode devMode);

    public static IReadOnlyList<DisplayAudit> Audit()
    {
        var displays = new List<DisplayAudit>();
        try
        {
            for (uint index = 0; index < 16; index++)
            {
                var device = new DisplayDevice { cb = Marshal.SizeOf<DisplayDevice>() };
                if (!EnumDisplayDevices(null, index, ref device, 0)) break;
                if ((device.StateFlags & DisplayDeviceAttachedToDesktop) == 0) continue;
                if ((device.StateFlags & DisplayDeviceMirroringDriver) != 0) continue;

                var current = NewMode();
                if (!EnumDisplaySettings(device.DeviceName, EnumCurrentSettings, ref current)) continue;

                var maxAtResolution = 0;
                var maxHz = 0;
                var maxWidth = 0;
                var maxHeight = 0;
                for (var modeIndex = 0; modeIndex < MaxModes; modeIndex++)
                {
                    var mode = NewMode();
                    if (!EnumDisplaySettings(device.DeviceName, modeIndex, ref mode)) break;
                    maxHz = Math.Max(maxHz, mode.DisplayFrequency);
                    maxWidth = Math.Max(maxWidth, mode.PelsWidth);
                    maxHeight = Math.Max(maxHeight, mode.PelsHeight);
                    if (mode.PelsWidth == current.PelsWidth && mode.PelsHeight == current.PelsHeight)
                        maxAtResolution = Math.Max(maxAtResolution, mode.DisplayFrequency);
                }

                var monitor = new DisplayDevice { cb = Marshal.SizeOf<DisplayDevice>() };
                var friendly = EnumDisplayDevices(device.DeviceName, 0, ref monitor, 0) &&
                               !string.IsNullOrWhiteSpace(monitor.DeviceString)
                    ? monitor.DeviceString.Trim()
                    : device.DeviceString.Trim();

                displays.Add(new DisplayAudit(
                    device.DeviceName,
                    string.IsNullOrWhiteSpace(friendly) ? "Monitor" : friendly,
                    current.PelsWidth, current.PelsHeight, current.DisplayFrequency,
                    maxAtResolution, maxHz, maxWidth, maxHeight));
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("Auditoria de monitores falhou: " + ex.Message);
        }
        return displays;
    }

    public static IReadOnlyList<string> BuildWarnings(IReadOnlyList<DisplayAudit> displays)
    {
        var warnings = new List<string>();
        foreach (var display in displays)
        {
            if (display.BelowMaxRefresh)
                warnings.Add(
                    $"{display.Monitor}: o painel suporta {display.MaxHzAtResolution} Hz em " +
                    $"{display.Width}×{display.Height}, mas está em {display.CurrentHz} Hz. " +
                    "Ajuste em Configurações → Sistema → Vídeo → Taxa de atualização.");
            else if (display.BelowNativeResolution)
                warnings.Add(
                    $"{display.Monitor}: resolução atual {display.Width}×{display.Height} abaixo da máxima " +
                    $"{display.MaxWidth}×{display.MaxHeight}. Confirme se é intencional (jogo costuma renderizar em resolução menor).");
        }
        return warnings;
    }

    public static string Format(DisplayAudit display) => display.Detail;

    private static DevMode NewMode() => new()
    {
        Size = (short)Marshal.SizeOf<DevMode>()
    };

    /// <summary>Resume o monitor principal para o texto do diagnóstico; vazio se não houver display.</summary>
    public static string DescribeMain(IReadOnlyList<DisplayAudit> displays) =>
        displays.Count == 0 ? "" : string.Join(" | ", displays.Select(Format));
}
