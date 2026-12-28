using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace DjnToolbox.Services;

/// <summary>Deep uninstall with a hard boundary: the official uninstaller
/// runs without a shell, and only leftovers tied to the chosen app by an
/// exact name/location match can be deleted. Anything merely similar is
/// reported for review and never removed automatically.</summary>
public static class DeepUninstall
{
    public sealed record InstalledApp(
        string Name, string Version, string Publisher, string InstallLocation,
        string UninstallString, RegistryHive Hive, string RegistryPath)
    {
        public string Label => string.IsNullOrWhiteSpace(Version)
            ? Name : $"{Name}  {Version}";
    }

    public enum LeftoverKind { Folder, File, RegistryKey }

    public sealed record Leftover(
        LeftoverKind Kind, string Path, bool Certain, long Bytes,
        RegistryHive Hive = RegistryHive.CurrentUser)
    {
        public string Label => $"{(Certain ? "✅" : "👀")} " +
            $"{(Kind == LeftoverKind.RegistryKey ? Hive + "\\" : "")}{Path}" +
            (Kind == LeftoverKind.RegistryKey
                ? "" : $"  ({SystemInfo.FormatBytes(Bytes)})") +
            (Certain
                ? L.T(" — مرتبط بوضوح", " — clearly linked")
                : L.T(" — للمراجعة فقط، لن يُحذف", " — review only, will not be deleted"));
    }

    public static List<InstalledApp> InstalledApps()
    {
        var apps = new List<InstalledApp>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (hive, root) in new[]
        {
            (RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
            (RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
            (RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall")
        })
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
                using var uninstall = baseKey.OpenSubKey(root);
                if (uninstall == null) continue;
                foreach (string subName in uninstall.GetSubKeyNames())
                {
                    try
                    {
                        using var sub = uninstall.OpenSubKey(subName);
                        if (sub == null) continue;
                        string name = Text(sub, "DisplayName");
                        if (name.Length == 0) continue;
                        if (Convert.ToInt32(sub.GetValue("SystemComponent") ?? 0) == 1) continue;
                        if (Text(sub, "ParentKeyName").Length > 0) continue;
                        string path = root + "\\" + subName;
                        if (!seen.Add(hive + "|" + path)) continue;
                        apps.Add(new InstalledApp(
                            name, Text(sub, "DisplayVersion"), Text(sub, "Publisher"),
                            Text(sub, "InstallLocation"),
                            FirstText(sub, "QuietUninstallString", "UninstallString"),
                            hive, path));
                    }
                    catch { /* one broken entry must not hide the rest */ }
                }
            }
            catch { /* hive unavailable */ }
        }
        return apps.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string Text(RegistryKey key, string name) =>
        key.GetValue(name)?.ToString()?.Trim() ?? "";

    private static string FirstText(RegistryKey key, params string[] names)
    {
        foreach (string name in names)
        {
            string value = Text(key, name);
            if (value.Length > 0) return value;
        }
        return "";
    }

    /// <summary>Parse an uninstall string into an executable plus argument
    /// list. No shell is involved, and MSI entries are rebuilt as a fixed
    /// msiexec call so registry text cannot smuggle extra switches.</summary>
    public static (string Exe, string[] Args, string Preview) ParseUninstaller(
        InstalledApp app)
    {
        string raw = Environment.ExpandEnvironmentVariables(app.UninstallString).Trim();
        if (raw.Length == 0)
            throw new InvalidOperationException(L.T(
                "البرنامج مش مسجل له أداة إلغاء تثبيت رسمية.",
                "This app has no registered official uninstaller."));
        var tokens = Tokenize(raw);
        if (tokens.Count == 0)
            throw new InvalidOperationException("Empty uninstall command.");
        string exe = tokens[0].Trim('"');
        string[] args = tokens.Skip(1).ToArray();
        // Common unquoted form: C:\Program Files\App\uninstall.exe /S
        if (!raw.StartsWith("\"") && !File.Exists(exe))
        {
            int end = raw.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (end > 0)
            {
                string candidate = raw[..(end + 4)].Trim();
                if (File.Exists(candidate))
                {
                    exe = candidate;
                    args = Tokenize(raw[(end + 4)..].Trim()).ToArray();
                }
            }
        }

        if (Path.GetFileName(exe).Equals("msiexec.exe", StringComparison.OrdinalIgnoreCase)
            || exe.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
        {
            var guidMatch = Regex.Match(raw,
                @"\{[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\}");
            string? guid = guidMatch.Success ? guidMatch.Value : null;
            string msi = Path.Combine(Environment.SystemDirectory, "msiexec.exe");
            if (guid != null)
            {
                string clean = "{" + Guid.Parse(guid).ToString() + "}";
                return (msi, new[] { "/x", clean, "/norestart" },
                    $"msiexec.exe /x {clean} /norestart");
            }
            if (exe.EndsWith(".msi", StringComparison.OrdinalIgnoreCase)
                && File.Exists(Path.GetFullPath(exe)))
            {
                string full = Path.GetFullPath(exe);
                return (msi, new[] { "/x", full, "/norestart" },
                    $"msiexec.exe /x \"{full}\" /norestart");
            }
            throw new InvalidOperationException(L.T(
                "تعذر التحقق من أمر إلغاء تثبيت MSI.",
                "Could not verify the MSI uninstall command."));
        }

        if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(L.T(
                "أداة إلغاء التثبيت المسجلة مش ملف EXE واضح، فمش هنشغلها.",
                "The registered uninstaller is not a clear EXE, so it will not be run."));
        if (!Path.IsPathRooted(exe))
            throw new InvalidOperationException(L.T(
                "مسار أداة إلغاء التثبيت نسبي، فمش هنشغله.",
                "The uninstaller path is relative, so it will not be run."));
        string fullExe = Path.GetFullPath(exe);
        if (!File.Exists(fullExe))
            throw new InvalidOperationException(L.T(
                "ملف إلغاء التثبيت الرسمي مش موجود: ", "Official uninstaller not found: ") + fullExe);
        if ((File.GetAttributes(fullExe) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidOperationException(L.T(
                "ملف إلغاء التثبيت رابط مختصر، فمش هنشغله.",
                "The uninstaller is a reparse point, so it will not be run."));
        // A planted HKCU entry must not point an elevated Djn at an
        // arbitrary download: the uninstaller has to live with the app
        // or in a normal program location.
        string[] allowedRoots =
        {
            app.InstallLocation,
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            Environment.SystemDirectory
        };
        bool located = allowedRoots.Where(r => r.Trim().Length > 0).Any(r =>
        {
            string root = Canonical(r);
            return fullExe.Equals(root, StringComparison.OrdinalIgnoreCase)
                || fullExe.StartsWith(root + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase);
        });
        if (!located)
            throw new InvalidOperationException(L.T(
                "أداة إلغاء التثبيت بره مكان البرنامج والمجلدات المعتادة، فمش هنشغلها: ",
                "The uninstaller is outside the app and normal program folders, so it will not be run: ") + fullExe);
        if (args.Any(a => a.Contains('\n') || a.Contains('\r')))
            throw new InvalidOperationException("Uninstall arguments are not allowed.");
        string preview = "\"" + fullExe + "\"" +
            (args.Length == 0 ? "" : " " + string.Join(" ", args.Select(QuoteArg)));
        return (fullExe, args, preview);
    }

    private static string QuoteArg(string arg) =>
        arg.Any(char.IsWhiteSpace) ? "\"" + arg.Replace("\"", "\\\"") + "\"" : arg;

    private static List<string> Tokenize(string command)
    {
        var tokens = new List<string>();
        var current = new StringBuilder();
        bool quoted = false, hasToken = false;
        for (int i = 0; i < command.Length; i++)
        {
            char c = command[i];
            if (c == '"')
            {
                quoted = !quoted;
                hasToken = true;
            }
            else if (char.IsWhiteSpace(c) && !quoted)
            {
                if (hasToken || current.Length > 0)
                {
                    tokens.Add(current.ToString());
                    current.Clear();
                    hasToken = false;
                }
            }
            else
            {
                current.Append(c);
                hasToken = true;
            }
        }
        if (quoted)
            throw new InvalidOperationException("Unbalanced quotes in uninstall command.");
        if (hasToken || current.Length > 0) tokens.Add(current.ToString());
        return tokens;
    }

    public static async Task<int> RunOfficialAsync(InstalledApp app)
    {
        var (exe, args, _) = ParseUninstaller(app);
        var psi = new ProcessStartInfo
        {
            FileName = exe,
            UseShellExecute = true,
            WorkingDirectory = Path.GetDirectoryName(exe) ?? Environment.SystemDirectory
        };
        foreach (string arg in args) psi.ArgumentList.Add(arg);
        using var proc = Process.Start(psi)
            ?? throw new InvalidOperationException("Could not start the uninstaller.");
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(30));
        try { await proc.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException)
        {
            throw new TimeoutException(L.T(
                "أداة إلغاء التثبيت طولت أكثر من 30 دقيقة، فوقفنا انتظارها من غير قتلها.",
                "The uninstaller took over 30 minutes; Djn stopped waiting without killing it."));
        }
        return proc.ExitCode;
    }

    private static string Normalize(string value)
    {
        var chars = value.ToLowerInvariant()
            .Where(char.IsLetterOrDigit).ToArray();
        return new string(chars);
    }

    private static readonly HashSet<string> GenericNames = new()
    {
        "microsoft", "windows", "google", "apple", "adobe", "common",
        "commonfiles", "programfiles", "system", "system32", "software",
        "programs", "documents", "downloads", "desktop", "pictures",
        "music", "videos", "appdata", "local", "roaming", "temp", "cache"
    };

    private static bool ExactName(string candidate, InstalledApp app)
    {
        string c = Normalize(candidate);
        if (c.Length < 3 || GenericNames.Contains(c)) return false;
        return c == Normalize(app.Name)
            || c == Normalize(Path.GetFileName(
                app.InstallLocation.TrimEnd('\\', '/')));
    }

    private static bool SimilarName(string candidate, InstalledApp app)
    {
        string c = Normalize(candidate);
        string name = Normalize(app.Name);
        return c.Length >= 4 && name.Length >= 4
            && (c.Contains(name) || name.Contains(c));
    }

    private static string Canonical(string path) =>
        Path.GetFullPath(Environment.ExpandEnvironmentVariables(path))
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    private static bool IsProtectedRoot(string path)
    {
        string full = Canonical(path);
        string? root = Path.GetPathRoot(full);
        if (root != null && full.Equals(
                root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            return true;
        foreach (var folder in new[]
        {
            Environment.SpecialFolder.Windows,
            Environment.SpecialFolder.ProgramFiles,
            Environment.SpecialFolder.ProgramFilesX86,
            Environment.SpecialFolder.CommonApplicationData,
            Environment.SpecialFolder.ApplicationData,
            Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolder.UserProfile,
            Environment.SpecialFolder.CommonPrograms,
            Environment.SpecialFolder.Programs
        })
        {
            string dir = Environment.GetFolderPath(folder);
            if (dir.Length > 0 && full.Equals(Canonical(dir),
                    StringComparison.OrdinalIgnoreCase))
                return true;
        }
        // Broad shared locations are review-only, never certain.
        foreach (string broad in new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Path.Combine(Environment.GetFolderPath(
                Environment.SpecialFolder.ProgramFiles), "Common Files"),
            Path.Combine(Environment.GetFolderPath(
                Environment.SpecialFolder.ProgramFilesX86), "Common Files"),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
            Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)
        }.Where(b => b.Length > 0))
        {
            string dir = Canonical(broad);
            if (full.Equals(dir, StringComparison.OrdinalIgnoreCase)
                || full.StartsWith(dir + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase))
                return true;
        }
        string downloads = Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.UserProfile), "Downloads");
        if (full.Equals(Canonical(downloads), StringComparison.OrdinalIgnoreCase))
            return true;
        // A direct child of a drive root is too broad to call app-owned.
        return root != null && Canonical(Path.GetDirectoryName(full) ?? "")
            .Equals(root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
    }

    private static long SafeSize(string path, bool isFolder)
    {
        try
        {
            if (!isFolder) return new FileInfo(path).Length;
            long total = 0;
            int visited = 0;
            var stack = new Stack<string>();
            stack.Push(path);
            while (stack.Count > 0 && visited < 50000)
            {
                string current = stack.Pop();
                string[] files = Array.Empty<string>(), dirs = Array.Empty<string>();
                try { files = Directory.GetFiles(current); } catch { }
                try { dirs = Directory.GetDirectories(current); } catch { }
                foreach (string file in files)
                {
                    visited++;
                    try { total += new FileInfo(file).Length; } catch { }
                }
                foreach (string dir in dirs)
                {
                    visited++;
                    try
                    {
                        if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) == 0)
                            stack.Push(dir);
                    }
                    catch { }
                }
            }
            return total;
        }
        catch { return 0; }
    }

    public static List<Leftover> FindLeftovers(InstalledApp app)
    {
        var result = new List<Leftover>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddPath(string path, bool certain)
        {
            try
            {
                string full = Canonical(path);
                if (!seen.Add("path|" + full)) return;
                bool isFolder = Directory.Exists(full);
                if (!isFolder && !File.Exists(full)) return;
                if (IsProtectedRoot(full)) certain = false;
                if ((File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0)
                    certain = false;
                string? parent = Path.GetDirectoryName(full);
                while (!string.IsNullOrEmpty(parent)
                       && Path.GetDirectoryName(parent) != parent)
                {
                    try
                    {
                        if ((File.GetAttributes(parent)
                             & FileAttributes.ReparsePoint) != 0)
                        { certain = false; break; }
                    }
                    catch { certain = false; break; }
                    parent = Path.GetDirectoryName(parent);
                }
                result.Add(new Leftover(
                    isFolder ? LeftoverKind.Folder : LeftoverKind.File,
                    full, certain, SafeSize(full, isFolder)));
            }
            catch { /* inaccessible candidate: skip */ }
        }

        if (app.InstallLocation.Trim().Length > 0)
        {
            string install = Canonical(app.InstallLocation);
            AddPath(install, !IsProtectedRoot(install)
                && ExactName(Path.GetFileName(install), app));
        }

        foreach (string root in new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData)
        }.Where(r => r.Length > 0))
        {
            string[] children = Array.Empty<string>();
            try { children = Directory.GetDirectories(root); } catch { }
            foreach (string child in children)
            {
                string leaf = Path.GetFileName(child);
                if (ExactName(leaf, app)) AddPath(child, true);
                else if (SimilarName(leaf, app)) AddPath(child, false);
            }
        }

        foreach (string root in new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Programs),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms)
        }.Where(r => r.Length > 0))
        {
            foreach (string file in FileTools.SafeEnumerateFiles(root)
                         .Where(f => f.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)))
            {
                string leaf = Path.GetFileNameWithoutExtension(file);
                if (ExactName(leaf, app)) AddPath(file, true);
                else if (SimilarName(leaf, app)) AddPath(file, false);
            }
        }

        void AddRegistry(RegistryHive hive, string path, bool certain)
        {
            if (!seen.Add($"reg|{hive}|{path}")) return;
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
                using var key = baseKey.OpenSubKey(path);
                if (key != null)
                    result.Add(new Leftover(
                        LeftoverKind.RegistryKey, path, certain, 0, hive));
            }
            catch { }
        }

        AddRegistry(app.Hive, app.RegistryPath, true);
        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        {
            foreach (string root in new[] { @"Software", @"SOFTWARE\WOW6432Node" })
            {
                try
                {
                    using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
                    using var software = baseKey.OpenSubKey(root);
                    if (software == null) continue;
                    foreach (string child in software.GetSubKeyNames())
                    {
                        if (ExactName(child, app))
                            AddRegistry(hive, root + "\\" + child, true);
                        else if (SimilarName(child, app))
                            AddRegistry(hive, root + "\\" + child, false);
                        if (app.Publisher.Length > 0
                            && Normalize(child) == Normalize(app.Publisher))
                        {
                            using var publisher = software.OpenSubKey(child);
                            if (publisher == null) continue;
                            foreach (string nested in publisher.GetSubKeyNames())
                            {
                                if (ExactName(nested, app))
                                    AddRegistry(hive,
                                        root + "\\" + child + "\\" + nested, true);
                                else if (SimilarName(nested, app))
                                    AddRegistry(hive,
                                        root + "\\" + child + "\\" + nested, false);
                            }
                        }
                    }
                }
                catch { }
            }
        }

        return result
            .OrderByDescending(l => l.Certain)
            .ThenBy(l => l.Path, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static void DeleteFolderSafely(string path)
    {
        string full = Canonical(path);
        if (IsProtectedRoot(full))
            throw new InvalidOperationException("Refusing to delete protected path: " + full);
        if ((File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidOperationException("Refusing to delete a reparse point: " + full);

        // Bottom-up manual delete: links are removed as links, never followed.
        var dirs = new List<string>();
        var stack = new Stack<string>();
        stack.Push(full);
        while (stack.Count > 0)
        {
            string current = stack.Pop();
            dirs.Add(current);
            foreach (string entry in Directory.EnumerateFileSystemEntries(current))
            {
                var attrs = File.GetAttributes(entry);
                if ((attrs & FileAttributes.ReparsePoint) != 0)
                {
                    if ((attrs & FileAttributes.Directory) != 0)
                        Directory.Delete(entry, recursive: false);
                    else
                        File.Delete(entry);
                }
                else if ((attrs & FileAttributes.Directory) != 0)
                    stack.Push(entry);
                else
                    File.Delete(entry);
            }
        }
        foreach (string dir in dirs.OrderByDescending(d => d.Length))
            Directory.Delete(dir, recursive: false);
    }

    public static List<string> DeleteCertain(
        InstalledApp app, IReadOnlyList<Leftover> chosen)
    {
        var lines = new List<string>();
        // Re-derive certainty now; a stale preview can never widen deletion.
        var current = FindLeftovers(app)
            .Where(l => l.Certain)
            .ToDictionary(l => l.Kind + "|" + l.Hive + "|" + l.Path,
                StringComparer.OrdinalIgnoreCase);
        foreach (var item in chosen)
        {
            string key = item.Kind + "|" + item.Hive + "|" + item.Path;
            if (!item.Certain || !current.TryGetValue(key, out var verified))
            {
                lines.Add(L.T("👀 اتساب للمراجعة: ", "👀 Left for review: ") + item.Path);
                continue;
            }
            try
            {
                if (verified.Kind == LeftoverKind.RegistryKey)
                {
                    if (verified.Hive == RegistryHive.LocalMachine
                        && !SystemInfo.IsAdministrator())
                        throw new UnauthorizedAccessException(L.T(
                            "محتاج مسؤول لحذف مفتاح HKLM.",
                            "Administrator rights are needed for this HKLM key."));
                    using var baseKey = RegistryKey.OpenBaseKey(
                        verified.Hive, RegistryView.Registry64);
                    baseKey.DeleteSubKeyTree(verified.Path, throwOnMissingSubKey: false);
                }
                else if (verified.Kind == LeftoverKind.Folder)
                    DeleteFolderSafely(verified.Path);
                else
                {
                    if (IsProtectedRoot(verified.Path))
                        throw new InvalidOperationException("Protected path.");
                    File.Delete(verified.Path);
                }
                lines.Add("✅ " + verified.Path);
            }
            catch (Exception ex)
            {
                lines.Add($"⚠️ {verified.Path}: {ex.Message}");
            }
        }
        return lines;
    }
}
