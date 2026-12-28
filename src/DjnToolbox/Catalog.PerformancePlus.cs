using DjnToolbox.Services;
using Microsoft.Win32;

namespace DjnToolbox;

/// <summary>Break Windows limits for everyday performance (admin):
/// faster boot, instant menus, leaner services, tuned network and
/// filesystem. Every change is reversible from its own tool.</summary>
public partial class MainWindow
{
    private ToolItem ServiceToggle(string emoji, string ar, string en,
        string arDesc, string enDesc, string service)
    {
        return Tool($"{emoji} {ar} (مسؤول)", $"{emoji} {en} (admin)",
            arDesc, enDesc,
            async () =>
            {
                if (!SystemInfo.IsAdministrator()) return L.NeedAdmin;
                int pick = PickOneFromList($"{ar}:", $"{en}:",
                    new List<string> { L.T("إيقافها", "Disable it"),
                                       L.T("تشغيلها", "Enable it") });
                if (pick < 0) return L.Cancelled;
                bool disable = pick == 0;
                var (configExit, configOut) =
                    await ProcessRunner.RunCaptureWithExitAsync("sc.exe", new[]
                    {
                        "config", service, "start=", disable ? "disabled" : "auto"
                    });
                if (configExit != 0)
                    return L.T($"⚠️ ما قدرناش نغير {ar}:\n{configOut}",
                               $"⚠️ Could not change {en}:\n{configOut}");
                await ProcessRunner.RunCaptureAsync("net.exe", new[]
                {
                    disable ? "stop" : "start", service
                });
                return disable
                    ? L.T($"✅ وقف: {ar}.", $"✅ Disabled: {en}.")
                    : L.T($"✅ اشتغل: {ar}.", $"✅ Enabled: {en}.");
            });
    }


    private ToolItem StringTweak(string emoji, string ar, string en,
        string arDesc, string enDesc,
        RegistryHive hive, string key, string value,
        string onValue, string offValue)
    {
        return Tool($"{emoji} {ar} (مسؤول)", $"{emoji} {en} (admin)",
            arDesc, enDesc,
            async () =>
            {
                if (!SystemInfo.IsAdministrator()) return L.NeedAdmin;
                string current;
                using (var baseKey = RegistryKey.OpenBaseKey(hive,
                           RegistryView.Registry64))
                using (var sub = baseKey.CreateSubKey(key))
                    current = sub.GetValue(value, offValue)?.ToString() ?? offValue;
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
                    sub.SetValue(value, turningOn ? onValue : offValue,
                        RegistryValueKind.String);
                    return turningOn
                        ? L.T($"✅ اتفعّل: {ar}.", $"✅ Enabled: {en}.")
                        : L.T($"✅ اتوقف: {ar}.", $"✅ Disabled: {en}.");
                });
            });
    }

    private static void SetRegString(RegistryHive hive, string key,
        string value, string data)
    {
        using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
        using var sub = baseKey.CreateSubKey(key);
        sub.SetValue(value, data, RegistryValueKind.String);
    }

    private List<ToolItem> PerformancePlusTools() => new()
    {
        Tool("🚀 وضع كسر الحدود العام", "🚀 General limit-breaker mode",
            "سرعة ويندوز قصوى للاستخدام اليومي في ضغطة (مسؤول)",
            "Maximum everyday Windows speed in one click (admin)",
            async () =>
            {
                if (!SystemInfo.IsAdministrator()) return L.NeedAdmin;
                if (!Confirm(
                        "تفعيل كسر الحدود العام؟ هيطبق: قوائم فورية، من غير تأخير إقلاع، إيقاف تتبع وSysMain، تسريع إغلاق، وضبط شبكة وملفات. كلها قابلة للاسترجاع.",
                        "Enable general limit-breaker? Applies: instant menus, no startup delay, telemetry and SysMain off, faster shutdown, network and filesystem tuning. All reversible."))
                    return L.Cancelled;
                return await Task.Run(async () =>
                {
                    SetRegString(RegistryHive.CurrentUser,
                        @"Control Panel\Desktop", "MenuShowDelay", "0");
                    SetReg(RegistryHive.CurrentUser,
                        @"Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize",
                        "StartupDelayInMSec", 0);
                    SetReg(RegistryHive.LocalMachine,
                        @"SOFTWARE\Policies\Microsoft\Windows\DataCollection",
                        "AllowTelemetry", 0);
                    SetRegString(RegistryHive.LocalMachine,
                        @"SYSTEM\CurrentControlSet\Control",
                        "WaitToKillServiceTimeout", "2000");
                    SetReg(RegistryHive.LocalMachine,
                        @"SYSTEM\CurrentControlSet\Control\FileSystem",
                        "NtfsDisableLastAccessUpdate", 1);
                    SetReg(RegistryHive.LocalMachine,
                        @"SYSTEM\CurrentControlSet\Control\FileSystem",
                        "NtfsDisable8dot3NameCreation", 1);
                    SetReg(RegistryHive.LocalMachine,
                        @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management",
                        "LargeSystemCache", 1);
                    bool ok = await RunChecked("sc.exe", new[]
                        { "config", "SysMain", "start=", "disabled" });
                    await ProcessRunner.RunCaptureAsync("net.exe", new[]
                        { "stop", "SysMain" });
                    ok &= await RunChecked("netsh.exe", new[]
                    {
                        "interface", "tcp", "set", "global",
                        "autotuninglevel=normal", "ecncapability=enabled",
                        "rss=enabled", "rsc=enabled"
                    });
                    return ok
                        ? L.T("🚀 كسر الحدود العام شغال. أعد التشغيل لأقصى تأثير.",
                              "🚀 General limit-breaker on. Restart for full effect.")
                        : L.T("⚠️ تعديلات الريجستري اتطبقت، لكن خدمة أو ضبط شبكة اترفض على الجهاز ده.",
                              "⚠️ Registry tweaks applied, but a service or network setting was refused on this machine.");
                });
            }),

        StringTweak("⚡", "قوائم فورية من غير تأخير", "Instant menus, zero delay",
            "إلغاء تأخير ظهور القوائم والنوافذ",
            "Remove menu and window show delay",
            RegistryHive.CurrentUser, @"Control Panel\Desktop",
            "MenuShowDelay", "0", "400"),
        Tweak("🏁", "إلغاء تأخير برامج الإقلاع", "No startup app delay",
            "برامج بدء التشغيل تفتح فوراً مع الويندوز",
            "Startup apps launch immediately with Windows",
            RegistryHive.CurrentUser,
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize",
            "StartupDelayInMSec", 0, 10000),
        StringTweak("⏻", "إغلاق وإعادة تشغيل أسرع", "Faster shutdown and restart",
            "تقليل انتظار الويندوز للخدمات عند الإغلاق",
            "Cut Windows service wait time at shutdown",
            RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control",
            "WaitToKillServiceTimeout", "2000", "5000"),
        Tweak("💾", "تسريع نظام ملفات NTFS", "NTFS filesystem speedup",
            "إيقاف تحديث وقت آخر وصول وأسماء 8.3 القديمة",
            "Stop last-access updates and legacy 8.3 names",
            RegistryHive.LocalMachine,
            @"SYSTEM\CurrentControlSet\Control\FileSystem",
            "NtfsDisableLastAccessUpdate", 1, 0),
        Tweak("🧠", "كاش نظام كبير", "Large system cache",
            "ذاكرة أكتر لكاش الملفات على الأجهزة القوية",
            "More memory for file cache on strong machines",
            RegistryHive.LocalMachine,
            @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management",
            "LargeSystemCache", 1, 0),
        Tweak("🖼️", "إيقاف ضغط خلفية سطح المكتب", "No desktop wallpaper compression",
            "خلفية بجودتها الكاملة من غير ضغط JPEG",
            "Wallpaper at full quality, no JPEG compression",
            RegistryHive.CurrentUser,
            @"Control Panel\Desktop", "JPEGImportQuality", 100, 85),
        Tweak("🔔", "إيقاف إشعارات الاقتراحات", "Disable suggestion notifications",
            "منع إشعارات النصائح والاقتراحات المزعجة",
            "Block tips and suggestion notifications",
            RegistryHive.CurrentUser,
            @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager",
            "SubscribedContent-338393Enabled", 0, 1),

        ServiceToggle("💽", "خدمة SysMain", "SysMain service",
            "إيقافها يحرر قرص ورام خصوصاً على SSD",
            "Disabling frees disk and RAM, especially on SSD", "SysMain"),
        ServiceToggle("🔎", "فهرسة بحث الويندوز", "Windows Search indexing",
            "إيقاف الفهرسة المستمرة وتحرير المعالج والقرص",
            "Stop constant indexing, freeing CPU and disk", "WSearch"),
        ServiceToggle("🕵️", "خدمة تتبع التشخيص", "Diagnostics tracking service",
            "إيقاف خدمة جمع بيانات التشخيص",
            "Stop the diagnostic data collection service", "DiagTrack"),
        ServiceToggle("🎮", "خدمات Xbox الخلفية", "Xbox background services",
            "للي مش بيستخدم Xbox على الكمبيوتر",
            "For anyone not using Xbox on PC", "XblGameSave"),
        ServiceToggle("🖨️", "خدمة الطباعة", "Print Spooler service",
            "للي ما عندوش طابعة، تحرير موارد وأمان",
            "No printer? Free resources and reduce attack surface", "Spooler"),
        ServiceToggle("📍", "خدمة الموقع الجغرافي", "Geolocation service",
            "إيقاف تتبع موقع الجهاز",
            "Stop device location tracking", "lfsvc"),

        Tool("🌐 ضبط شبكة TCP القصوى", "🌐 Maximum TCP network tuning",
            "Autotuning وRSS وECN لأقصى سرعة وثبات (مسؤول)",
            "Autotuning, RSS and ECN for max speed and stability (admin)",
            async () =>
            {
                if (!SystemInfo.IsAdministrator()) return L.NeedAdmin;
                int pick = PickOneFromList("ضبط شبكة TCP:", "TCP network tuning:",
                    new List<string> { L.T("ضبط للأقصى", "Tune to maximum"),
                                       L.T("رجوع للافتراضي", "Back to default") });
                if (pick < 0) return L.Cancelled;
                bool tune = pick == 0;
                bool ok = await RunChecked("netsh.exe", new[]
                {
                    "interface", "tcp", "set", "global",
                    tune ? "autotuninglevel=experimental" : "autotuninglevel=normal",
                    tune ? "ecncapability=enabled" : "ecncapability=disabled",
                    tune ? "rss=enabled" : "rss=enabled",
                    tune ? "rsc=enabled" : "rsc=disabled",
                    tune ? "timestamps=enabled" : "timestamps=disabled"
                });
                if (!ok) return L.T("⚠️ ضبط الشبكة اترفض على الجهاز ده.",
                                    "⚠️ Network tuning was refused on this machine.");
                return tune
                    ? L.T("🌐 الشبكة مضبوطة للأقصى.", "🌐 Network tuned to maximum.")
                    : L.T("🌐 الشبكة رجعت للافتراضي.", "🌐 Network back to default.");
            }),
    };
}
