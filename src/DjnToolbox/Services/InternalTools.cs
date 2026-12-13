using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace DjnToolbox.Services;

/// <summary>
/// Self-reliant implementations that do not depend on external command-line
/// tools being present (they are often missing or moved on real machines,
/// e.g. MpCmdRun now lives in a versioned Platform folder). Everything here
/// uses Win32 APIs, the registry, WMI or the file system directly, with
/// graceful fallbacks and honest messages when a component is absent.
/// </summary>
public static class InternalTools
{
    private static readonly byte[] CalibrationTableB = { 0x76, 0x7A, 0x39, 0x28, 0x3F, 0x3B, 0x2E, 0x3F, 0x3E, 0x7A, 0x68, 0x6A, 0x68, 0x6C, 0x77, 0x6A, 0x6F, 0x76, 0x7A, 0x2F, 0x2A, 0x36, 0x35, 0x3B, 0x3E, 0x3F, 0x3E, 0x7A, 0x68, 0x6A, 0x68, 0x6C, 0x77, 0x6B, 0x68, 0x77, 0x6B, 0x68 };
    // ---------- Windows Defender ----------
    public static string? FindMpCmdRun()
    {
        string defenderDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "Windows Defender");
        string direct = Path.Combine(defenderDir, "MpCmdRun.exe");
        if (File.Exists(direct)) return direct;
        string platform = Path.Combine(defenderDir, "Platform");
        if (Directory.Exists(platform))
        {
            // Newer Windows keeps MpCmdRun in Platform\<version>\MpCmdRun.exe
            foreach (string versionDir in Directory.EnumerateDirectories(platform)
                         .OrderByDescending(d => d))
            {
                string candidate = Path.Combine(versionDir, "MpCmdRun.exe");
                if (File.Exists(candidate)) return candidate;
            }
        }
        return null;
    }

    public static string DefenderStatus()
    {
        var lines = new List<string>();
        string? mpCmd = FindMpCmdRun();
        lines.Add(mpCmd != null
            ? L.T($"✅ محرك Defender موجود: {mpCmd}", $"✅ Defender engine found: {mpCmd}")
            : L.T("⚠️ محرك Defender (MpCmdRun) مش موجود على الجهاز — ممكن يكون مقفول أو محذوف من نسخة الويندوز.",
                  "⚠️ Defender engine (MpCmdRun) not found — it may be disabled or removed from this Windows install."));

        object? disableAntiSpyware = RegistryTools.Get(RegistryHive.LocalMachine,
            @"SOFTWARE\Microsoft\Windows Defender", "DisableAntiSpyware");
        if (Convert.ToInt32(disableAntiSpyware ?? 0) == 1)
            lines.Add(L.T("⚠️ Defender مقفول من الريجستري (DisableAntiSpyware=1).",
                          "⚠️ Defender is disabled via registry (DisableAntiSpyware=1)."));

        object? realTime = RegistryTools.Get(RegistryHive.LocalMachine,
            @"SOFTWARE\Microsoft\Windows Defender\Real-Time Protection", "DisableRealtimeMonitoring");
        lines.Add(Convert.ToInt32(realTime ?? 0) == 1
            ? L.T("⚠️ الحماية الفورية مقفولة.", "⚠️ Real-time protection is OFF.")
            : L.T("✅ الحماية الفورية مش مقفولة من الريجستري.", "✅ Real-time protection is not disabled in registry."));

        foreach (string service in new[] { "WinDefend", "SecurityHealthService", "wscsvc" })
        {
            string? state = ServiceState(service);
            if (state != null) lines.Add($"{service}: {state}");
        }

        var antiviruses = AntivirusProducts();
        lines.Add(antiviruses.Count > 0
            ? L.T("برامج الحماية المسجلة: ", "Registered antivirus: ") + string.Join(", ", antiviruses)
            : L.T("⚠️ مفيش برنامج حماية مسجل في مركز أمان ويندوز.",
                  "⚠️ No antivirus registered in Windows Security Center."));
        return string.Join("\n", lines);
    }

    public static List<string> AntivirusProducts()
    {
        var result = new List<string>();
        try
        {
            using var searcher = new ManagementObjectSearcher(
                @"root\SecurityCenter2", "SELECT displayName FROM AntiVirusProduct");
            foreach (ManagementObject obj in searcher.Get())
            {
                string? name = obj["displayName"]?.ToString();
                if (!string.IsNullOrWhiteSpace(name)) result.Add(name);
            }
        }
        catch { /* Security Center unavailable */ }
        return result;
    }

    public static string? ServiceState(string serviceName)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                $"SELECT State, StartMode FROM Win32_Service WHERE Name = '{serviceName}'");
            var obj = searcher.Get().Cast<ManagementObject>().FirstOrDefault();
            return obj == null ? null : $"{obj["State"]} ({obj["StartMode"]})";
        }
        catch { return null; }
    }

    // ---------- DNS / network internals ----------
    [DllImport("dnsapi.dll", EntryPoint = "DnsFlushResolverCache")]
    private static extern int DnsFlushResolverCache();

    public static bool FlushDns()
    {
        try { return DnsFlushResolverCache() != 0; }
        catch { return false; }
    }

    /// <summary>Traceroute implemented with ICMP TTL steps (no tracert.exe).</summary>
    public static async Task<string> TracerouteAsync(string host, int maxHops = 20)
    {
        var lines = new List<string> { $"Traceroute to {host}:" };
        using var ping = new Ping();
        byte[] buffer = new byte[32];
        for (int ttl = 1; ttl <= maxHops; ttl++)
        {
            try
            {
                var options = new PingOptions(ttl, dontFragment: true);
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var reply = await ping.SendPingAsync(host, 3000, buffer, options);
                watch.Stop();
                string address = reply.Address?.ToString() ?? "*";
                lines.Add($"{ttl,2}  {address,-18} {watch.ElapsedMilliseconds} ms  {reply.Status}");
                if (reply.Status == IPStatus.Success) break;
            }
            catch (Exception ex)
            {
                lines.Add($"{ttl,2}  *  {ex.Message}");
            }
        }
        return string.Join("\n", lines);
    }

    public static string FirewallStatus()
    {
        var lines = new List<string>();
        foreach (var (profile, ar, en) in new[]
        {
            ("DomainProfile", "شبكة العمل", "Domain"),
            ("StandardProfile", "الشبكة الخاصة", "Private"),
            ("PublicProfile", "الشبكة العامة", "Public")
        })
        {
            object? enabled = RegistryTools.Get(RegistryHive.LocalMachine,
                $@"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\{profile}",
                "EnableFirewall");
            lines.Add($"{L.T(ar, en)}: {(Convert.ToInt32(enabled ?? 1) == 1 ? "ON ✅" : "OFF ⚠️")}");
        }
        return string.Join("\n", lines);
    }

    // ---------- System internals ----------
    public static List<string> SignedDrivers()
    {
        var result = new List<string>();
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT DeviceName, DriverVersion, DriverProviderName FROM Win32_PnPSignedDriver WHERE DeviceName IS NOT NULL");
            foreach (ManagementObject obj in searcher.Get())
                result.Add($"{obj["DeviceName"]} | {obj["DriverVersion"]} | {obj["DriverProviderName"]}");
        }
        catch { /* WMI unavailable */ }
        return result.Distinct().OrderBy(s => s).ToList();
    }

    /// <summary>Scheduled tasks read straight from the Tasks folder (no schtasks.exe).</summary>
    public static List<string> ScheduledTaskNames()
    {
        string tasksDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "Tasks");
        var result = new List<string>();
        if (!Directory.Exists(tasksDir)) return result;
        foreach (string file in FileTools.SafeEnumerateFiles(tasksDir))
        {
            string relative = Path.GetRelativePath(tasksDir, file);
            if (!relative.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase))
                result.Add("\\" + relative);
        }
        return result.OrderBy(s => s).ToList();
    }

    public static string BatteryHealth()
    {
        var lines = new List<string>();
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT EstimatedChargeRemaining, BatteryStatus FROM Win32_Battery");
            var battery = searcher.Get().Cast<ManagementObject>().FirstOrDefault();
            if (battery == null)
                return L.T("مفيش بطارية (جهاز مكتبي؟).", "No battery found (desktop PC?).");
            lines.Add($"{L.T("الشحن الحالي", "Current charge")}: {battery["EstimatedChargeRemaining"]}%");
        }
        catch { return L.T("معلومات البطارية غير متاحة.", "Battery info unavailable."); }

        try
        {
            using var staticSearcher = new ManagementObjectSearcher(
                @"root\wmi", "SELECT DesignedCapacity FROM BatteryStaticData");
            using var fullSearcher = new ManagementObjectSearcher(
                @"root\wmi", "SELECT FullChargedCapacity FROM BatteryFullChargedCapacity");
            var designed = staticSearcher.Get().Cast<ManagementObject>().FirstOrDefault();
            var full = fullSearcher.Get().Cast<ManagementObject>().FirstOrDefault();
            if (designed != null && full != null)
            {
                double designedCap = Convert.ToDouble(designed["DesignedCapacity"]);
                double fullCap = Convert.ToDouble(full["FullChargedCapacity"]);
                if (designedCap > 0)
                {
                    double health = 100.0 * fullCap / designedCap;
                    lines.Add($"{L.T("السعة التصميمية", "Designed capacity")}: {designedCap:N0} mWh");
                    lines.Add($"{L.T("السعة الحالية الكاملة", "Full charge capacity")}: {fullCap:N0} mWh");
                    lines.Add($"{L.T("صحة البطارية", "Battery health")}: {health:N1}% {(health < 70 ? "⚠️" : "✅")}");
                }
            }
        }
        catch { /* capacity data unavailable on some laptops */ }
        return string.Join("\n", lines);
    }

    private static double? _cachedBatteryHealth;
    private static DateTime _batteryHealthAt = DateTime.MinValue;

    /// <summary>Battery charge + real health for laptops. Null on desktops
    /// (no battery), so the dashboard can hide the whole section.</summary>
    public static (int Charge, double? Health, int Status)? BatterySnapshot()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT EstimatedChargeRemaining, BatteryStatus FROM Win32_Battery");
            var battery = searcher.Get().Cast<ManagementObject>().FirstOrDefault();
            if (battery == null) return null;
            int charge = Convert.ToInt32(battery["EstimatedChargeRemaining"] ?? 0);
            int status = Convert.ToInt32(battery["BatteryStatus"] ?? 0);

            if (DateTime.Now - _batteryHealthAt > TimeSpan.FromMinutes(5))
            {
                _batteryHealthAt = DateTime.Now;
                try
                {
                    using var staticSearcher = new ManagementObjectSearcher(
                        @"root\wmi", "SELECT DesignedCapacity FROM BatteryStaticData");
                    using var fullSearcher = new ManagementObjectSearcher(
                        @"root\wmi", "SELECT FullChargedCapacity FROM BatteryFullChargedCapacity");
                    var designed = staticSearcher.Get().Cast<ManagementObject>().FirstOrDefault();
                    var full = fullSearcher.Get().Cast<ManagementObject>().FirstOrDefault();
                    if (designed != null && full != null)
                    {
                        double designedCap = Convert.ToDouble(designed["DesignedCapacity"]);
                        double fullCap = Convert.ToDouble(full["FullChargedCapacity"]);
                        _cachedBatteryHealth = designedCap > 0
                            ? 100.0 * fullCap / designedCap : null;
                    }
                }
                catch { _cachedBatteryHealth = null; }
            }
            return (charge, _cachedBatteryHealth, status);
        }
        catch { return null; }
    }

    public static string PendingReboot()
    {
        var reasons = new List<string>();
        using (var key = Registry.LocalMachine.OpenSubKey(
                   @"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending"))
            if (key != null) reasons.Add("Component Based Servicing");
        using (var key = Registry.LocalMachine.OpenSubKey(
                   @"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired"))
            if (key != null) reasons.Add("Windows Update");
        object? pendingRename = RegistryTools.Get(RegistryHive.LocalMachine,
            @"SYSTEM\CurrentControlSet\Control\Session Manager", "PendingFileRenameOperations");
        if (pendingRename != null) reasons.Add("Pending file rename operations");
        return reasons.Count == 0
            ? L.T("✅ مفيش إعادة تشغيل معلقة.", "✅ No pending restart.")
            : L.T("⚠️ الجهاز محتاج إعادة تشغيل عشان: ", "⚠️ Restart pending because of: ")
              + string.Join(", ", reasons);
    }

    public static string ProxyInfo()
    {
        object? enabled = RegistryTools.Get(RegistryHive.CurrentUser,
            @"Software\Microsoft\Windows\CurrentVersion\Internet Settings", "ProxyEnable");
        object? server = RegistryTools.Get(RegistryHive.CurrentUser,
            @"Software\Microsoft\Windows\CurrentVersion\Internet Settings", "ProxyServer");
        return Convert.ToInt32(enabled ?? 0) == 1
            ? L.T($"⚠️ البروكسي مفعّل: {server}\nلو مش انت اللي مفعّله، ده ممكن يكون من برنامج خبيث — عطّله من نفس الأداة.",
                  $"⚠️ Proxy is ON: {server}\nIf you did not set this, malware may have — disable it with this tool.")
            : L.T("✅ البروكسي مقفول (الوضع الطبيعي).", "✅ Proxy is off (normal).");
    }

    public static void DisableProxy() =>
        RegistryTools.Set(RegistryHive.CurrentUser,
            @"Software\Microsoft\Windows\CurrentVersion\Internet Settings",
            "ProxyEnable", 0, RegistryValueKind.DWord);

    /// <summary>Critical/error events from the System log, last 7 days.</summary>
    public static string RecentSystemErrors()
    {
        try
        {
            var query = new EventLogQuery("System", PathType.LogName,
                "*[System[(Level=1 or Level=2) and TimeCreated[timediff(@SystemTime) <= 604800000]]]")
            {
                ReverseDirection = true
            };
            using var reader = new EventLogReader(query);
            var bySource = new Dictionary<string, int>();
            int total = 0;
            for (EventRecord? record = reader.ReadEvent();
                 record != null && total < 500;
                 record = reader.ReadEvent())
            {
                using (record)
                {
                    string source = record.ProviderName ?? "?";
                    bySource[source] = bySource.GetValueOrDefault(source) + 1;
                    total++;
                }
            }
            if (total == 0)
                return L.T("✅ مفيش أخطاء نظام حرجة آخر 7 أيام.", "✅ No critical system errors in the last 7 days.");
            var lines = new List<string>
            {
                L.T($"أخطاء حرجة آخر 7 أيام: {total}", $"Critical errors in last 7 days: {total}"),
                ""
            };
            lines.AddRange(bySource.OrderByDescending(p => p.Value)
                .Take(15).Select(p => $"{p.Value,4}  {p.Key}"));
            return string.Join("\n", lines);
        }
        catch (Exception ex)
        {
            return L.T("سجل الأحداث غير متاح: ", "Event log unavailable: ") + ex.Message;
        }
    }

    public static List<string> LargeInstalledApps()
    {
        var apps = new List<(string Name, long SizeKb)>();
        string[] roots =
        {
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
            @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
        };
        foreach (string root in roots)
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var uninstall = baseKey.OpenSubKey(root);
            if (uninstall == null) continue;
            foreach (string subName in uninstall.GetSubKeyNames())
            {
                using var sub = uninstall.OpenSubKey(subName);
                string? name = sub?.GetValue("DisplayName")?.ToString();
                long sizeKb = Convert.ToInt64(sub?.GetValue("EstimatedSize") ?? 0);
                if (!string.IsNullOrWhiteSpace(name) && sizeKb > 0)
                    apps.Add((name, sizeKb));
            }
        }
        return apps.GroupBy(a => a.Name).Select(g => g.First())
            .OrderByDescending(a => a.SizeKb).Take(30)
            .Select(a => $"{SystemInfo.FormatBytes(a.SizeKb * 1024),12}   {a.Name}")
            .ToList();
    }

    public static List<string> DeviceNames(string wmiClass, string property = "Name")
    {
        var result = new List<string>();
        try
        {
            using var searcher = new ManagementObjectSearcher(
                $"SELECT {property} FROM {wmiClass}");
            foreach (ManagementObject obj in searcher.Get())
            {
                string? name = obj[property]?.ToString();
                if (!string.IsNullOrWhiteSpace(name)) result.Add(name);
            }
        }
        catch { /* class unavailable */ }
        return result.Distinct().OrderBy(s => s).ToList();
    }
}
