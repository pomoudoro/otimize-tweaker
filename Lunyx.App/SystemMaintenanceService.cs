using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Lunyx.App;

public enum MaintenanceRisk { Reversible, Irreversible }

public sealed record MaintenanceOptions(bool ResetBase = false);

public sealed record MaintenanceScan(
    string Id,
    string Name,
    string Description,
    string Warning,
    MaintenanceRisk Risk,
    bool CanRun,
    string ActionLabel,
    string State)
{
    public string RiskLabel => Risk == MaintenanceRisk.Irreversible ? "IRREVERSÍVEL" : "ALTERNÁVEL";
}

public sealed record MaintenanceResult(bool Success, string Message, ChangeEntry? Entry);

public interface ISystemMaintenanceAction
{
    string Id { get; }
    Task<MaintenanceScan> ScanAsync(CancellationToken cancellationToken = default);
    Task<MaintenanceResult> ExecuteAsync(MaintenanceOptions options, CancellationToken cancellationToken = default);
}

public sealed class SystemMaintenanceService
{
    private readonly IReadOnlyList<ISystemMaintenanceAction> _actions = new ISystemMaintenanceAction[]
    {
        new RecycleBinAction(),
        new HibernationAction(),
        new ReservedStorageAction(),
        new DismCleanupAction(),
        new WindowsOldAction()
    };

    public async Task<IReadOnlyList<MaintenanceScan>> ScanAllAsync(CancellationToken cancellationToken = default)
    {
        var results = new List<MaintenanceScan>();
        foreach (var action in _actions)
        {
            try { results.Add(await action.ScanAsync(cancellationToken)); }
            catch (Exception ex)
            {
                results.Add(new MaintenanceScan(action.Id, action.Id, "", "", MaintenanceRisk.Reversible,
                    false, "Indisponível", "Falha ao analisar: " + ex.Message));
            }
        }
        return results;
    }

    public async Task<MaintenanceResult> ExecuteAsync(string id, MaintenanceOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var action = _actions.FirstOrDefault(candidate => candidate.Id == id)
            ?? throw new ArgumentException($"Ação de manutenção desconhecida: {id}");
        var result = await action.ExecuteAsync(options ?? new MaintenanceOptions(), cancellationToken);
        if (result.Entry is not null) await ChangeLedger.AddAsync(result.Entry);
        return result;
    }

    internal static async Task<ChangeEntry> RecordAsync(string action, ChangeReversibility reversibility,
        string originalState, string appliedState, string details, CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        var entry = new ChangeEntry
        {
            Action = action,
            Category = "Manutenção do sistema",
            Scope = ChangeScope.Permanent,
            Reversibility = reversibility,
            Kind = ChangeKind.Informational,
            OriginalState = originalState,
            AppliedState = appliedState,
            State = ChangeStatus.Applied,
            Details = details
        };
        return entry;
    }
}

public sealed class RecycleBinAction : ISystemMaintenanceAction
{
    public string Id => "recycle-bin";
    public Task<MaintenanceScan> ScanAsync(CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        var (items, bytes) = RecycleBinNative.Query();
        var canRun = items > 0;
        return new MaintenanceScan(Id, "Lixeira",
            "Esvazia a Lixeira de todos os drives do usuário.",
            "Exclusão permanente: os arquivos não podem ser recuperados pelo Lunyx.",
            MaintenanceRisk.Irreversible, canRun, "Esvaziar",
            $"{items} item(ns), {bytes / 1024d / 1024d:F1} MB");
    }, cancellationToken);

    public Task<MaintenanceResult> ExecuteAsync(MaintenanceOptions options, CancellationToken cancellationToken = default) =>
        Task.Run(async () =>
        {
            var (items, bytes) = RecycleBinNative.Query();
            RecycleBinNative.Empty();
            var entry = await SystemMaintenanceService.RecordAsync("Esvaziar a Lixeira",
                ChangeReversibility.Irreversible, $"{items} item(ns), {bytes / 1024d / 1024d:F1} MB",
                "Lixeira esvaziada", "Exclusão permanente. Não há restauração pelo Lunyx.");
            return new MaintenanceResult(true, $"Lixeira esvaziada: {items} item(ns), {bytes / 1024d / 1024d:F1} MB liberados.", entry);
        }, cancellationToken);
}

public sealed class HibernationAction : ISystemMaintenanceAction
{
    public string Id => "hibernation";

    public Task<MaintenanceScan> ScanAsync(CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        var enabled = ReadEnabled();
        var elevated = ElevationService.IsElevated;
        var size = "";
        try
        {
            var file = new FileInfo(Path.Combine(Path.GetPathRoot(Environment.SystemDirectory)!, "hiberfil.sys"));
            if (file.Exists) size = $" · hiberfil.sys {file.Length / 1024d / 1024d / 1024d:F2} GB";
        }
        catch { }
        return new MaintenanceScan(Id, "Hibernação",
            "Alterna a hibernação; desligada, remove o hiberfil.sys e quebra o Fast Startup.",
            "Reversível pelo mesmo botão, mas exige reinício para consolidar o Fast Startup.",
            MaintenanceRisk.Reversible, elevated, enabled ? "Desativar" : "Reativar",
            (enabled ? "Ativada" : "Desativada") + size + (elevated ? "" : " · requer administrador"));
    }, cancellationToken);

    public Task<MaintenanceResult> ExecuteAsync(MaintenanceOptions options, CancellationToken cancellationToken = default) =>
        Task.Run(async () =>
        {
            var before = ReadEnabled();
            var target = !before;
            var result = await ProcessRunner.RunAsync("powercfg.exe",
                new[] { "/h", target ? "on" : "off" }, cancellationToken);
            if (!result.Success)
                return new MaintenanceResult(false, "powercfg /h falhou: " + result.Error.Trim(), null);

            var after = ReadEnabled();
            var entry = await SystemMaintenanceService.RecordAsync(
                "Hibernação " + (target ? "reativada" : "desativada"),
                ChangeReversibility.NotApplicable, $"hibernação={before}", $"hibernação={after}",
                "Alternável pelo painel de manutenção (powercfg /h on|off).");
            return new MaintenanceResult(true, $"Hibernação {(target ? "reativada" : "desativada")}.", entry);
        }, cancellationToken);

    private static bool ReadEnabled()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Power");
            var value = key?.GetValue("HibernateEnabled");
            return value is int number && number != 0;
        }
        catch { return false; }
    }

    public static string[] BuildArguments(bool enable) => new[] { "/h", enable ? "on" : "off" };
}

public sealed class ReservedStorageAction : ISystemMaintenanceAction
{
    public string Id => "reserved-storage";

    public Task<MaintenanceScan> ScanAsync(CancellationToken cancellationToken = default) => Task.Run(async () =>
    {
        var elevated = ElevationService.IsElevated;
        if (!elevated)
            return new MaintenanceScan(Id, "Reserved Storage",
                "Reserva do Windows para updates e componentes (~7 GB por padrão).",
                "Liberar exige administrador. O Windows volta a reservar espaço quando precisar.",
                MaintenanceRisk.Reversible, false, "Liberar", "Requer administrador");

        var result = await ProcessRunner.RunAsync("dism.exe",
            new[] { "/online", "/get-reservedstoragestate" }, cancellationToken);
        var enabled = ParseState(result.Output);
        return new MaintenanceScan(Id, "Reserved Storage",
            "Reserva do Windows para updates e componentes (~7 GB por padrão).",
            "Liberar exige administrador. O Windows volta a reservar espaço quando precisar.",
            MaintenanceRisk.Reversible, enabled is not null, enabled == true ? "Liberar" : "Reativar",
            enabled switch { true => "Ativado", false => "Desativado", _ => "Estado desconhecido: " + result.Output.Trim() });
    }, cancellationToken);

    public Task<MaintenanceResult> ExecuteAsync(MaintenanceOptions options, CancellationToken cancellationToken = default) =>
        Task.Run(async () =>
        {
            var query = await ProcessRunner.RunAsync("dism.exe",
                new[] { "/online", "/get-reservedstoragestate" }, cancellationToken);
            var enabled = ParseState(query.Output);
            if (enabled is null)
                return new MaintenanceResult(false,
                    "Não foi possível ler o estado do Reserved Storage: " + query.Output.Trim(), null);
            var target = enabled != true;
            var arguments = BuildArguments(target);
            var result = await ProcessRunner.RunAsync("dism.exe", arguments, cancellationToken);
            if (!result.Success)
                return new MaintenanceResult(false, "DISM falhou: " + (result.Error + result.Output).Trim(), null);

            var entry = await SystemMaintenanceService.RecordAsync(
                "Reserved Storage " + (target ? "ativado" : "liberado"),
                ChangeReversibility.NotApplicable, $"reserved={enabled}", $"reserved={target}",
                "Alternável pelo painel de manutenção (DISM /Set-ReservedStorageState).");
            return new MaintenanceResult(true,
                $"Reserved Storage {(target ? "ativado" : "liberado")}.", entry);
        }, cancellationToken);

    public static string[] BuildArguments(bool enable) => new[]
    {
        "/online", "/set-reservedstoragestate", enable ? "/state:enabled" : "/state:disabled"
    };

    private static bool? ParseState(string output)
    {
        var lower = output.ToLowerInvariant();
        if (lower.Contains("disabled") || lower.Contains("desativad") || lower.Contains("desabilitad")) return false;
        if (lower.Contains("enabled") || lower.Contains("ativad") || lower.Contains("habilitad")) return true;
        return null;
    }
}

public sealed class DismCleanupAction : ISystemMaintenanceAction
{
    public string Id => "dism-cleanup";

    public Task<MaintenanceScan> ScanAsync(CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        var elevated = ElevationService.IsElevated;
        return new MaintenanceScan(Id, "Limpeza do Component Store (DISM)",
            "Remove componentes substituídos do WinSxS. Com /ResetBase, também impede desinstalar updates.",
            "/ResetBase é irreversível para updates. Pode levar vários minutos; exige administrador.",
            MaintenanceRisk.Irreversible, elevated, "Executar limpeza",
            elevated ? "Pronto para executar" : "Requer administrador");
    }, cancellationToken);

    public Task<MaintenanceResult> ExecuteAsync(MaintenanceOptions options, CancellationToken cancellationToken = default) =>
        Task.Run(async () =>
        {
            var arguments = BuildArguments(options.ResetBase);
            var result = await ProcessRunner.RunAsync("dism.exe", arguments, cancellationToken);
            if (!result.Success)
                return new MaintenanceResult(false, "DISM falhou: " + (result.Error + result.Output).Trim(), null);

            var entry = await SystemMaintenanceService.RecordAsync(
                "Limpeza do Component Store" + (options.ResetBase ? " (ResetBase)" : ""),
                ChangeReversibility.Irreversible,
                "Antes da limpeza",
                "Componentes substituídos removidos" + (options.ResetBase ? "; updates não podem ser desinstalados" : ""),
                "Executado com DISM /StartComponentCleanup" + (options.ResetBase ? " /ResetBase" : "") + ".");
            return new MaintenanceResult(true,
                "Limpeza do Component Store concluída" + (options.ResetBase ? " com ResetBase." : "."), entry);
        }, cancellationToken);

    public static string[] BuildArguments(bool resetBase)
    {
        var arguments = new List<string> { "/online", "/cleanup-image", "/startcomponentcleanup" };
        if (resetBase) arguments.Add("/resetbase");
        return arguments.ToArray();
    }
}

public sealed class WindowsOldAction : ISystemMaintenanceAction
{
    public string Id => "windows-old";

    public Task<MaintenanceScan> ScanAsync(CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        var path = Path.Combine(Path.GetPathRoot(Environment.SystemDirectory)!, "Windows.old");
        if (!Directory.Exists(path))
            return new MaintenanceScan(Id, "Windows.old",
                "Pasta do Windows anterior, criada em upgrades. Permite reverter o upgrade.",
                "Remover é irreversível e perde o rollback. Exige administrador.",
                MaintenanceRisk.Irreversible, false, "Remover", "Não existe");

        long bytes = 0;
        try
        {
            foreach (var file in SafeFileWalker.EnumerateFiles(path))
                try { bytes += new FileInfo(file).Length; } catch { }
        }
        catch { }

        return new MaintenanceScan(Id, "Windows.old",
            "Pasta do Windows anterior, criada em upgrades. Permite reverter o upgrade.",
            "Remover é irreversível e perde o rollback. Exige administrador.",
            MaintenanceRisk.Irreversible, ElevationService.IsElevated, "Remover",
            $"{bytes / 1024d / 1024d / 1024d:F2} GB em {path}" +
            (ElevationService.IsElevated ? "" : " · requer administrador"));
    }, cancellationToken);

    public Task<MaintenanceResult> ExecuteAsync(MaintenanceOptions options, CancellationToken cancellationToken = default) =>
        Task.Run(async () =>
        {
            var path = Path.Combine(Path.GetPathRoot(Environment.SystemDirectory)!, "Windows.old");
            if (!Directory.Exists(path))
                return new MaintenanceResult(false, "Windows.old não existe.", null);

            await ProcessRunner.RunAsync("takeown.exe", new[] { "/f", path, "/r", "/d", "y" }, cancellationToken);
            await ProcessRunner.RunAsync("icacls.exe",
                new[] { path, "/grant", "*S-1-5-32-544:F", "/t", "/c" }, cancellationToken);
            var result = await ProcessRunner.RunAsync("cmd.exe", new[] { "/c", "rd", "/s", "/q", path }, cancellationToken);
            if (Directory.Exists(path))
                return new MaintenanceResult(false,
                    "Não foi possível remover Windows.old: " + (result.Error + result.Output).Trim(), null);

            var entry = await SystemMaintenanceService.RecordAsync("Remover Windows.old",
                ChangeReversibility.Irreversible, path, "Removido",
                "Exclusão permanente; o rollback do último upgrade foi perdido.");
            return new MaintenanceResult(true, "Windows.old removido.", entry);
        }, cancellationToken);
}

internal static class RecycleBinNative
{
    private const uint NoConfirmation = 0x1;
    private const uint NoProgress = 0x2;
    private const uint NoSound = 0x4;

    [StructLayout(LayoutKind.Sequential)]
    private struct QueryInfo
    {
        public int Size;
        public long Bytes;
        public long Items;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? rootPath, ref QueryInfo info);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(IntPtr window, string? rootPath, uint flags);

    public static (long Items, long Bytes) Query()
    {
        var info = new QueryInfo { Size = Marshal.SizeOf<QueryInfo>() };
        var result = SHQueryRecycleBin(null, ref info);
        if (result != 0) throw new InvalidOperationException($"SHQueryRecycleBin falhou: 0x{result:X8}");
        return (info.Items, info.Bytes);
    }

    public static void Empty()
    {
        var result = SHEmptyRecycleBin(IntPtr.Zero, null, NoConfirmation | NoProgress | NoSound);
        if (result != 0) throw new InvalidOperationException($"SHEmptyRecycleBin falhou: 0x{result:X8}");
    }
}
