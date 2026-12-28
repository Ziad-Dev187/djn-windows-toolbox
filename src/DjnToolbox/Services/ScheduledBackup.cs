using System.IO;
using System.Text.Json;

namespace DjnToolbox.Services;

/// <summary>Optional scheduled folder backup. The task runs this same
/// executable with one fixed switch; source/destination live in a local
/// config file and are revalidated on every run. Copying is resumable
/// (unchanged files are skipped, partial files use a temp name) and
/// nothing is ever deleted from the destination.</summary>
public static class ScheduledBackup
{
    public const string TaskName = "Djn Scheduled Backup";
    private const int MaxFiles = 200000;

    public sealed record Config(
        string Source, string Destination, string Day, string Time);

    private static string ConfigPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DjnToolbox", "scheduled-backup.json");

    private static string ReportPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DjnToolbox", "reports", "last-backup.txt");

    private static string Canonical(string path)
    {
        string full = Path.GetFullPath(Environment.ExpandEnvironmentVariables(path));
        string? root = Path.GetPathRoot(full);
        // Keep E:\ as a root; trimming it would make it drive-relative.
        return root != null && full.Equals(root, StringComparison.OrdinalIgnoreCase)
            ? root
            : full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    private static bool IsReparse(string path)
    {
        try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
        catch { return true; }
    }

    private static bool Contains(string parent, string child)
    {
        string p = Canonical(parent) + Path.DirectorySeparatorChar;
        string c = Canonical(child) + Path.DirectorySeparatorChar;
        return c.StartsWith(p, StringComparison.OrdinalIgnoreCase);
    }

    public static void Validate(Config config)
    {
        string source = Canonical(config.Source);
        string destination = Canonical(config.Destination);
        if (!Directory.Exists(source))
            throw new DirectoryNotFoundException(
                L.T("مجلد المصدر مش موجود: ", "Source folder not found: ") + source);
        if (IsReparse(source)
            || (Directory.Exists(destination) && IsReparse(destination)))
            throw new InvalidOperationException(L.T(
                "مجلد المصدر رابط مختصر، فمش هننسخ منه.",
                "The source folder is a reparse point, so it will not be copied."));
        string? root = Path.GetPathRoot(source);
        if (root != null && source.Equals(
                root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(L.T(
                "مش هنعمل نسخ احتياطي لقرص كامل. اختار مجلد عادي.",
                "Refusing to back up a whole drive. Pick a normal folder."));
        foreach (string blocked in new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
        }.Where(b => b.Length > 0))
        {
            if (Contains(blocked, source) || Contains(blocked, destination))
                throw new InvalidOperationException(L.T(
                    "المصدر أو الوجهة داخل مجلد نظام/برامج، فمش هنكمل.",
                    "Source or destination is inside a system/program folder."));
        }
        if (source.Equals(destination, StringComparison.OrdinalIgnoreCase)
            || Contains(source, destination)
            || Contains(destination, source))
            throw new InvalidOperationException(L.T(
                "الوجهة جوه المصدر أو المصدر جوه الوجهة، وده يعمل حلقة نسخ. اختار مكانين منفصلين.",
                "Destination is inside the source or vice versa, which would loop. Pick separate places."));
        if (!new[] { "MON", "TUE", "WED", "THU", "FRI", "SAT", "SUN" }
                .Contains(config.Day))
            throw new InvalidOperationException("Invalid backup day.");
        if (!TimeOnly.TryParseExact(config.Time, "HH:mm", out _))
            throw new InvalidOperationException(L.T(
                "الوقت لازم يكون بصيغة HH:mm زي 18:30.",
                "Time must use HH:mm format, like 18:30."));
    }

    public static Config? Load()
    {
        try
        {
            if (!File.Exists(ConfigPath)) return null;
            return JsonSerializer.Deserialize<Config>(File.ReadAllText(ConfigPath));
        }
        catch { return null; }
    }

    public static async Task<string> ScheduleAsync(Config config)
    {
        Validate(config);
        Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath)!);
        string exe = Environment.ProcessPath
            ?? throw new InvalidOperationException("Executable path is unknown.");
        var (exitCode, output) = await ProcessRunner.RunCaptureWithExitAsync(
            "schtasks.exe", new[]
            {
                "/create", "/tn", TaskName,
                "/tr", $"\"{exe}\" --scheduled-backup",
                "/sc", "WEEKLY", "/d", config.Day, "/st", config.Time, "/f"
            });
        if (exitCode != 0)
            throw new InvalidOperationException(output);
        File.WriteAllText(ConfigPath, JsonSerializer.Serialize(config));
        return L.T(
            $"✅ النسخ الاحتياطي اتجدول: كل {config.Day} الساعة {config.Time}.\nمن: {config.Source}\nإلى: {config.Destination}\nالملفات المتغيرة بس هتتنسخ، ومفيش حذف من الوجهة.",
            $"✅ Backup scheduled: every {config.Day} at {config.Time}.\nFrom: {config.Source}\nTo: {config.Destination}\nOnly changed files are copied, and nothing is deleted from the destination.");
    }

    public static async Task<string> CancelAsync()
    {
        var (exitCode, output) = await ProcessRunner.RunCaptureWithExitAsync(
            "schtasks.exe", new[] { "/delete", "/tn", TaskName, "/f" });
        if (exitCode == 0)
            try { if (File.Exists(ConfigPath)) File.Delete(ConfigPath); } catch { }
        if (exitCode != 0)
            return L.T("ℹ️ مفيش نسخ مجدول أصلاً، أو ما اتلغتش:\n" + output,
                       "ℹ️ No scheduled backup exists, or it could not be cancelled:\n" + output);
        return L.T("✅ اتلغى النسخ الاحتياطي المجدول.",
                   "✅ Scheduled backup cancelled.");
    }

    public static string? LastReport() =>
        File.Exists(ReportPath) ? File.ReadAllText(ReportPath).TrimEnd() : null;

    public static string RunOnce()
    {
        var started = DateTime.Now;
        var config = Load() ?? throw new InvalidOperationException(
            "No scheduled backup is configured.");
        Validate(config);
        string source = Canonical(config.Source);
        string targetRoot = Path.Combine(
            Canonical(config.Destination),
            new DirectoryInfo(source).Name + " - Djn Backup");
        if (Directory.Exists(targetRoot) && IsReparse(targetRoot))
            throw new InvalidOperationException(L.T(
                "مجلد النسخة الاحتياطية رابط مختصر، فمش هنكتب فيه.",
                "The backup folder is a reparse point, so nothing will be written there."));
        Directory.CreateDirectory(targetRoot);

        int copied = 0, skipped = 0, failed = 0, visited = 0;
        long bytes = 0;
        var failures = new List<string>();
        var stack = new Stack<string>();
        stack.Push(source);
        bool limitHit = false;
        while (stack.Count > 0 && !limitHit)
        {
            string current = stack.Pop();
            string relative = Path.GetRelativePath(source, current);
            string targetDir = relative == "."
                ? targetRoot : Path.Combine(targetRoot, relative);
            try
            {
                if (Directory.Exists(targetDir) && IsReparse(targetDir))
                    throw new InvalidOperationException(
                        "Backup destination contains a reparse point: " + targetDir);
                Directory.CreateDirectory(targetDir);
            }
            catch (Exception ex)
            {
                failed++;
                if (failures.Count < 20) failures.Add($"{current}: {ex.Message}");
                continue;
            }

            string[] files = Array.Empty<string>(), dirs = Array.Empty<string>();
            try { files = Directory.GetFiles(current); } catch { failed++; }
            try { dirs = Directory.GetDirectories(current); } catch { failed++; }

            foreach (string file in files)
            {
                if (++visited > MaxFiles)
                {
                    failed++;
                    failures.Add(L.T(
                        $"اتوقف النسخ عند حد {MaxFiles:N0} ملف.",
                        $"Backup stopped at the {MaxFiles:N0}-file limit."));
                    limitHit = true;
                    break;
                }
                try
                {
                    if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                    {
                        skipped++;
                        continue;
                    }
                    var info = new FileInfo(file);
                    string target = Path.Combine(targetDir, info.Name);
                    if (File.Exists(target))
                    {
                        var existing = new FileInfo(target);
                        if (IsReparse(target)) throw new InvalidOperationException(
                            "Backup target is a reparse point: " + target);
                        if (existing.Length == info.Length
                            && existing.LastWriteTimeUtc == info.LastWriteTimeUtc)
                        {
                            skipped++;
                            continue;
                        }
                    }
                    // Temp name first: an interrupted copy never leaves a
                    // half file pretending to be a finished backup.
                    string temp = target + ".djn-partial";
                    if (File.Exists(temp)) File.Delete(temp);
                    File.Copy(file, temp, overwrite: false);
                    File.Move(temp, target, overwrite: true);
                    File.SetLastWriteTimeUtc(target, info.LastWriteTimeUtc);
                    copied++;
                    bytes += info.Length;
                }
                catch (Exception ex)
                {
                    failed++;
                    if (failures.Count < 20) failures.Add($"{file}: {ex.Message}");
                }
            }
            if (limitHit) break;
            foreach (string dir in dirs)
            {
                try
                {
                    if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) == 0)
                        stack.Push(dir);
                    else
                        skipped++;
                }
                catch { failed++; }
            }
        }

        string report = L.T(
            $"نسخ دجن الاحتياطي — {started:yyyy-MM-dd HH:mm}\n" +
            $"من: {source}\nإلى: {targetRoot}\n" +
            $"اتنسخ: {copied:N0} ملف ({SystemInfo.FormatBytes(bytes)}) | " +
            $"اتخطى بدون تغيير: {skipped:N0} | فشل: {failed:N0}\n" +
            $"المدة: {(DateTime.Now - started).TotalSeconds:N1} ثانية",
            $"Djn scheduled backup — {started:yyyy-MM-dd HH:mm}\n" +
            $"From: {source}\nTo: {targetRoot}\n" +
            $"Copied: {copied:N0} files ({SystemInfo.FormatBytes(bytes)}) | " +
            $"Unchanged skipped: {skipped:N0} | Failed: {failed:N0}\n" +
            $"Duration: {(DateTime.Now - started).TotalSeconds:N1}s");
        if (failures.Count > 0)
            report += "\n\n" + string.Join("\n", failures);
        Directory.CreateDirectory(Path.GetDirectoryName(ReportPath)!);
        File.WriteAllText(ReportPath, report + "\n");
        return report;
    }
}
