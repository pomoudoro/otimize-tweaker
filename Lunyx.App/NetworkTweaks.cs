using Microsoft.Win32;

namespace Lunyx.App;

public static class NetworkTweaks
{
    private const string InterfacesKey = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces";

    public static IReadOnlyList<string> GetActiveInterfaceIds()
    {
        var result = new List<string>();
        try
        {
            using var root = Registry.LocalMachine.OpenSubKey(InterfacesKey);
            if (root is null) return result;
            foreach (var id in root.GetSubKeyNames())
            {
                using var key = root.OpenSubKey(id);
                if (key is null) continue;
                var gateways = ReadStrings(key.GetValue("DefaultGateway"));
                if (gateways.Count == 0) gateways = ReadStrings(key.GetValue("DhcpDefaultGateway"));
                if (gateways.Count == 0) continue;
                result.Add(id);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("Falha ao enumerar interfaces de rede: " + ex.Message);
        }
        return result;
    }

    public static IReadOnlyList<TweakDefinition> BuildInterfaceTweaks()
    {
        var tweaks = new List<TweakDefinition>();
        foreach (var id in GetActiveInterfaceIds())
        {
            var label = InterfaceLabel(id);
            tweaks.Add(new TweakDefinition("session.net.ack." + id,
                $"Nagle: ACK imediato · {label}", "Rede",
                "TcpAckFrequency = 1 na interface ativa. Reduz o atraso de ACK; afeta toda a rede enquanto a sessão durar.",
                ChangeKind.RegistryValue, ChangeScope.TemporarySession, ChangeReversibility.Reversible,
                new RegistryTweakPayload("HKLM", $@"{InterfacesKey}\{id}", "TcpAckFrequency",
                    RegistryValueKind.DWord, 1), TweakEvidence.Situational));

            tweaks.Add(new TweakDefinition("session.net.nodelay." + id,
                $"Nagle: sem atraso · {label}", "Rede",
                "TCPNoDelay = 1 na interface ativa. Envia pacotes pequenos imediatamente.",
                ChangeKind.RegistryValue, ChangeScope.TemporarySession, ChangeReversibility.Reversible,
                new RegistryTweakPayload("HKLM", $@"{InterfacesKey}\{id}", "TCPNoDelay",
                    RegistryValueKind.DWord, 1), TweakEvidence.Situational));
        }
        return tweaks;
    }

    public static string DescribeActiveInterfaces()
    {
        var ids = GetActiveInterfaceIds();
        if (ids.Count == 0) return "Nenhuma interface ativa com gateway padrão.";
        return string.Join("\n", ids.Select(id => "• " + InterfaceLabel(id)));
    }

    private static string InterfaceLabel(string id)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey($@"{InterfacesKey}\{id}");
            var ip = key?.GetValue("DhcpIPAddress")?.ToString();
            if (string.IsNullOrWhiteSpace(ip)) ip = ReadStrings(key?.GetValue("IPAddress")).FirstOrDefault();
            return string.IsNullOrWhiteSpace(ip) ? ShortId(id) : ip;
        }
        catch
        {
            return ShortId(id);
        }
    }

    private static string ShortId(string id) => id[..Math.Min(8, id.Length)];

    private static List<string> ReadStrings(object? value) => value switch
    {
        string text when !string.IsNullOrWhiteSpace(text) => new List<string> { text },
        string[] array => array.Where(item => !string.IsNullOrWhiteSpace(item)).ToList(),
        _ => new List<string>()
    };
}
