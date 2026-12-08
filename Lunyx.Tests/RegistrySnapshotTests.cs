using Lunyx.App;
using Microsoft.Win32;

namespace Lunyx.Tests;

public class RegistrySnapshotTests
{
    [Fact]
    public void Dword_roundtrip_preserves_unsigned_bits()
    {
        var encoded = RegistryValueSnapshot.Encode(RegistryValueKind.DWord, unchecked((int)0xFFFFFFFF));
        Assert.Equal("4294967295", encoded);
        Assert.Equal(unchecked((int)0xFFFFFFFF), RegistryValueSnapshot.Decode(RegistryValueKind.DWord, encoded));
    }

    [Fact]
    public void Multi_string_and_binary_roundtrip()
    {
        var multi = new[] { "um", "dois" };
        var multiEncoded = RegistryValueSnapshot.Encode(RegistryValueKind.MultiString, multi);
        Assert.Equal(multi, RegistryValueSnapshot.Decode(RegistryValueKind.MultiString, multiEncoded));

        var binary = new byte[] { 1, 2, 3, 250 };
        var binaryEncoded = RegistryValueSnapshot.Encode(RegistryValueKind.Binary, binary);
        Assert.Equal(binary, RegistryValueSnapshot.Decode(RegistryValueKind.Binary, binaryEncoded));
    }

    [Fact]
    public void Capture_reports_missing_value_and_missing_key()
    {
        using var sandbox = new SandboxKey();
        using var key = Registry.CurrentUser.CreateSubKey(sandbox.Path);
        key.SetValue("existente", "abc", RegistryValueKind.String);

        var present = RegistryValueSnapshot.Capture("HKCU", sandbox.Path, "existente");
        Assert.True(present.KeyExisted);
        Assert.True(present.Exists);
        Assert.Contains("abc", present.Canonical);

        var missingValue = RegistryValueSnapshot.Capture("HKCU", sandbox.Path, "nao-existe");
        Assert.True(missingValue.KeyExisted);
        Assert.False(missingValue.Exists);

        var missingKey = RegistryValueSnapshot.Capture("HKCU", sandbox.Path + @"\nada", "x");
        Assert.False(missingKey.KeyExisted);
        Assert.False(missingKey.Exists);
    }

    [Fact]
    public void Apply_restores_original_value()
    {
        using var sandbox = new SandboxKey();
        using (var key = Registry.CurrentUser.CreateSubKey(sandbox.Path))
            key.SetValue("valor", "original", RegistryValueKind.String);

        var snapshot = RegistryValueSnapshot.Capture("HKCU", sandbox.Path, "valor");
        using (var key = Registry.CurrentUser.OpenSubKey(sandbox.Path, writable: true))
            key!.SetValue("valor", "alterado", RegistryValueKind.String);

        snapshot.Apply();

        using var check = Registry.CurrentUser.OpenSubKey(sandbox.Path);
        Assert.Equal("original", check!.GetValue("valor"));
    }
}
