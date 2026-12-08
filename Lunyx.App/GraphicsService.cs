using Microsoft.Win32;

namespace Lunyx.App;

public static class GraphicsService
{
    public const string KeyPath = @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers";
    public const string ValueName = "HwSchMode";

    public static int? ReadHags()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(KeyPath);
            return key?.GetValue(ValueName) switch
            {
                int value => value,
                long value => (int)value,
                _ => null
            };
        }
        catch
        {
            return null;
        }
    }

    public static string DescribeHags() => ReadHags() switch
    {
        2 => "Ativado (HwSchMode = 2)",
        1 => "Desativado (HwSchMode = 1)",
        null => "Não definido (padrão do driver)",
        var value => $"Valor inesperado: {value}"
    };

    public static TweakDefinition BuildHagsTweak(bool enable) => new(
        "graphics.hags." + (enable ? "on" : "off"),
        (enable ? "Ativar" : "Desativar") + " HAGS",
        "Gráficos",
        "Hardware-Accelerated GPU Scheduling. Requer reinício; em alguns sistemas melhora, em outros piora. Meça antes/depois.",
        ChangeKind.RegistryValue, ChangeScope.Permanent, ChangeReversibility.Reversible,
        new RegistryTweakPayload("HKLM", KeyPath, ValueName, RegistryValueKind.DWord, enable ? 2 : 1));
}
