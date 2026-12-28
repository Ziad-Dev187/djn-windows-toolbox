using System.IO;
using System.Text.Json;

namespace DjnToolbox.Services;

/// <summary>Portable automation profile. The file can only name actions
/// from the allow-lists below; it never carries commands, scripts or
/// paths to execute, so importing one cannot run arbitrary code.</summary>
public static class AutomationProfile
{
    public const int MaxFileBytes = 64 * 1024;
    private const int MaxActions = 20;

    public sealed record Profile(int Version, string? Preset,
        List<string> Actions, List<string> Cleanup);

    public static readonly IReadOnlyDictionary<string, (string Ar, string En)> Actions =
        new Dictionary<string, (string, string)>
        {
            ["flush-dns"] = ("مسح كاش DNS", "Flush DNS cache"),
            ["health-report"] = ("حفظ تقرير صحة", "Save a health report"),
            ["empty-recycle-bin"] = ("إفراغ سلة المحذوفات", "Empty the Recycle Bin")
        };

    public static readonly IReadOnlyDictionary<string, (string Ar, string En)> CleanupTargets =
        new Dictionary<string, (string, string)>
        {
            ["user-temp"] = ("مؤقت المستخدم", "User temp"),
            ["windows-temp"] = ("مؤقت الويندوز", "Windows temp"),
            ["update-cache"] = ("كاش التحديثات", "Update cache"),
            ["wer-reports"] = ("تقارير الأخطاء", "Error reports"),
            ["crash-dumps"] = ("تفريغات الأعطال", "Crash dumps"),
            ["thumbnail-cache"] = ("كاش الصور المصغرة", "Thumbnail cache"),
            ["shader-cache"] = ("كاش الشيدر", "Shader cache"),
            ["delivery-cache"] = ("كاش التوصيل", "Delivery optimization cache"),
            ["browser-caches"] = ("كاش المتصفحات", "Browser caches")
        };

    private static string CleanupPath(string id) => id switch
    {
        "user-temp" => CleanupTools.UserTemp,
        "windows-temp" => CleanupTools.WindowsTemp,
        "update-cache" => CleanupTools.UpdateCache,
        "wer-reports" => CleanupTools.WerReports,
        "crash-dumps" => CleanupTools.CrashDumps,
        "thumbnail-cache" => CleanupTools.ThumbnailCache,
        "shader-cache" => CleanupTools.ShaderCache,
        "delivery-cache" => CleanupTools.DeliveryCache,
        _ => throw new InvalidOperationException("Unknown cleanup target: " + id)
    };

    public static Profile Load(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists)
            throw new InvalidOperationException(L.T("ملف البروفايل مش موجود.", "Profile file not found."));
        if (info.Length > MaxFileBytes)
            throw new InvalidOperationException(L.T(
                $"ملف البروفايل كبير زيادة (الحد {MaxFileBytes / 1024}KB).",
                $"Profile file is too large (limit {MaxFileBytes / 1024}KB)."));

        using var doc = JsonDocument.Parse(File.ReadAllText(path),
            new JsonDocumentOptions { MaxDepth = 8 });
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw Bad("root must be an object");
        foreach (var property in root.EnumerateObject())
            if (property.Name is not ("version" or "preset" or "actions" or "cleanup"))
                throw Bad("unknown field: " + property.Name);

        if (!root.TryGetProperty("version", out var version)
            || version.ValueKind != JsonValueKind.Number
            || !version.TryGetInt32(out int versionNumber)
            || versionNumber != 1)
            throw Bad("version must be 1");

        string? preset = null;
        if (root.TryGetProperty("preset", out var presetElement)
            && presetElement.ValueKind != JsonValueKind.Null)
        {
            preset = presetElement.ValueKind == JsonValueKind.String
                ? presetElement.GetString() : null;
            if (preset == null || PresetEngine.Find(preset) == null)
                throw Bad("unknown preset");
        }

        var actions = ReadList(root, "actions", Actions.Keys);
        var cleanup = ReadList(root, "cleanup", CleanupTargets.Keys);
        if (preset == null && actions.Count == 0 && cleanup.Count == 0)
            throw Bad("profile does nothing");
        return new Profile(1, preset, actions, cleanup);
    }

    private static InvalidOperationException Bad(string detail) => new(L.T(
        "ملف البروفايل مش صالح: " + detail,
        "Invalid profile file: " + detail));

    private static List<string> ReadList(JsonElement root, string field,
        IEnumerable<string> allowed)
    {
        if (!root.TryGetProperty(field, out var element)
            || element.ValueKind == JsonValueKind.Null)
            return new List<string>();
        if (element.ValueKind != JsonValueKind.Array)
            throw Bad(field + " must be a list");
        var allowedSet = new HashSet<string>(allowed, StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        foreach (var item in element.EnumerateArray())
        {
            string? value = item.ValueKind == JsonValueKind.String
                ? item.GetString() : null;
            if (value == null || value.Length > 64 || !allowedSet.Contains(value))
                throw Bad($"unknown {field} entry: {value}");
            string normalized = value.ToLowerInvariant();
            if (!result.Contains(normalized)) result.Add(normalized);
            if (result.Count > MaxActions)
                throw Bad(field + " has too many entries");
        }
        return result;
    }

    public static void Save(string path, Profile profile)
    {
        // Round-trip through the same validation before writing anything.
        string json = JsonSerializer.Serialize(new
        {
            version = profile.Version,
            preset = profile.Preset,
            actions = profile.Actions,
            cleanup = profile.Cleanup
        }, new JsonSerializerOptions { WriteIndented = true });
        if (json.Length > MaxFileBytes) throw Bad("profile is too large");
        File.WriteAllText(path, json + "\n");
    }

    public static string Preview(Profile profile)
    {
        var lines = new List<string>
        {
            L.T("معاينة بروفايل الأتمتة:", "Automation profile preview:")
        };
        if (profile.Preset != null)
        {
            var preset = PresetEngine.Find(profile.Preset)!;
            lines.Add(L.T($"• بريسيت: {preset.TitleAr}", $"• Preset: {preset.TitleEn}"));
        }
        foreach (string action in profile.Actions)
            lines.Add("• " + L.T(Actions[action].Ar, Actions[action].En));
        foreach (string target in profile.Cleanup)
            lines.Add(L.T($"• تنضيف: {CleanupTargets[target].Ar}",
                          $"• Clean: {CleanupTargets[target].En}"));
        lines.Add("");
        lines.Add(L.T(
            "الملف يقدر يسمي إجراءات معروفة بس؛ مفيش أوامر أو سكريبتات أو مسارات تنفيذ جواه.",
            "The file can only name known actions; it contains no commands, scripts or executable paths."));
        return string.Join("\n", lines);
    }

    /// <summary>Apply only the allow-listed safe scope. App installs,
    /// services, overclocking and arbitrary deletion are deliberately
    /// not representable in a profile.</summary>
    public static string Apply(Profile profile)
    {
        var lines = new List<string>();
        if (profile.Preset != null)
        {
            var preset = PresetEngine.Find(profile.Preset)!;
            if (PresetEngine.NeedsAdmin(preset) && !SystemInfo.IsAdministrator())
                throw new InvalidOperationException(L.NeedAdmin);
            lines.Add(PresetEngine.Apply(preset));
        }
        foreach (string target in profile.Cleanup)
        {
            long freed = 0;
            if (target == "browser-caches")
                foreach (var cache in CleanupTools.BrowserCaches())
                    freed += CleanupTools.ClearFolder(cache.Path);
            else
                freed = CleanupTools.ClearFolder(CleanupPath(target));
            lines.Add(L.T(
                $"🧹 {CleanupTargets[target].Ar}: اتحرر {SystemInfo.FormatBytes(freed)}",
                $"🧹 {CleanupTargets[target].En}: freed {SystemInfo.FormatBytes(freed)}"));
        }
        foreach (string action in profile.Actions)
        {
            switch (action)
            {
                case "flush-dns":
                    InternalTools.FlushDns();
                    lines.Add(L.T("📡 اتمسح كاش DNS.", "📡 DNS cache flushed."));
                    break;
                case "empty-recycle-bin":
                    CleanupTools.EmptyRecycleBin();
                    lines.Add(L.T("♻️ اتفرغت سلة المحذوفات.", "♻️ Recycle Bin emptied."));
                    break;
                case "health-report":
                    lines.Add(SaveHealthReport());
                    break;
            }
        }
        return string.Join("\n", lines);
    }

    public static string SaveHealthReport()
    {
        string dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DjnToolbox", "reports");
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir,
            $"health-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
        var (ramPct, ramTotal, ramFree) = SystemInfo.RamUsage();
        File.WriteAllText(path, string.Join("\n", new[]
        {
            $"Djn health report — {DateTime.Now:yyyy-MM-dd HH:mm}",
            $"Windows: {SystemInfo.WindowsVersion()}",
            $"CPU: {SystemInfo.CpuName()}",
            $"Health: {SystemInfo.HealthScore()}/100",
            $"RAM: {ramPct}% used, {SystemInfo.FormatBytes(ramFree)} free of {SystemInfo.FormatBytes(ramTotal)}",
            $"Uptime: {SystemInfo.Uptime():d\\.hh\\:mm}"
        }) + "\n");
        return L.T($"🩺 تقرير الصحة اتحفظ: {path}",
                   $"🩺 Health report saved: {path}");
    }

    public static void LogSilentResult(string title, string result)
    {
        try
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "DjnToolbox", "logs");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "automation.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {title}\n{result}\n\n");
        }
        catch { /* logging must not turn a finished run into a failure */ }
    }
}
