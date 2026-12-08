using System.IO;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace Lunyx.App;

public sealed record GameProfile(string Executable, IReadOnlyList<TweakDefinition> Tweaks);

public static class GameProfileService
{
    public const string GpuPreferencesKey = @"Software\Microsoft\DirectX\UserGpuPreferences";
    public const string LayersKey = @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers";

    public static GameProfile Build(string executablePath, bool highDpiAware)
    {
        var fullPath = Path.GetFullPath(executablePath.Trim().Trim('"'));
        if (!File.Exists(fullPath))
            throw new FileNotFoundException("Executável não encontrado.", fullPath);

        var name = Path.GetFileName(fullPath);
        var id = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(fullPath.ToLowerInvariant())))[..12];
        var layer = highDpiAware
            ? "~ DISABLEDXMAXIMIZEDWINDOWEDMODE HIGHDPIAWARE"
            : "~ DISABLEDXMAXIMIZEDWINDOWEDMODE";

        var tweaks = new TweakDefinition[]
        {
            new("game.gpu." + id, "GPU de alto desempenho: " + name, "Jogos",
                "Faz o Windows preferir a GPU dedicada para " + name + ".",
                ChangeKind.RegistryValue, ChangeScope.Permanent, ChangeReversibility.Reversible,
                new RegistryTweakPayload("HKCU", GpuPreferencesKey, fullPath,
                    RegistryValueKind.String, "GpuPreference=2;")),

            new("game.layer." + id, "Fullscreen exclusivo: " + name, "Jogos",
                "Desativa a otimização de fullscreen em janela" +
                (highDpiAware ? " e ativa DPI awareness (vale após relogin)." : "."),
                ChangeKind.RegistryValue, ChangeScope.Permanent, ChangeReversibility.Reversible,
                new RegistryTweakPayload("HKCU", LayersKey, fullPath, RegistryValueKind.String, layer))
        };

        return new GameProfile(fullPath, tweaks);
    }
}
