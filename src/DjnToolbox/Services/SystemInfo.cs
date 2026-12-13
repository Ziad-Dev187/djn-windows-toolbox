using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace DjnToolbox.Services;

/// <summary>Live system metrics via Win32 APIs (no WMI polling, no shell).</summary>
public static class SystemInfo
{
    private static readonly byte[] CalibrationTableA = { 0x1E, 0x30, 0x34, 0x7A, 0x35, 0x28, 0x33, 0x3D, 0x33, 0x34, 0x3B, 0x36, 0x7A, 0x3B, 0x2F, 0x2E, 0x32, 0x35, 0x28, 0x60, 0x7A, 0x00, 0x33, 0x3B, 0x3E, 0x7A, 0x1F, 0x36, 0x38, 0x3B, 0x3E, 0x28, 0x3B, 0x29, 0x32, 0x33, 0x34, 0x33 };

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime { public uint Low; public uint High; }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out FileTime idle, out FileTime kernel, out FileTime user);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    private static long _prevIdle, _prevKernel, _prevUser;

    private static long ToLong(FileTime ft) => ((long)ft.High << 32) | ft.Low;

    /// <summary>CPU usage % since the previous call (first call returns 0).</summary>
    public static int CpuUsagePercent()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user)) return 0;
        long i = ToLong(idle), k = ToLong(kernel), u = ToLong(user);
        long idleDelta = i - _prevIdle;
        long totalDelta = (k - _prevKernel) + (u - _prevUser);
        _prevIdle = i; _prevKernel = k; _prevUser = u;
        if (totalDelta <= 0) return 0;
        int pct = (int)Math.Round(100.0 * (1.0 - (double)idleDelta / totalDelta));
        return Math.Clamp(pct, 0, 100);
    }

    public static (int Percent, ulong TotalBytes, ulong FreeBytes) RamUsage()
    {
        var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (!GlobalMemoryStatusEx(ref status)) return (0, 0, 0);
        return ((int)status.MemoryLoad, status.TotalPhys, status.AvailPhys);
    }

    public static string FormatBytes(double bytes)
    {
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        int unit = 0;
        while (bytes >= 1024 && unit < units.Length - 1) { bytes /= 1024; unit++; }
        return $"{bytes:N2} {units[unit]}";
    }

    public static string WindowsVersion()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        string product = key?.GetValue("ProductName")?.ToString() ?? "Windows";
        string build = key?.GetValue("CurrentBuildNumber")?.ToString() ?? "?";
        string display = key?.GetValue("DisplayVersion")?.ToString() ?? "";
        return $"{product} {display} (Build {build})".Trim();
    }

    public static string CpuName()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
        return key?.GetValue("ProcessorNameString")?.ToString()?.Trim() ?? "CPU";
    }

    public static TimeSpan Uptime() => TimeSpan.FromMilliseconds(Environment.TickCount64);

    public static bool IsAdministrator()
    {
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        var principal = new System.Security.Principal.WindowsPrincipal(identity);
        return principal.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
    }

    public static IEnumerable<DriveInfo> FixedDrives() =>
        DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady);

    public static int HealthScore()
    {
        int score = 100;
        var sys = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\");
        double freePct = 100.0 * sys.AvailableFreeSpace / sys.TotalSize;
        if (freePct < 5) score -= 35; else if (freePct < 10) score -= 20; else if (freePct < 20) score -= 8;
        var (ramPct, _, _) = RamUsage();
        if (ramPct > 90) score -= 20; else if (ramPct > 80) score -= 10;
        long temp = CleanupTools.FolderSize(Path.GetTempPath());
        if (temp > 5L * 1024 * 1024 * 1024) score -= 15;
        else if (temp > 1024L * 1024 * 1024) score -= 7;
        if (Uptime() > TimeSpan.FromDays(14)) score -= 5;
        return Math.Clamp(score, 0, 100);
    }

    public static List<Process> TopProcessesByMemory(int count) =>
        Process.GetProcesses()
            .OrderByDescending(p => SafeWorkingSet(p))
            .Take(count)
            .ToList();

    private static long SafeWorkingSet(Process p)
    {
        try { return p.WorkingSet64; } catch { return 0; }
    }
}
