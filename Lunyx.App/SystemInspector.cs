using Microsoft.Win32;
using System.Diagnostics;
using System.Runtime.InteropServices;

using System.IO;

namespace Lunyx.App;

public static class SystemInspector
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private class MemoryStatus
    {
        public uint Length = (uint)Marshal.SizeOf<MemoryStatus>();
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailablePhys;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx([In, Out] MemoryStatus buffer);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out long idleTime, out long kernelTime, out long userTime);

    public static async Task<SystemSnapshot> CaptureAsync(CancellationToken cancellationToken = default)
    {
        // O WMI é a parte lenta; roda em paralelo com a leitura dos monitores.
        var hardwareTask = HardwareAuditService.CaptureAsync(cancellationToken);
        var displays = DisplayAuditService.Audit();
        var hardware = await hardwareTask;
        return await Task.Run(() => CaptureCore(displays, hardware), cancellationToken);
    }

    private static SystemSnapshot CaptureCore(IReadOnlyList<DisplayAudit> displays, HardwareAudit hardware)
    {
        var cpuName = ReadRegistryString(Registry.LocalMachine, @"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString");
        var windowsName = ReadRegistryString(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "ProductName") ?? "Windows";
        var displayVersion = ReadRegistryString(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "DisplayVersion") ?? "—";
        var build = ReadRegistryString(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuild") ?? "—";
        var gpu = FindGpuName();
        var memory = new MemoryStatus();
        GlobalMemoryStatusEx(memory);
        var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!);
        var processes = Process.GetProcesses();
        try
        {
            var top = processes.Select(p =>
                {
                    try { return (Name: p.ProcessName, Memory: p.WorkingSet64); }
                    catch { return (Name: "", Memory: 0L); }
                })
                .Where(p => !string.IsNullOrWhiteSpace(p.Name))
                .OrderByDescending(p => p.Memory).Take(7)
                .Select(p => $"{p.Name} — {p.Memory / 1024d / 1024d:F0} MB").ToArray();
            var startupCount = CountStartupEntries();
            var powerPlan = ReadPowerPlan();
            var cpuLoad = ReadCpuLoad();
            var version = Environment.OSVersion.Version;
            var isWin10 = version.Major == 10 && version.Build < 22000;
            return new SystemSnapshot
            {
                WindowsName = windowsName, WindowsVersion = displayVersion, Build = build,
                CpuName = string.IsNullOrWhiteSpace(cpuName) ? "Não identificado" : cpuName.Trim(),
                LogicalProcessors = Environment.ProcessorCount, CpuLoadPercent = cpuLoad,
                TotalRamGb = memory.TotalPhys / 1073741824d, AvailableRamGb = memory.AvailablePhys / 1073741824d,
                GpuName = gpu, SystemDrive = drive.Name.TrimEnd('\\'),
                DriveTotalGb = drive.TotalSize / 1073741824d, DriveFreeGb = drive.AvailableFreeSpace / 1073741824d,
                StartupEntryCount = startupCount, PowerPlan = powerPlan, RunningProcessCount = processes.Length,
                TopProcesses = top, IsWindows10 = isWin10,
                IsWindows10EndOfSupport = isWin10 && DateTime.Today >= new DateTime(2025, 10, 14),
                Displays = displays, Hardware = hardware
            };
        }
        finally
        {
            foreach (var process in processes) process.Dispose();
        }
    }

    private static string? ReadRegistryString(RegistryKey root, string path, string value)
    {
        try { using var key = root.OpenSubKey(path); return key?.GetValue(value)?.ToString(); }
        catch { return null; }
    }

    private static string FindGpuName()
    {
        const string path = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(path);
            if (key == null) return "Não identificado";
            foreach (var name in key.GetSubKeyNames().Where(n => n.Length == 4 && n.All(char.IsDigit)).OrderBy(n => n))
            {
                using var sub = key.OpenSubKey(name);
                var desc = sub?.GetValue("DriverDesc")?.ToString();
                if (!string.IsNullOrWhiteSpace(desc)) return desc;
            }
        }
        catch { }
        return "Não identificado";
    }

    private static int CountStartupEntries()
    {
        var count = 0;
        foreach (var path in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run" })
        {
            try { using var key = Registry.LocalMachine.OpenSubKey(path); count += key?.ValueCount ?? 0; } catch { }
        }
        try { using var key = Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run"); count += key?.ValueCount ?? 0; } catch { }
        foreach (var folder in new[] { Environment.GetFolderPath(Environment.SpecialFolder.Startup), Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup) })
        {
            try { if (Directory.Exists(folder)) count += Directory.EnumerateFiles(folder).Count(); } catch { }
        }
        return count;
    }

    private static string ReadPowerPlan()
    {
        try
        {
            var info = new ProcessStartInfo("powercfg.exe", "/getactivescheme")
            {
                UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true,
                StandardOutputEncoding = ProcessRunner.ConsoleEncoding
            };
            using var process = Process.Start(info);
            var output = process?.StandardOutput.ReadToEnd() ?? "";
            process?.WaitForExit(2000);
            var colon = output.IndexOf(':');
            return colon >= 0 ? output[(colon + 1)..].Trim() : "Não identificado";
        }
        catch { return "Não identificado"; }
    }

    private static double ReadCpuLoad()
    {
        if (!GetSystemTimes(out var idle1, out var kernel1, out var user1)) return 0;
        Thread.Sleep(350);
        if (!GetSystemTimes(out var idle2, out var kernel2, out var user2)) return 0;
        var idle = idle2 - idle1;
        var total = (kernel2 - kernel1) + (user2 - user1);
        return total <= 0 ? 0 : Math.Clamp((1d - (double)idle / total) * 100d, 0, 100);
    }
}