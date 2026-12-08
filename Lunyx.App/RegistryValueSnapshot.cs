using System.Globalization;
using System.Text.Json;
using Microsoft.Win32;

namespace Lunyx.App;

public sealed record RegistryValueSnapshot(
    string Hive,
    string KeyPath,
    string ValueName,
    bool KeyExisted,
    bool Exists,
    string Kind,
    string Data)
{
    public string Canonical => $"exists={Exists};kind={Kind};data={Data}";

    public string Friendly => Exists ? $"{Kind}={Data}" : "(não existe)";

    public static RegistryValueSnapshot Capture(string hive, string keyPath, string valueName)
    {
        using var root = OpenRoot(hive);
        using var key = root.OpenSubKey(keyPath, writable: false);
        if (key is null) return new(hive, keyPath, valueName, false, false, "", "");
        var names = key.GetValueNames();
        if (!names.Any(n => string.Equals(n, valueName, StringComparison.OrdinalIgnoreCase)))
            return new(hive, keyPath, valueName, true, false, "", "");
        var kind = key.GetValueKind(valueName);
        var value = key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        return new(hive, keyPath, valueName, true, true, kind.ToString(), Encode(kind, value));
    }

    public static RegistryValueSnapshot Describe(string hive, string keyPath, string valueName,
        RegistryValueKind kind, object data) =>
        new(hive, keyPath, valueName, true, true, kind.ToString(), Encode(kind, data));

    public void Apply()
    {
        using var root = OpenRoot(Hive);
        if (!Exists)
        {
            using (var key = root.OpenSubKey(KeyPath, writable: true))
            {
                if (key is null) return;
                key.DeleteValue(ValueName, throwOnMissingValue: false);
                if (KeyExisted || key.SubKeyCount != 0 || key.ValueCount != 0) return;
            }

            // A chave foi criada pelo tweak e ficou vazia: remove para não deixar lixo.
            root.DeleteSubKey(KeyPath, throwOnMissingSubKey: false);
            return;
        }

        using var writable = root.CreateSubKey(KeyPath, writable: true)
            ?? throw new InvalidOperationException($"Não foi possível abrir a chave {Hive}\\{KeyPath} para escrita.");
        var kind = Enum.TryParse<RegistryValueKind>(Kind, out var parsed) ? parsed : RegistryValueKind.String;
        writable.SetValue(ValueName, Decode(kind, Data), kind);
    }

    public static RegistryKey OpenRoot(string hive) => hive.ToUpperInvariant() switch
    {
        "HKCU" or "HKEY_CURRENT_USER" => Registry.CurrentUser,
        "HKLM" or "HKEY_LOCAL_MACHINE" => Registry.LocalMachine,
        "HKCR" or "HKEY_CLASSES_ROOT" => Registry.ClassesRoot,
        "HKU" or "HKEY_USERS" => Registry.Users,
        _ => throw new ArgumentException($"Hive não suportado: {hive}")
    };

    public static string Encode(RegistryValueKind kind, object? value) => kind switch
    {
        RegistryValueKind.MultiString => JsonSerializer.Serialize(value as string[] ?? Array.Empty<string>()),
        RegistryValueKind.Binary => Convert.ToBase64String(value as byte[] ?? Array.Empty<byte>()),
        RegistryValueKind.DWord => unchecked((uint)Convert.ToInt32(value, CultureInfo.InvariantCulture)).ToString(CultureInfo.InvariantCulture),
        RegistryValueKind.QWord => Convert.ToInt64(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
        RegistryValueKind.None => "",
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? ""
    };

    public static object Decode(RegistryValueKind kind, string data) => kind switch
    {
        RegistryValueKind.MultiString => JsonSerializer.Deserialize<string[]>(data) ?? Array.Empty<string>(),
        RegistryValueKind.Binary => Convert.FromBase64String(data),
        RegistryValueKind.DWord => unchecked((int)uint.Parse(data, CultureInfo.InvariantCulture)),
        RegistryValueKind.QWord => long.Parse(data, CultureInfo.InvariantCulture),
        _ => data
    };
}
