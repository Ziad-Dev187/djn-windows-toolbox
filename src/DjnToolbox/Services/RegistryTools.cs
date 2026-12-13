using Microsoft.Win32;

namespace DjnToolbox.Services;

/// <summary>
/// Registry reads and a small set of well-known, reversible user tweaks.
/// Every write is a fixed key/value from code — never user-supplied paths.
/// </summary>
public static class RegistryTools
{
    public static object? Get(RegistryHive hive, string subKey, string name)
    {
        using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
        using var key = baseKey.OpenSubKey(subKey);
        return key?.GetValue(name);
    }

    public static void Set(RegistryHive hive, string subKey, string name, object value, RegistryValueKind kind)
    {
        using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
        using var key = baseKey.CreateSubKey(subKey, writable: true);
        key.SetValue(name, value, kind);
    }

    public static List<string> InstalledPrograms()
    {
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        string[] roots =
        {
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
            @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
        };
        foreach (var root in roots)
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var uninstall = baseKey.OpenSubKey(root);
            if (uninstall == null) continue;
            foreach (string subName in uninstall.GetSubKeyNames())
            {
                using var sub = uninstall.OpenSubKey(subName);
                string? display = sub?.GetValue("DisplayName")?.ToString();
                string? version = sub?.GetValue("DisplayVersion")?.ToString();
                if (!string.IsNullOrWhiteSpace(display))
                    names.Add(string.IsNullOrWhiteSpace(version) ? display : $"{display}  {version}");
            }
        }
        return names.ToList();
    }

    // --- Reversible tweaks (current user, no admin needed) ---

    public static void SetGameMode(bool enabled)
    {
        Set(RegistryHive.CurrentUser, @"Software\Microsoft\GameBar",
            "AllowAutoGameMode", enabled ? 1 : 0, RegistryValueKind.DWord);
        Set(RegistryHive.CurrentUser, @"Software\Microsoft\GameBar",
            "AutoGameModeEnabled", enabled ? 1 : 0, RegistryValueKind.DWord);
    }

    public static void SetMouseAcceleration(bool enabled)
    {
        Set(RegistryHive.CurrentUser, @"Control Panel\Mouse",
            "MouseSpeed", enabled ? "1" : "0", RegistryValueKind.String);
        Set(RegistryHive.CurrentUser, @"Control Panel\Mouse",
            "MouseThreshold1", enabled ? "6" : "0", RegistryValueKind.String);
        Set(RegistryHive.CurrentUser, @"Control Panel\Mouse",
            "MouseThreshold2", enabled ? "10" : "0", RegistryValueKind.String);
    }

    public static void SetVisualEffectsPerformance(bool performance)
    {
        // 2 = adjust for best performance, 0 = let Windows choose
        Set(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects",
            "VisualFXSetting", performance ? 2 : 0, RegistryValueKind.DWord);
    }

    public static void SetAdvertisingId(bool enabled)
    {
        Set(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo",
            "Enabled", enabled ? 1 : 0, RegistryValueKind.DWord);
    }

    public static string SecurityPosture()
    {
        var lines = new List<string>();
        object? uac = Get(RegistryHive.LocalMachine,
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "EnableLUA");
        lines.Add($"UAC (EnableLUA): {(Convert.ToInt32(uac ?? 0) == 1 ? "ON ✅" : "OFF ⚠️")}");
        object? rdp = Get(RegistryHive.LocalMachine,
            @"SYSTEM\CurrentControlSet\Control\Terminal Server", "fDenyTSConnections");
        lines.Add($"Remote Desktop: {(Convert.ToInt32(rdp ?? 1) == 0 ? "ENABLED ⚠️" : "disabled ✅")}");
        object? ads = Get(RegistryHive.CurrentUser,
            @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled");
        lines.Add($"Advertising ID: {(Convert.ToInt32(ads ?? 1) == 0 ? "OFF ✅" : "ON")}");
        return string.Join("\n", lines);
    }
}
