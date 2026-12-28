using DjnToolbox.Services;
using Microsoft.Win32;

namespace DjnToolbox;

/// <summary>Deep Windows tweaks (admin). Every tweak is a reversible
/// registry toggle with a plain-language explanation, bilingual.</summary>
public partial class MainWindow
{
    private ToolItem Tweak(string emoji, string ar, string en,
        string arDesc, string enDesc,
        RegistryHive hive, string key, string value,
        int onValue, int offValue)
    {
        string suffixAr = hive == RegistryHive.LocalMachine ? " (مسؤول)" : "";
        string suffixEn = hive == RegistryHive.LocalMachine ? " (admin)" : "";
        return Tool($"{emoji} {ar}{suffixAr}", $"{emoji} {en}{suffixEn}",
            arDesc, enDesc,
            async () =>
            {
                if (hive == RegistryHive.LocalMachine
                    && !SystemInfo.IsAdministrator()) return L.NeedAdmin;
                int current;
                using (var baseKey = RegistryKey.OpenBaseKey(hive,
                           RegistryView.Registry64))
                using (var sub = baseKey.OpenSubKey(key))
                {
                    object? raw = sub?.GetValue(value);
                    current = raw == null ? offValue
                        : int.TryParse(raw.ToString(), out int parsed)
                            ? parsed : offValue;
                    if (value.Length == 0)
                        current = raw == null ? offValue : onValue;
                }
                bool turningOn = current != onValue;
                if (!Confirm(
                        turningOn ? $"تفعيل: {ar}؟" : $"إيقاف: {ar}؟",
                        turningOn ? $"Enable: {en}?" : $"Disable: {en}?"))
                    return L.Cancelled;
                return await Task.Run(() =>
                {
                    using var baseKey = RegistryKey.OpenBaseKey(hive,
                        RegistryView.Registry64);
                    using var sub = baseKey.CreateSubKey(key);
                    if (value.Length == 0)
                    {
                        // Classic context menu: empty default value on,
                        // no default value off.
                        if (turningOn)
                            sub.SetValue("", "", RegistryValueKind.String);
                        else
                            sub.DeleteValue("", throwOnMissingValue: false);
                    }
                    else if (value == "InitialKeyboardIndicators")
                        sub.SetValue(value,
                            (turningOn ? onValue : offValue).ToString(),
                            RegistryValueKind.String);
                    else
                        sub.SetValue(value, turningOn ? onValue : offValue,
                            RegistryValueKind.DWord);
                    return turningOn
                        ? L.T($"✅ اتفعّل: {ar}. بعض التعديلات تحتاج إعادة تشغيل أو تسجيل خروج.",
                              $"✅ Enabled: {en}. Some tweaks need a restart or sign-out.")
                        : L.T($"✅ اتوقف: {ar}.",
                              $"✅ Disabled: {en}.");
                });
            });
    }

    private List<ToolItem> TweaksTools() => new()
    {
        Tweak("🕵️", "إيقاف تتبع الويندوز (Telemetry)", "Disable Windows telemetry",
            "تقليل بيانات التشخيص المرسلة لمايكروسوفت",
            "Reduce diagnostic data sent to Microsoft",
            RegistryHive.LocalMachine,
            @"SOFTWARE\Policies\Microsoft\Windows\DataCollection",
            "AllowTelemetry", 0, 3),
        Tweak("🤖", "إيقاف Copilot", "Disable Copilot",
            "إخفاء وإيقاف مساعد Copilot في الويندوز",
            "Hide and disable the Copilot assistant",
            RegistryHive.CurrentUser,
            @"Software\Policies\Microsoft\Windows\WindowsCopilot",
            "TurnOffWindowsCopilot", 1, 0),
        Tweak("📰", "إيقاف الأخبار والطقس (Widgets)", "Disable Widgets / News",
            "إزالة لوحة الأخبار والطقس من شريط المهام",
            "Remove the news and weather panel from the taskbar",
            RegistryHive.LocalMachine,
            @"SOFTWARE\Policies\Microsoft\Dsh",
            "AllowNewsAndInterests", 0, 1),
        Tweak("🔍", "إيقاف تمييزات البحث", "Disable Search highlights",
            "إخفاء الصور والاقتراحات من بحث الويندوز",
            "Hide images and suggestions in Windows Search",
            RegistryHive.CurrentUser,
            @"Software\Microsoft\Windows\CurrentVersion\SearchSettings",
            "IsDynamicSearchBoxEnabled", 0, 1),
        Tweak("🖱️", "القائمة الكلاسيكية لزر الفأرة الأيمن", "Classic right-click menu",
            "رجوع قائمة ويندوز 10 الكاملة بدل المختصرة",
            "Bring back the full Windows 10 context menu",
            RegistryHive.CurrentUser,
            @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32",
            "", 0, 1),
        Tweak("📁", "إظهار امتدادات الملفات", "Show file extensions",
            "عرض .exe و.pdf وغيرها دايماً للأمان",
            "Always show .exe, .pdf and other extensions, for safety",
            RegistryHive.CurrentUser,
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced",
            "HideFileExt", 0, 1),
        Tweak("👁️", "إظهار الملفات المخفية", "Show hidden files",
            "عرض الملفات والمجلدات المخفية في المستكشف",
            "Show hidden files and folders in Explorer",
            RegistryHive.CurrentUser,
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced",
            "Hidden", 1, 2),
        Tweak("🛣️", "المسارات الطويلة للملفات", "Long file paths",
            "السماح بمسارات أطول من 260 حرف",
            "Allow paths longer than 260 characters",
            RegistryHive.LocalMachine,
            @"SYSTEM\CurrentControlSet\Control\FileSystem",
            "LongPathsEnabled", 1, 0),
        Tweak("📝", "رسائل إقلاع مفصلة", "Verbose sign-in messages",
            "عرض ما يفعله الويندوز أثناء الإقلاع والإغلاق",
            "Show what Windows is doing during sign-in and shutdown",
            RegistryHive.LocalMachine,
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System",
            "VerboseStatus", 1, 0),
        Tweak("🔢", "تشغيل Num Lock عند الإقلاع", "Num Lock on at startup",
            "لوحة الأرقام شغالة من أول ما الجهاز يفتح",
            "Numeric keypad on from the moment the PC starts",
            RegistryHive.CurrentUser,
            @"Control Panel\Keyboard",
            "InitialKeyboardIndicators", 2, 0),
        Tweak("⚡", "إيقاف خنق الطاقة", "Disable power throttling",
            "منع الويندوز من تقليل أداء المعالج لتوفير الطاقة",
            "Stop Windows from throttling CPU performance to save power",
            RegistryHive.LocalMachine,
            @"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling",
            "PowerThrottlingOff", 1, 0),
        Tweak("🎮", "أولوية الألعاب في المعالج", "Game CPU priority",
            "رفع أولوية الألعاب في جدولة المعالج",
            "Raise game priority in CPU scheduling",
            RegistryHive.LocalMachine,
            @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games",
            "GPU Priority", 8, 0),
        Tweak("🌐", "إيقاف تحديثات الويندوز التلقائية", "Pause automatic Windows Update",
            "التحكم اليدوي الكامل في وقت التحديث",
            "Full manual control over when updates install",
            RegistryHive.LocalMachine,
            @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU",
            "NoAutoUpdate", 1, 0),
        Tweak("🔒", "إيقاف الإعلانات والاقتراحات", "Disable ads and suggestions",
            "منع إعلانات مايكروسوفت في قائمة ابدأ والمستكشف",
            "Block Microsoft ads in Start and Explorer",
            RegistryHive.CurrentUser,
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced",
            "ShowSyncProviderNotifications", 0, 1),
        Tweak("📌", "محاذاة شريط المهام لليسار", "Taskbar alignment left",
            "رجوع أيقونات شريط المهام لمكانها الكلاسيكي",
            "Move taskbar icons back to the classic left side",
            RegistryHive.CurrentUser,
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced",
            "TaskbarAl", 0, 1),
        Tweak("🔊", "إيقاف صوت بدء التشغيل", "Disable startup sound",
            "إقلاع صامت من غير صوت الويندوز",
            "Silent boot with no Windows startup sound",
            RegistryHive.LocalMachine,
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\LogonUI\BootAnimation",
            "DisableStartupSound", 1, 0),
        Tweak("🛡️", "إيقاف SmartScreen", "Disable SmartScreen",
            "إيقاف فحص البرامج عند التشغيل (استخدم بحذر)",
            "Stop app launch screening (use with care)",
            RegistryHive.LocalMachine,
            @"SOFTWARE\Policies\Microsoft\Windows\System",
            "EnableSmartScreen", 0, 1),
        Tweak("📷", "إيقاف كاميرا شاشة القفل", "Disable lock screen camera",
            "منع فتح الكاميرا من شاشة القفل",
            "Prevent camera access from the lock screen",
            RegistryHive.LocalMachine,
            @"SOFTWARE\Policies\Microsoft\Windows\Personalization",
            "NoLockScreenCamera", 1, 0),
    };
}
