using System.IO;
using System.Runtime.InteropServices;

namespace DjnToolbox.Services;

/// <summary>
/// Cleanup engine. Deletion is restricted to an allow-list of known
/// temporary/cache roots; every target path is canonicalized and checked
/// to stay inside its root, and reparse points are never followed.
/// </summary>
public static class CleanupTools
{
    public static string UserTemp => Path.GetTempPath();
    public static string WindowsTemp => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp");
    public static string UpdateCache => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        "SoftwareDistribution", "Download");
    public static string WerReports => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "Microsoft", "Windows", "WER");
    public static string CrashDumps => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CrashDumps");
    public static string ThumbnailCache => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Microsoft", "Windows", "Explorer");
    public static string ShaderCache => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "D3DSCache");
    public static string DeliveryCache => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        "SoftwareDistribution", "DeliveryOptimization");

    private static string[] AllowedRoots() => new[]
    {
        UserTemp, WindowsTemp, UpdateCache, WerReports, CrashDumps,
        ThumbnailCache, ShaderCache, DeliveryCache,
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Google", "Chrome", "User Data"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "Edge", "User Data"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Mozilla", "Firefox", "Profiles"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NVIDIA", "DXCache"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NVIDIA", "GLCache"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AMD", "DxCache")
    };

    public static long FolderSize(string path)
    {
        if (!Directory.Exists(path)) return 0;
        long total = 0;
        try
        {
            foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            {
                try { total += new FileInfo(file).Length; } catch { /* locked/vanished */ }
            }
        }
        catch { /* access denied on some subfolders */ }
        return total;
    }

    private static bool IsInsideAllowedRoot(string fullPath)
    {
        foreach (var root in AllowedRoots())
        {
            string rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (fullPath.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    /// <summary>Delete contents of an allow-listed cache folder. Returns bytes freed.</summary>
    public static long ClearFolder(string path)
    {
        string full = Path.GetFullPath(path);
        bool isRootItself = AllowedRoots().Any(r =>
            string.Equals(Path.GetFullPath(r).TrimEnd(Path.DirectorySeparatorChar),
                          full.TrimEnd(Path.DirectorySeparatorChar),
                          StringComparison.OrdinalIgnoreCase));
        if (!isRootItself && !IsInsideAllowedRoot(full + Path.DirectorySeparatorChar))
            throw new InvalidOperationException("Refusing to clean a path outside the allow-list: " + full);
        if (!Directory.Exists(full)) return 0;

        long before = FolderSize(full);
        foreach (var entry in Directory.EnumerateFileSystemEntries(full))
        {
            try
            {
                var attrs = File.GetAttributes(entry);
                if ((attrs & FileAttributes.ReparsePoint) != 0) continue; // never follow links
                if ((attrs & FileAttributes.Directory) != 0)
                    Directory.Delete(entry, recursive: true);
                else
                    File.Delete(entry);
            }
            catch { /* in use by a running program; skip */ }
        }
        long after = FolderSize(full);
        return Math.Max(0, before - after);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? rootPath, uint flags);

    private const uint SherbNoConfirmation = 0x00000001;
    private const uint SherbNoProgressUi = 0x00000002;
    private const uint SherbNoSound = 0x00000004;

    public static void EmptyRecycleBin()
    {
        int hr = SHEmptyRecycleBin(IntPtr.Zero, null,
            SherbNoConfirmation | SherbNoProgressUi | SherbNoSound);
        if (hr != 0 && hr != unchecked((int)0x8000FFFF))
            throw new InvalidOperationException($"SHEmptyRecycleBin failed (0x{hr:X8})");
    }

    /// <summary>Browser cache folders that exist on this machine (name, path).</summary>
    public static List<(string Name, string Path)> BrowserCaches()
    {
        var result = new List<(string, string)>();
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        void AddChromium(string name, string userData)
        {
            foreach (var sub in new[] { "Default\\Cache", "Default\\Code Cache", "Default\\GPUCache", "ShaderCache", "GrShaderCache" })
            {
                string p = Path.Combine(userData, sub);
                if (Directory.Exists(p)) result.Add((name, p));
            }
        }
        AddChromium("Chrome", Path.Combine(local, "Google", "Chrome", "User Data"));
        AddChromium("Edge", Path.Combine(local, "Microsoft", "Edge", "User Data"));
        string firefox = Path.Combine(local, "Mozilla", "Firefox", "Profiles");
        if (Directory.Exists(firefox))
        {
            foreach (var profile in Directory.EnumerateDirectories(firefox))
            {
                string cache = Path.Combine(profile, "cache2");
                if (Directory.Exists(cache)) result.Add(("Firefox", cache));
            }
        }
        return result;
    }
}
