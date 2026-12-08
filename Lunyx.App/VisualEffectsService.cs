using Microsoft.Win32;

namespace Lunyx.App;

public static class VisualEffectsService
{
    public const string Category = "Efeitos visuais";

    public static IReadOnlyList<TweakDefinition> BuildPerformanceTweaks() => new[]
    {
        Reg("visual.fx", "Efeitos visuais: melhor desempenho",
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects",
            "VisualFXSetting", RegistryValueKind.DWord, 2),
        Reg("visual.mask", "Desativar sombras e transparência",
            @"Control Panel\Desktop", "UserPreferencesMask", RegistryValueKind.Binary,
            new byte[] { 0x90, 0x12, 0x03, 0x80, 0x10, 0x00, 0x00, 0x00 }),
        Reg("visual.menu", "Menu sem atraso",
            @"Control Panel\Desktop", "MenuShowDelay", RegistryValueKind.String, "0"),
        Reg("visual.minanimate", "Sem animação ao minimizar",
            @"Control Panel\Desktop\WindowMetrics", "MinAnimate", RegistryValueKind.String, "0"),
        Reg("visual.taskbar", "Sem animação na barra de tarefas",
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAnimations",
            RegistryValueKind.DWord, 0),
        Reg("visual.listview.alpha", "Sem transparência na seleção",
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ListviewAlphaSelect",
            RegistryValueKind.DWord, 0),
        Reg("visual.listview.shadow", "Sem sombra na seleção",
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ListviewShadow",
            RegistryValueKind.DWord, 0)
    };

    private static TweakDefinition Reg(string id, string name, string keyPath, string valueName,
        RegistryValueKind kind, object data) =>
        new(id, name, Category,
            "Ajuste de efeitos visuais para reduzir composição e animações.",
            ChangeKind.RegistryValue, ChangeScope.Permanent, ChangeReversibility.Reversible,
            new RegistryTweakPayload("HKCU", keyPath, valueName, kind, data));
}
