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
    /// <summary>The user's temp folder. %TEMP% can point anywhere, so
    /// only trust it when it sits under the user profile (or is the
    /// Windows temp folder); otherwise fall back to the standard place
    /// instead of aiming "clean temp" at an unexpected folder.</summary>
    public static string UserTemp
    {
        get
        {
            string temp = Path.GetFullPath(Path.GetTempPath())
                .TrimEnd(Path.DirectorySeparatorChar);
            string profile = Environment.GetFolderPath(
                Environment.SpecialFolder.UserProfile);
            string windowsTemp = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp");
            string localTemp = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Temp");
            bool sane = temp.Equals(localTemp, StringComparison.OrdinalIgnoreCase)
                || temp.Equals(windowsTemp, StringComparison.OrdinalIgnoreCase);
            return sane ? temp : Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Temp");
        }
    }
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

    /// <summary>Exact folders that may be cleaned, nothing wider. For
    /// browsers these are the cache subfolders themselves, never the
    /// whole "User Data" or "Profiles" root, so a wrong path can never
    /// reach passwords, cookies or history.</summary>
    private static List<string> AllowedLeaves()
    {
        var leaves = new List<string>
        {
            UserTemp, WindowsTemp, UpdateCache, WerReports, CrashDumps,
            ThumbnailCache, ShaderCache, DeliveryCache,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "NVIDIA", "DXCache"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "NVIDIA", "GLCache"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AMD", "DxCache")
        };
        leaves.AddRange(BrowserCaches().Select(c => c.Path));
        return leaves;
    }

    public static long FolderSize(string path)
    {
        if (!Directory.Exists(path) || IsReparse(path)) return 0;
        long total = 0;
        var stack = new Stack<string>();
        stack.Push(path);
        while (stack.Count > 0)
        {
            string current = stack.Pop();
            try
            {
                foreach (string file in Directory.EnumerateFiles(current))
                {
                    try
                    {
                        if (!IsReparse(file)) total += new FileInfo(file).Length;
                    }
                    catch { /* locked/vanished */ }
                }
                foreach (string dir in Directory.EnumerateDirectories(current))
                    if (!IsReparse(dir)) stack.Push(dir);
            }
            catch { /* access denied on some subfolders */ }
        }
        return total;
    }

    private static bool IsReparse(string path)
    {
        try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
        catch { return true; }
    }

    private static void DeleteContents(string dir)
    {
        foreach (string entry in Directory.EnumerateFileSystemEntries(dir))
        {
            try
            {
                if (IsReparse(entry)) continue; // never follow or remove links
                if ((File.GetAttributes(entry) & FileAttributes.Directory) != 0)
                {
                    DeleteContents(entry);
                    Directory.Delete(entry, recursive: false);
                }
                else File.Delete(entry);
            }
            catch { /* in use by a running program; skip */ }
        }
    }

    /// <summary>Delete contents of an allow-listed cache folder. The
    /// folder itself must be on the leaf allow-list; cleaning a parent
    /// root (like a browser's whole profile folder) is refused.
    /// Returns bytes freed.</summary>
    public static long ClearFolder(string path)
    {
        string full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
        bool allowed = AllowedLeaves().Any(leaf => string.Equals(
            Path.GetFullPath(leaf).TrimEnd(Path.DirectorySeparatorChar), full,
            StringComparison.OrdinalIgnoreCase));
        if (!allowed)
            throw new InvalidOperationException(
                "Refusing to clean a path outside the allow-list: " + full);
        if (!Directory.Exists(full)) return 0;
        if (IsReparse(full))
            throw new InvalidOperationException(
                "Refusing to clean through a link: " + full);

        long before = FolderSize(full);
        DeleteContents(full);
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
            if (!Directory.Exists(userData)) return;
            foreach (var sub in new[] { "ShaderCache", "GrShaderCache" })
            {
                string p = Path.Combine(userData, sub);
                if (Directory.Exists(p)) result.Add((name, p));
            }
            foreach (string profile in Directory.EnumerateDirectories(userData))
            {
                string profileName = Path.GetFileName(profile);
                if (profileName != "Default"
                    && !profileName.StartsWith("Profile ",
                        StringComparison.OrdinalIgnoreCase))
                    continue;
                foreach (var sub in new[] { "Cache", "Code Cache", "GPUCache" })
                {
                    string p = Path.Combine(profile, sub);
                    if (Directory.Exists(p)) result.Add((name, p));
                }
            }
        }
        AddChromium("Chrome", Path.Combine(local, "Google", "Chrome", "User Data"));
        AddChromium("Edge", Path.Combine(local, "Microsoft", "Edge", "User Data"));
        AddChromium("Brave", Path.Combine(local, "BraveSoftware", "Brave-Browser", "User Data"));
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
