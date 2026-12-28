using System.Globalization;
using System.IO;
using System.Management;

namespace DjnToolbox.Services;

/// <summary>Driver restore from a user-chosen backup folder and a
/// read-only driver audit. Nothing is downloaded: restore only installs
/// INF packages already on disk via pnputil, and the audit points to
/// Windows Update / the device maker instead of unknown driver sites.</summary>
public static class DriverTools
{
    public sealed record BackupPreview(
        string Folder, List<string> InfFiles, long Bytes);

    public static BackupPreview PreviewBackup(string folder)
    {
        string full = Path.GetFullPath(folder);
        string? root = Path.GetPathRoot(full);
        if (root == null || !full.Equals(root, StringComparison.OrdinalIgnoreCase))
            full = full.TrimEnd(Path.DirectorySeparatorChar);
        if (!Directory.Exists(full))
            throw new DirectoryNotFoundException(full);
        if ((File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidOperationException(L.T(
                "مجلد التعريفات رابط مختصر، فمش هنستخدمه.",
                "The driver folder is a reparse point, so it will not be used."));
        var infs = new List<string>();
        long bytes = 0;
        foreach (string file in FileTools.SafeEnumerateFiles(full))
        {
            if (!file.EndsWith(".inf", StringComparison.OrdinalIgnoreCase))
                continue;
            infs.Add(file);
            // Whole package size, not just the INF text file.
            try
            {
                string dir = Path.GetDirectoryName(file)!;
                foreach (string sibling in Directory.EnumerateFiles(dir))
                    if ((File.GetAttributes(sibling) & FileAttributes.ReparsePoint) == 0)
                        bytes += new FileInfo(sibling).Length;
            }
            catch { }
            if (infs.Count > 5000)
                throw new InvalidOperationException(L.T(
                    "المجلد فيه أكثر من 5000 ملف INF، فمش هنكمل. اختار مجلد نسخة تعريفات واضح.",
                    "The folder has over 5,000 INF files. Pick a clear driver-backup folder."));
        }
        if (infs.Count == 0)
            throw new InvalidOperationException(L.T(
                "ملقيناش ملفات INF في المجلد ده، فدي مش نسخة تعريفات صالحة.",
                "No INF files were found there, so it is not a valid driver backup."));
        return new BackupPreview(full, infs.OrderBy(f => f).ToList(), bytes);
    }

    public static async Task<string> RestoreAsync(BackupPreview preview)
    {
        // Install exactly the previewed files, never a fresh wildcard
        // scan of a folder that may have changed after confirmation.
        var args = new List<string> { "/add-driver" };
        foreach (string inf in preview.InfFiles)
        {
            if ((File.GetAttributes(inf) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException(
                    "Driver file became a reparse point: " + inf);
            args.Add(inf);
        }
        args.Add("/install");
        var (exitCode, output) = await ProcessRunner.RunCaptureWithExitAsync(
            "pnputil.exe", args.ToArray(), timeoutSeconds: 1800);
        string summary = exitCode == 0
            ? L.T($"✅ خلصت استعادة التعريفات من {preview.InfFiles.Count} ملف INF. إعادة تشغيل ممكن تكون مطلوبة.",
                  $"✅ Driver restore finished from {preview.InfFiles.Count} INF file(s). A restart may be required.")
            : L.T($"⚠️ pnputil خلص بكود {exitCode}. راجع التفاصيل تحت، وممكن بعض التعريفات تكون اتثبتت وبعضها لا.",
                  $"⚠️ pnputil finished with code {exitCode}. See details below; some drivers may have installed and others not.");
        return summary + (output.Length > 0 ? "\n\n" + output : "");
    }

    private static string Str(ManagementObject obj, string property)
    {
        try { return obj[property]?.ToString()?.Trim() ?? ""; }
        catch { return ""; }
    }

    private static DateTime? DriverDate(ManagementObject obj)
    {
        string raw = Str(obj, "DriverDate");
        if (raw.Length >= 14 && DateTime.TryParseExact(
                raw[..14], "yyyyMMddHHmmss",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            return parsed;
        return null;
    }

    public static string Audit()
    {
        var flagged = new List<(int Severity, DateTime Date, string Line)>();
        int total = 0, unsigned = 0, old = 0, incomplete = 0;
        var oldCutoff = DateTime.Now.AddYears(-5);
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT DeviceName, DeviceClass, DriverVersion, DriverDate, " +
                "DriverProviderName, Manufacturer, IsSigned, InfName " +
                "FROM Win32_PnPSignedDriver WHERE DeviceName IS NOT NULL");
            foreach (ManagementObject obj in searcher.Get())
            {
                total++;
                string name = Str(obj, "DeviceName");
                string version = Str(obj, "DriverVersion");
                string provider = Str(obj, "DriverProviderName");
                if (provider.Length == 0) provider = Str(obj, "Manufacturer");
                string signedRaw = Str(obj, "IsSigned");
                bool signed = signedRaw.Equals("True", StringComparison.OrdinalIgnoreCase);
                bool signedKnown = signedRaw.Length > 0;
                DateTime? date = DriverDate(obj);
                var reasons = new List<string>();
                int severity = 0;
                if (signedKnown && !signed)
                {
                    unsigned++;
                    severity = Math.Max(severity, 3);
                    reasons.Add(L.T("غير موقع", "unsigned"));
                }
                if (date != null && date < oldCutoff)
                {
                    old++;
                    severity = Math.Max(severity, 1);
                    reasons.Add(L.T(
                        $"تاريخه قديم ({date:yyyy-MM-dd}) — للمراجعة، مش دليل وحده إنه محتاج تحديث",
                        $"old date ({date:yyyy-MM-dd}) — review only, not proof an update is needed"));
                }
                if (version.Length == 0 || provider.Length == 0 || date == null
                    || !signedKnown)
                {
                    incomplete++;
                    severity = Math.Max(severity, 2);
                    reasons.Add(L.T("بيانات ناقصة", "incomplete data"));
                }
                if (reasons.Count == 0) continue;
                flagged.Add((severity, date ?? DateTime.MinValue,
                    $"• {name} | {Str(obj, "DeviceClass")} | " +
                    $"{(version.Length > 0 ? version : "?")} | " +
                    $"{(provider.Length > 0 ? provider : "?")} | " +
                    $"{(date?.ToString("yyyy-MM-dd") ?? "?")} | " +
                    $"{Str(obj, "InfName")}\n    {string.Join("؛ ", reasons)}"));
            }
        }
        catch (Exception ex)
        {
            return L.T("تعذر قراءة التعريفات من WMI: ",
                       "Could not read drivers from WMI: ") + ex.Message;
        }

        var problems = WmiTools.ProblemDevices();
        var lines = new List<string>
        {
            L.T($"تعريفات اتفحصت: {total} | غير موقعة: {unsigned} | تاريخ قديم للمراجعة: {old} | بيانات ناقصة: {incomplete} | أجهزة بمشاكل: {problems.Count}",
                $"Drivers checked: {total} | Unsigned: {unsigned} | Old date for review: {old} | Incomplete data: {incomplete} | Problem devices: {problems.Count}"),
            ""
        };
        if (problems.Count > 0)
        {
            lines.Add(L.T("أجهزة فيها مشاكل فعلية:", "Devices with actual problems:"));
            lines.AddRange(problems.Select(p => "• " + p));
            lines.Add("");
        }
        if (flagged.Count == 0)
        {
            lines.Add(L.T("✅ مفيش تعريفات غير موقعة أو قديمة أو ناقصة البيانات لقيناها.",
                          "✅ No unsigned, old-dated, or incomplete drivers found."));
        }
        else
        {
            lines.Add(L.T("تعريفات محتاجة مراجعة:", "Drivers worth reviewing:"));
            lines.AddRange(flagged
                .OrderByDescending(f => f.Severity)
                .ThenBy(f => f.Date)
                .Take(120)
                .Select(f => f.Line));
            if (flagged.Count > 120)
                lines.Add(L.T($"... و{flagged.Count - 120} كمان.",
                              $"... and {flagged.Count - 120} more."));
        }
        lines.Add("");
        lines.Add(L.T(
            "التحديث الآمن: Windows Update ← خيارات متقدمة ← التحديثات الاختيارية، أو موقع الشركة المصنعة للجهاز/اللابتوب نفسه. دجن مش بينزل تعريفات من مواقع مجهولة، والتاريخ القديم لوحده مش معناه إن فيه تحديث مؤكد.",
            "Safe updating: Windows Update → Advanced options → Optional updates, or the device/laptop maker's own support site. Djn does not download drivers from unknown sites, and an old date alone does not prove an update exists."));
        lines.Add("https://support.microsoft.com/windows/update-drivers-manually-in-windows-ec62f46c-ff14-c91d-eead-d7126dc1f7b6");
        return string.Join("\n", lines);
    }
}
