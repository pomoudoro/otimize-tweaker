using System.IO;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace Lunyx.App;

public sealed record StartupEntry(string Name, string Command, string Hive, string KeyPath, bool RequiresAdmin)
{
    public string Display => $"{Name}  →  {Command}";
}

public static class StartupService
{
    public static IReadOnlyList<StartupEntry> ReadRunEntries()
    {
        var entries = new List<StartupEntry>();
        Read(Registry.CurrentUser, "HKCU", @"Software\Microsoft\Windows\CurrentVersion\Run", false, entries);
        Read(Registry.LocalMachine, "HKLM", @"Software\Microsoft\Windows\CurrentVersion\Run", true, entries);
        Read(Registry.LocalMachine, "HKLM", @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", true, entries);
        return entries.OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public static IReadOnlyList<string> ReadStartupFolderFiles()
    {
        var folders = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Startup),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup)
        };
        return folders.Where(Directory.Exists)
            .SelectMany(folder => Directory.GetFiles(folder))
            .ToArray();
    }

    public static TweakDefinition BuildDisableTweak(StartupEntry entry)
    {
        var id = Convert.ToHexString(SHA256.HashData(
            Encoding.UTF8.GetBytes(entry.Hive + entry.KeyPath + entry.Name)))[..12];
        return new TweakDefinition("startup.disable." + id,
            "Desativar da inicialização: " + entry.Name, "Inicialização",
            "Remove o valor de inicialização com backup; restaure individualmente pelo histórico.",
            ChangeKind.RegistryValue, ChangeScope.Permanent, ChangeReversibility.Reversible,
            new RegistryTweakPayload(entry.Hive, entry.KeyPath, entry.Name,
                RegistryValueKind.String, "", Remove: true));
    }

    private static void Read(RegistryKey root, string hive, string keyPath, bool requiresAdmin,
        List<StartupEntry> entries)
    {
        try
        {
            using var key = root.OpenSubKey(keyPath);
            if (key is null) return;
            foreach (var name in key.GetValueNames())
                entries.Add(new StartupEntry(name, key.GetValue(name)?.ToString() ?? "",
                    hive, keyPath, requiresAdmin));
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Falha ao ler inicialização {hive}\\{keyPath}: {ex.Message}");
        }
    }
}
