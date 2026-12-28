using System.IO;
using System.Management;
using System.Text.Json;
using Microsoft.Win32;

namespace DjnToolbox.Services;

/// <summary>Named, reversible registry presets. Definitions live here so
/// the catalog, wizard and automation profile all apply the same thing.</summary>
public static class PresetEngine
{
    public sealed record Preset(string Id, string TitleAr, string TitleEn,
        string DescAr, string DescEn, IReadOnlyList<Entry> Entries);

    public sealed record Entry(string LabelAr, string LabelEn,
        RegistryHive Hive, string Key, string Value, int Target,
        bool IsString = false);

    private sealed record Snapshot(string PresetId, DateTime AppliedAt,
        List<SavedValue> Values);

    private sealed record SavedValue(string Hive, string Key, string Value,
        bool Existed, string? Previous);

    private static Entry E(string ar, string en, RegistryHive hive,
        string key, string value, int target, bool isString = false) =>
        new(ar, en, hive, key, value, target, isString);

    public static IReadOnlyList<Preset> All { get; } = new[]
    {
        new Preset("privacy", "خصوصية هادئة", "Quiet privacy",
            "تقليل التتبع والإعلانات والاقتراحات من غير كسر أي ميزة أساسية",
            "Less tracking, ads and suggestions without breaking core features",
            new[]
            {
                E("إيقاف تتبع الويندوز", "Disable Windows telemetry", RegistryHive.LocalMachine,
                    @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 0),
                E("إيقاف Copilot", "Disable Copilot", RegistryHive.CurrentUser,
                    @"Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1),
                E("إيقاف الأخبار والطقس", "Disable Widgets / News", RegistryHive.LocalMachine,
                    @"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", 0),
                E("إيقاف تمييزات البحث", "Disable Search highlights", RegistryHive.CurrentUser,
                    @"Software\Microsoft\Windows\CurrentVersion\SearchSettings", "IsDynamicSearchBoxEnabled", 0),
                E("إيقاف الإعلانات والاقتراحات", "Disable ads and suggestions", RegistryHive.CurrentUser,
                    @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ShowSyncProviderNotifications", 0),
                E("إيقاف كاميرا شاشة القفل", "Disable lock screen camera", RegistryHive.LocalMachine,
                    @"SOFTWARE\Policies\Microsoft\Windows\Personalization", "NoLockScreenCamera", 1)
            }),
        new Preset("focus", "تركيز ونظافة", "Focus and tidy",
            "سطح مكتب وبحث أهدى، مع إظهار امتدادات الملفات للأمان",
            "A calmer desktop and search, with file extensions shown for safety",
            new[]
            {
                E("إيقاف الأخبار والطقس", "Disable Widgets / News", RegistryHive.LocalMachine,
                    @"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", 0),
                E("إيقاف تمييزات البحث", "Disable Search highlights", RegistryHive.CurrentUser,
                    @"Software\Microsoft\Windows\CurrentVersion\SearchSettings", "IsDynamicSearchBoxEnabled", 0),
                E("إيقاف الإعلانات والاقتراحات", "Disable ads and suggestions", RegistryHive.CurrentUser,
                    @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ShowSyncProviderNotifications", 0),
                E("إظهار امتدادات الملفات", "Show file extensions", RegistryHive.CurrentUser,
                    @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt", 0),
                E("محاذاة شريط المهام لليسار", "Taskbar alignment left", RegistryHive.CurrentUser,
                    @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAl", 0),
                E("إيقاف صوت بدء التشغيل", "Disable startup sound", RegistryHive.LocalMachine,
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\LogonUI\BootAnimation", "DisableStartupSound", 1)
            }),
        new Preset("performance", "أداء يومي", "Everyday performance",
            "أولوية أعلى للألعاب والبرامج الأمامية من غير كسر حدود خطير",
            "Higher priority for games and foreground apps, no risky limit-breaking",
            new[]
            {
                E("إيقاف خنق الطاقة", "Disable power throttling", RegistryHive.LocalMachine,
                    @"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff", 1),
                E("أولوية الألعاب في المعالج", "Game CPU priority", RegistryHive.LocalMachine,
                    @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games", "GPU Priority", 8),
                E("إيقاف تسارع الفأرة", "Disable mouse acceleration", RegistryHive.CurrentUser,
                    @"Control Panel\Mouse", "MouseSpeed", 0, true),
                E("تشغيل Num Lock عند الإقلاع", "Num Lock on at startup", RegistryHive.CurrentUser,
                    @"Control Panel\Keyboard", "InitialKeyboardIndicators", 2, true),
                E("المسارات الطويلة للملفات", "Long file paths", RegistryHive.LocalMachine,
                    @"SYSTEM\CurrentControlSet\Control\FileSystem", "LongPathsEnabled", 1)
            }),
        new Preset("windows-defaults", "افتراضي الويندوز", "Windows defaults",
            "رجوع إعدادات الخصوصية والواجهة والأداء الشائعة لقيم الويندوز المعتادة",
            "Return common privacy, interface and performance settings to usual Windows values",
            new[]
            {
                E("تتبع الويندوز الافتراضي", "Default Windows telemetry", RegistryHive.LocalMachine,
                    @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 3),
                E("تشغيل Copilot", "Enable Copilot", RegistryHive.CurrentUser,
                    @"Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 0),
                E("تشغيل الأخبار والطقس", "Enable Widgets / News", RegistryHive.LocalMachine,
                    @"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", 1),
                E("تشغيل تمييزات البحث", "Enable Search highlights", RegistryHive.CurrentUser,
                    @"Software\Microsoft\Windows\CurrentVersion\SearchSettings", "IsDynamicSearchBoxEnabled", 1),
                E("تشغيل الإعلانات والاقتراحات", "Enable ads and suggestions", RegistryHive.CurrentUser,
                    @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ShowSyncProviderNotifications", 1),
                E("إخفاء امتدادات الملفات", "Hide file extensions", RegistryHive.CurrentUser,
                    @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt", 1),
                E("محاذاة شريط المهام للمنتصف", "Taskbar alignment centre", RegistryHive.CurrentUser,
                    @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAl", 1),
                E("تشغيل صوت بدء التشغيل", "Enable startup sound", RegistryHive.LocalMachine,
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\LogonUI\BootAnimation", "DisableStartupSound", 0),
                E("تشغيل خنق الطاقة", "Enable power throttling", RegistryHive.LocalMachine,
                    @"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff", 0),
                E("أولوية ألعاب افتراضية", "Default game CPU priority", RegistryHive.LocalMachine,
                    @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games", "GPU Priority", 0),
                E("تشغيل تسارع الفأرة", "Enable mouse acceleration", RegistryHive.CurrentUser,
                    @"Control Panel\Mouse", "MouseSpeed", 1, true)
            })
    };

    public static Preset? Find(string id) =>
        All.FirstOrDefault(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    public static bool NeedsAdmin(Preset preset) =>
        preset.Entries.Any(e => e.Hive == RegistryHive.LocalMachine);

    private static string SnapshotPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "DjnToolbox", "preset-undo.json");

    private static string? ReadValue(Entry entry)
    {
        using var baseKey = RegistryKey.OpenBaseKey(entry.Hive, RegistryView.Registry64);
        using var sub = baseKey.OpenSubKey(entry.Key);
        object? value = sub?.GetValue(entry.Value);
        return value?.ToString();
    }

    private static void WriteValue(Entry entry, string? value)
    {
        using var baseKey = RegistryKey.OpenBaseKey(entry.Hive, RegistryView.Registry64);
        using var sub = baseKey.CreateSubKey(entry.Key);
        if (value == null)
            sub.DeleteValue(entry.Value, throwOnMissingValue: false);
        else if (entry.IsString)
            sub.SetValue(entry.Value, value, RegistryValueKind.String);
        else
            sub.SetValue(entry.Value, int.Parse(value), RegistryValueKind.DWord);
    }

    public static string Preview(Preset preset)
    {
        var lines = new List<string>
        {
            L.T($"المعاينة: {preset.TitleAr}", $"Preview: {preset.TitleEn}"),
            L.T(preset.DescAr, preset.DescEn),
            ""
        };
        foreach (var entry in preset.Entries)
        {
            string? current = ReadValue(entry);
            string now = current ?? L.T("غير موجودة", "not set");
            string state = current == entry.Target.ToString()
                ? L.T("مطبقة بالفعل", "already applied")
                : L.T($"هتتغير من {now} إلى {entry.Target}",
                      $"will change from {now} to {entry.Target}");
            lines.Add($"• {L.T(entry.LabelAr, entry.LabelEn)} — {state}");
        }
        lines.Add("");
        lines.Add(L.T(
            "قبل التطبيق هنحاول نعمل نقطة استعادة، وهنحفظ القيم الحالية عشان الاسترجاع يرجعها بالضبط.",
            "Before applying, Djn tries to create a restore point and saves the current values so undo restores them exactly."));
        return string.Join("\n", lines);
    }

    /// <summary>Best effort only: System Protection may be off, and a
    /// preset must still be undoable from its saved snapshot.</summary>
    public static bool TryCreateRestorePoint(string description)
    {
        if (!SystemInfo.IsAdministrator()) return false;
        try
        {
            using var restoreClass = new ManagementClass(
                new ManagementScope(@"root\default"),
                new ManagementPath("SystemRestore"), null);
            using var inParams = restoreClass.GetMethodParameters("CreateRestorePoint");
            inParams["Description"] = description;
            inParams["RestorePointType"] = 12; // MODIFY_SETTINGS
            inParams["EventType"] = 100;        // BEGIN_SYSTEM_CHANGE
            using var outParams = restoreClass.InvokeMethod("CreateRestorePoint", inParams, null);
            return Convert.ToUInt32(outParams["ReturnValue"]) == 0;
        }
        catch { return false; }
    }

    public static string Apply(Preset preset)
    {
        bool restorePoint = TryCreateRestorePoint("Djn preset: " + preset.Id);
        var snapshot = new Snapshot(preset.Id, DateTime.Now, preset.Entries.Select(e =>
        {
            string? previous = ReadValue(e);
            return new SavedValue(e.Hive.ToString(), e.Key, e.Value,
                previous != null, previous);
        }).ToList());
        Directory.CreateDirectory(Path.GetDirectoryName(SnapshotPath)!);
        File.WriteAllText(SnapshotPath, JsonSerializer.Serialize(snapshot));

        try
        {
            foreach (var entry in preset.Entries)
                WriteValue(entry, entry.Target.ToString());
        }
        catch
        {
            // Roll back partial applies from the snapshot just saved.
            foreach (var saved in snapshot.Values)
            {
                var entry = preset.Entries.First(e =>
                    e.Hive.ToString() == saved.Hive && e.Key == saved.Key
                    && e.Value == saved.Value);
                try { WriteValue(entry, saved.Existed ? saved.Previous : null); }
                catch { /* keep rolling back the rest */ }
            }
            throw;
        }
        return L.T(
            $"✅ اتطبق بريسيت «{preset.TitleAr}» ({preset.Entries.Count} إعداد). " +
            (restorePoint ? "اتعملت نقطة استعادة قبل التطبيق. " : "نقطة الاستعادة ما اتعملتش (ممكن حماية النظام مقفولة أو مش مسؤول)، لكن قيم الاسترجاع اتحفظت. ") +
            "بعض التعديلات تحتاج تسجيل خروج أو إعادة تشغيل.",
            $"✅ Preset \"{preset.TitleEn}\" applied ({preset.Entries.Count} settings). " +
            (restorePoint ? "A restore point was created first. " : "No restore point was created (System Protection may be off, or Djn is not running as admin), but undo values were saved. ") +
            "Some changes need sign-out or restart.");
    }

    public static string? UndoPreview()
    {
        var snapshot = LoadSnapshot();
        if (snapshot == null) return null;
        var preset = Find(snapshot.PresetId);
        string name = preset == null ? snapshot.PresetId
            : L.T(preset.TitleAr, preset.TitleEn);
        return L.T(
            $"استرجاع آخر بريسيت «{name}» المطبق {snapshot.AppliedAt:yyyy-MM-dd HH:mm}؟\nهيترجع {snapshot.Values.Count} إعداد للقيم اللي كانت قبل التطبيق بالضبط.",
            $"Undo the last preset \"{name}\" applied {snapshot.AppliedAt:yyyy-MM-dd HH:mm}?\n{snapshot.Values.Count} setting(s) return to their exact previous values.");
    }

    public static string UndoLast()
    {
        var snapshot = LoadSnapshot()
            ?? throw new InvalidOperationException(L.T(
                "مفيش بريسيت محفوظ للاسترجاع.", "No saved preset to undo."));
        // The snapshot file is user-writable, so only values that belong
        // to the named preset may ever be written back.
        var preset = Find(snapshot.PresetId)
            ?? throw new InvalidOperationException("Saved preset is not known.");
        if (snapshot.Values.Count > preset.Entries.Count)
            throw new InvalidOperationException("Saved preset snapshot is invalid.");
        var seen = new HashSet<string>();
        foreach (var saved in snapshot.Values)
        {
            var entry = preset.Entries.FirstOrDefault(e =>
                e.Hive.ToString() == saved.Hive && e.Key == saved.Key
                && e.Value == saved.Value);
            if (entry == null || !seen.Add(saved.Hive + "|" + saved.Key + "|" + saved.Value)
                || (saved.Existed && (saved.Previous == null
                    || (!entry.IsString && !int.TryParse(saved.Previous, out _)))))
                throw new InvalidOperationException("Saved preset snapshot is invalid.");
            WriteValue(entry, saved.Existed ? saved.Previous : null);
        }
        File.Delete(SnapshotPath);
        return L.T("✅ اترجعت الإعدادات لما قبل آخر بريسيت. بعض التعديلات تحتاج تسجيل خروج أو إعادة تشغيل.",
                   "✅ Settings restored to before the last preset. Some changes need sign-out or restart.");
    }

    private static Snapshot? LoadSnapshot()
    {
        try
        {
            if (!File.Exists(SnapshotPath)) return null;
            return JsonSerializer.Deserialize<Snapshot>(File.ReadAllText(SnapshotPath));
        }
        catch { return null; }
    }
}
