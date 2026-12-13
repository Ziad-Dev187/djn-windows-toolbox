using System.Management;

namespace DjnToolbox.Services;

/// <summary>Read-only WMI queries (startup items, drivers, accounts, ...).</summary>
public static class WmiTools
{
    private static IEnumerable<ManagementObject> Query(string wql, string scope = @"root\cimv2")
    {
        using var searcher = new ManagementObjectSearcher(scope, wql);
        foreach (ManagementObject obj in searcher.Get())
            yield return obj;
    }

    private static string Str(ManagementObject obj, string property)
    {
        try { return obj[property]?.ToString()?.Trim() ?? ""; }
        catch { return ""; }
    }

    public static List<string> StartupItems() =>
        Query("SELECT Name, Command FROM Win32_StartupCommand")
            .Select(o => $"• {Str(o, "Name")}\n    {Str(o, "Command")}")
            .ToList();

    public static List<string> VideoControllers() =>
        Query("SELECT Name, AdapterRAM, DriverVersion FROM Win32_VideoController")
            .Select(o =>
            {
                string ram = long.TryParse(Str(o, "AdapterRAM"), out var bytes) && bytes > 0
                    ? SystemInfo.FormatBytes(bytes) : "?";
                return $"{Str(o, "Name")} | VRAM {ram} | Driver {Str(o, "DriverVersion")}";
            })
            .ToList();

    public static List<string> ProblemDevices() =>
        Query("SELECT Name, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE ConfigManagerErrorCode <> 0")
            .Select(o => $"⚠️ {Str(o, "Name")} (error code {Str(o, "ConfigManagerErrorCode")})")
            .ToList();

    public static List<string> InstalledHotfixes() =>
        Query("SELECT HotFixID, Description, InstalledOn FROM Win32_QuickFixEngineering")
            .Select(o => $"{Str(o, "HotFixID")}  {Str(o, "Description")}  {Str(o, "InstalledOn")}")
            .ToList();

    public static List<string> LocalUsers() =>
        Query("SELECT Name, Disabled, PasswordRequired FROM Win32_UserAccount WHERE LocalAccount = TRUE")
            .Select(o => $"{Str(o, "Name")}{(Str(o, "Disabled") == "True" ? " (disabled)" : "")}")
            .ToList();

    public static List<string> RestorePoints()
    {
        try
        {
            return Query("SELECT Description, CreationTime, SequenceNumber FROM SystemRestore", @"root\default")
                .Select(o => $"#{Str(o, "SequenceNumber")}  {Str(o, "Description")}  {Str(o, "CreationTime")}")
                .ToList();
        }
        catch { return new List<string>(); }
    }

    public static List<string> PhysicalDisks() =>
        Query("SELECT Model, Size, MediaType, Status FROM MSFT_PhysicalDisk", @"root\Microsoft\Windows\Storage")
            .Select(o =>
            {
                string size = long.TryParse(Str(o, "Size"), out var bytes)
                    ? SystemInfo.FormatBytes(bytes) : "?";
                string media = Str(o, "MediaType") switch { "3" => "HDD", "4" => "SSD", _ => "Disk" };
                return $"{Str(o, "Model")} | {media} | {size} | {Str(o, "Status")}";
            })
            .ToList();

    public static string DefenderStatus() => InternalTools.DefenderStatus();

    public static List<string> ServicesSummary()
    {
        var all = Query("SELECT Name, State, StartMode FROM Win32_Service").ToList();
        int running = all.Count(o => Str(o, "State") == "Running");
        int autoStopped = all.Count(o => Str(o, "StartMode") == "Auto" && Str(o, "State") != "Running");
        return new List<string>
        {
            $"Total services: {all.Count}",
            $"Running: {running}",
            $"Automatic but stopped: {autoStopped}"
        };
    }
}
