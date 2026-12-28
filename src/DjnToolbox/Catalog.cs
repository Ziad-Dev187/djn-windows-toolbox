using System.IO;
using System.Management;
using DjnToolbox.Services;

namespace DjnToolbox;

/// <summary>
/// The tool catalog. Every destructive action confirms first; heavy work
/// runs off the UI thread via <see cref="Heavy"/>.
/// </summary>
public partial class MainWindow
{
    private Dictionary<string, List<ToolItem>> BuildCatalog()
    {
        var catalog = new Dictionary<string, List<ToolItem>>
    {
        ["dashboard"] = DashboardTools(),
        ["smart"] = SmartTools().Concat(PresetTools()).Concat(AutomationTools()).Concat(WizardTools()).Concat(SmartExtraTools()).Concat(SmartMaintenanceTools()).Concat(FocusAndHealthTools()).ToList(),
        ["cleanup"] = CleanupToolsList().Concat(DiskMapTools()).Concat(ScheduledMaintenanceTools()).Concat(CleanupMaintenanceTools()).Concat(BoostCleanupTools()).Concat(DeepCleanupTools()).ToList(),
        ["performance"] = PerformanceTools().Concat(MorePerformanceTools()).Concat(PerformanceMaintenanceTools()).Concat(GamingTools()).Concat(PerformancePlusTools()).Concat(CompensationPerformanceTools()).ToList(),
        ["files"] = FileToolsList().Concat(ScheduledBackupTools()).Concat(FilesExtraTools()).Concat(BoostFileTools()).Concat(DeepFileTools()).Concat(CompensationFileTools()).ToList(),
        ["network"] = NetworkToolsList().Concat(MoreNetworkTools()).Concat(NetworkExtraTools()).Concat(BoostNetworkTools()).Concat(DeepNetworkTools()).Concat(CompensationNetworkTools()).ToList(),
        ["security"] = SecurityTools().Concat(MoreSecurityTools()).Concat(SecurityExtraTools()).Concat(BoostSecurityTools()).Concat(DeepSecurityTools()).Concat(CompensationSecurityTools()).ToList(),
        ["system"] = SystemTools().Concat(DriverRestoreTools()).Concat(MoreSystemTools()).Concat(SystemExtraTools()).Concat(TweaksTools()).Concat(BoostSystemTools()).Concat(DeepSystemTools()).Concat(CompensationSystemTools()).ToList(),
        ["software"] = SoftwareTools().Concat(SelectiveUpdateTools()).Concat(DeepUninstallTools()).ToList(),
        ["utilities"] = UtilityTools().Concat(TrayTools()).Concat(MoreUtilityTools()).Concat(UtilitiesExtraTools()).Concat(UtilitiesFocusTools()).Concat(BoostUtilityTools()).Concat(DeepUtilityTools()).Concat(CompensationUtilityTools()).ToList()
        };
        foreach (var (section, tools) in catalog)
            for (int i = 0; i < tools.Count; i++)
                tools[i] = tools[i] with { Section = section };
        return catalog;
    }

    private static ToolItem Tool(string ar, string en, string descAr, string descEn,
        Func<Task<string?>> action) => new(ar, en, descAr, descEn, action);

    private static string Lines(IEnumerable<string> lines) => string.Join("\n", lines);

    private List<ToolItem> DashboardTools() => new()
    {
        Tool("ℹ️ معلومات الجهاز كاملة", "ℹ️ Full device info",
            "الويندوز والمعالج والرام وكارت الشاشة والأقراص",
            "Windows, CPU, RAM, GPU and drives",
            () => Heavy(() =>
            {
                var (_, ramTotal, _) = SystemInfo.RamUsage();
                var lines = new List<string>
                {
                    $"{L.T("الجهاز", "Device")}: {Environment.MachineName}",
                    $"{L.T("الويندوز", "Windows")}: {SystemInfo.WindowsVersion()}",
                    $"{L.T("المعالج", "CPU")}: {SystemInfo.CpuName()} ({Environment.ProcessorCount} threads)",
                    $"{L.T("الرام", "RAM")}: {SystemInfo.FormatBytes(ramTotal)}",
                    $"{L.T("شغال من", "Uptime")}: {SystemInfo.Uptime():d\\.hh\\:mm}",
                    ""
                };
                lines.AddRange(WmiTools.VideoControllers().Select(g => $"GPU: {g}"));
                lines.Add("");
                foreach (var drive in SystemInfo.FixedDrives())
                {
                    double freePct = 100.0 * drive.AvailableFreeSpace / drive.TotalSize;
                    lines.Add($"{drive.Name} {SystemInfo.FormatBytes(drive.TotalSize)} | " +
                              $"{L.T("الفاضي", "Free")} {SystemInfo.FormatBytes(drive.AvailableFreeSpace)} ({freePct:N1}%)");
                }
                return Lines(lines);
            })),

        Tool("🔍 فحص سريع شامل", "🔍 Quick full scan",
            "حجم المؤقتات والكاش ومساحة الأقراص وصحة الجهاز",
            "Temp/cache sizes, drive space and device health",
            () => Heavy(() =>
            {
                var lines = new List<string>
                {
                    L.HealthScore(SystemInfo.HealthScore()),
                    $"{L.T("مؤقت المستخدم", "User temp")}: {SystemInfo.FormatBytes(CleanupTools.FolderSize(CleanupTools.UserTemp))}",
                    $"{L.T("مؤقت الويندوز", "Windows temp")}: {SystemInfo.FormatBytes(CleanupTools.FolderSize(CleanupTools.WindowsTemp))}",
                    $"{L.T("كاش التحديثات", "Update cache")}: {SystemInfo.FormatBytes(CleanupTools.FolderSize(CleanupTools.UpdateCache))}",
                    $"{L.T("تقارير الأخطاء", "Error reports")}: {SystemInfo.FormatBytes(CleanupTools.FolderSize(CleanupTools.WerReports))}",
                    ""
                };
                foreach (var drive in SystemInfo.FixedDrives())
                {
                    double freePct = 100.0 * drive.AvailableFreeSpace / drive.TotalSize;
                    string warn = freePct < 10 ? "  ⚠️" : "";
                    lines.Add($"{drive.Name} {L.T("فاضي", "free")} {SystemInfo.FormatBytes(drive.AvailableFreeSpace)} ({freePct:N1}%){warn}");
                }
                lines.Add("");
                lines.Add(L.T("💡 قسم التنضيف يحرر المساحة المؤقتة بأمان.",
                              "💡 The Cleanup section frees temporary space safely."));
                return Lines(lines);
            })),

        Tool("🛡️ إنشاء نقطة استعادة", "🛡️ Create restore point",
            "نقطة رجوع للنظام قبل أي تعديلات كبيرة (مسؤول)",
            "System restore point before big changes (admin)",
            () => Heavy(() =>
            {
                if (!SystemInfo.IsAdministrator()) return L.NeedAdmin;
                using var restoreClass = new ManagementClass(
                    new ManagementScope(@"root\default"),
                    new ManagementPath("SystemRestore"), null);
                using var inParams = restoreClass.GetMethodParameters("CreateRestorePoint");
                inParams["Description"] = $"Djn {DateTime.Now:yyyy-MM-dd HH:mm}";
                inParams["RestorePointType"] = 12; // MODIFY_SETTINGS
                inParams["EventType"] = 100;        // BEGIN_SYSTEM_CHANGE
                using var outParams = restoreClass.InvokeMethod("CreateRestorePoint", inParams, null);
                uint result = Convert.ToUInt32(outParams["ReturnValue"]);
                return result == 0
                    ? L.T("✅ تم إنشاء نقطة الاستعادة.", "✅ Restore point created.")
                    : L.T($"⚠️ لم تتم (كود {result}). تأكد إن حماية النظام مفعّلة.",
                          $"⚠️ Failed (code {result}). Make sure System Protection is enabled.");
            })),

        Tool("📄 تقرير كامل على سطح المكتب", "📄 Full report to Desktop",
            "ملف نصي بمعلومات الجهاز وأعلى البرامج استهلاكاً",
            "Text file with device info and top processes",
            () => Heavy(() =>
            {
                var (_, ramTotal, _) = SystemInfo.RamUsage();
                var lines = new List<string>
                {
                    $"Djn v{SelfUpdate.CurrentVersion} — {DateTime.Now}",
                    $"Windows: {SystemInfo.WindowsVersion()}",
                    $"CPU: {SystemInfo.CpuName()}",
                    $"RAM: {SystemInfo.FormatBytes(ramTotal)}",
                    ""
                };
                foreach (var drive in SystemInfo.FixedDrives())
                    lines.Add($"{drive.Name} {SystemInfo.FormatBytes(drive.TotalSize)} | Free {SystemInfo.FormatBytes(drive.AvailableFreeSpace)}");
                lines.Add("");
                lines.Add(L.T("أعلى البرامج استهلاكاً للرام:", "Top processes by memory:"));
                foreach (var proc in SystemInfo.TopProcessesByMemory(15))
                {
                    try { lines.Add($"  {proc.ProcessName,-32} {SystemInfo.FormatBytes(proc.WorkingSet64)}"); }
                    catch { /* exited */ }
                }
                lines.Add("");
                lines.Add(L.T("برامج بدء التشغيل:", "Startup programs:"));
                lines.AddRange(WmiTools.StartupItems());
                string path = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                    $"Djn-Report-{DateTime.Now:yyyyMMdd-HHmm}.txt");
                File.WriteAllText(path, Lines(lines));
                ProcessRunner.Launch("notepad.exe", new[] { path });
                return L.T($"✅ اتحفظ التقرير: {path}", $"✅ Report saved: {path}");
            }))
    };

    private List<ToolItem> CleanupToolsList() => new()
    {
        Tool("🔍 حساب أحجام الكاش والمؤقتات", "🔍 Measure temp & cache sizes",
            "معاينة قبل التنضيف: كل مجلد وحجمه",
            "Preview before cleaning: every folder and its size",
            () => Heavy(() =>
            {
                var targets = new (string Ar, string En, string Path)[]
                {
                    ("مؤقت المستخدم", "User temp", CleanupTools.UserTemp),
                    ("مؤقت الويندوز", "Windows temp", CleanupTools.WindowsTemp),
                    ("كاش التحديثات", "Update cache", CleanupTools.UpdateCache),
                    ("تقارير الأخطاء", "Error reports", CleanupTools.WerReports),
                    ("تفريغات الأعطال", "Crash dumps", CleanupTools.CrashDumps),
                    ("كاش الشيدر", "Shader cache", CleanupTools.ShaderCache),
                    ("كاش التوصيل", "Delivery optimization", CleanupTools.DeliveryCache)
                };
                var lines = targets
                    .Select(t => $"{L.T(t.Ar, t.En)}: {SystemInfo.FormatBytes(CleanupTools.FolderSize(t.Path))}")
                    .ToList();
                foreach (var (name, path) in CleanupTools.BrowserCaches())
                    lines.Add($"{name} cache: {SystemInfo.FormatBytes(CleanupTools.FolderSize(path))}");
                return Lines(lines);
            })),

        CleanTool("🗑️ تنضيف مؤقت المستخدم", "🗑️ Clean user temp",
            "حذف ملفاتك المؤقتة بأمان", "Safely delete your temp files",
            CleanupTools.UserTemp, admin: false),
        CleanTool("🗑️ تنضيف مؤقت الويندوز", "🗑️ Clean Windows temp",
            "ملفات نظام مؤقتة (مسؤول)", "System temp files (admin)",
            CleanupTools.WindowsTemp, admin: true),
        CleanTool("🧾 تنضيف تقارير الأخطاء والأعطال", "🧾 Clean error reports & dumps",
            "تقارير WER وتفريغات البرامج المنهارة", "WER reports and crash dumps",
            CleanupTools.WerReports, admin: false),
        CleanTool("🎮 تنضيف كاش الشيدر", "🎮 Clean shader cache",
            "كاش DirectX — يتصلح بيه تقطيع بعض الألعاب", "DirectX cache — can fix stutter in some games",
            CleanupTools.ShaderCache, admin: false),

        Tool("🌐 تنضيف كاش المتصفحات", "🌐 Clean browser caches",
            "كروم وإيدج وفايرفوكس — اقفل المتصفح الأول",
            "Chrome, Edge, Firefox — close the browser first",
            async () =>
            {
                var caches = CleanupTools.BrowserCaches();
                if (caches.Count == 0)
                    return L.T("ملقيناش كاش متصفحات.", "No browser caches found.");
                long total = await Task.Run(() => caches.Sum(c => CleanupTools.FolderSize(c.Path)));
                if (!Confirm($"حذف كاش المتصفحات ({SystemInfo.FormatBytes(total)})؟ اقفل المتصفح الأول.",
                             $"Delete browser caches ({SystemInfo.FormatBytes(total)})? Close browsers first."))
                    return L.Cancelled;
                long freed = await Task.Run(() => caches.Sum(c => CleanupTools.ClearFolder(c.Path)));
                return L.T($"✅ اتحرر {SystemInfo.FormatBytes(freed)}",
                           $"✅ Freed {SystemInfo.FormatBytes(freed)}");
            }),

        Tool("♻️ إفراغ سلة المحذوفات", "♻️ Empty Recycle Bin",
            "حذف نهائي للي في السلة", "Permanently delete recycled items",
            () =>
            {
                if (!Confirm("إفراغ سلة المحذوفات نهائياً؟ اللي فيها مش هيترجع.",
                             "Empty the Recycle Bin permanently? Items cannot be recovered."))
                    return Task.FromResult<string?>(L.Cancelled);
                CleanupTools.EmptyRecycleBin();
                return Task.FromResult<string?>(L.T("✅ اتفرغت سلة المحذوفات.", "✅ Recycle Bin emptied."));
            }),

        Tool("📡 مسح كاش DNS", "📡 Flush DNS cache",
            "إصلاح مشاكل فتح المواقع", "Fix website resolution issues",
            () =>
            {
                InternalTools.FlushDns();
                return Task.FromResult<string?>(L.T("✅ اتمسح كاش DNS. جرّب الموقع تاني.", "✅ DNS cache flushed. Try the site again."));
            }),

        Tool("🖼️ تنضيف كاش الأيقونات والصور", "🖼️ Clean icon & thumbnail cache",
            "يصلح الأيقونات البيضاء أو الخاطئة", "Fix blank or wrong icons",
            () => Heavy(() =>
            {
                int deleted = 0;
                foreach (string pattern in new[] { "thumbcache_*.db", "iconcache_*.db" })
                {
                    foreach (string file in Directory.EnumerateFiles(CleanupTools.ThumbnailCache, pattern))
                    {
                        try { File.Delete(file); deleted++; } catch { /* locked until restart */ }
                    }
                }
                return L.T($"✅ اتحذف {deleted} ملف كاش (المقفول هيتنضف بعد إعادة التشغيل).",
                           $"✅ Deleted {deleted} cache files (locked ones clear after restart).");
            })),

        Tool("🧽 منظف الأقراص الرسمي", "🧽 Windows Disk Cleanup",
            "أداة الويندوز الرسمية لتنضيف القرص", "Official Windows disk cleanup",
            () => { ProcessRunner.Launch("cleanmgr.exe"); return Task.FromResult<string?>(null); }),

        Tool("⚙️ إعدادات التخزين", "⚙️ Storage settings",
            "Storage Sense وإدارة المساحة", "Storage Sense and space management",
            () => { ProcessRunner.Launch("ms-settings:storagesense"); return Task.FromResult<string?>(null); }),

    };

    private ToolItem CleanTool(string ar, string en, string descAr, string descEn,
        string path, bool admin) =>
        Tool(ar, en, descAr, descEn, async () =>
        {
            if (admin && !RequireAdmin()) return null;
            long size = await Task.Run(() => CleanupTools.FolderSize(path));
            if (!Confirm($"حذف محتويات المجلد ده ({SystemInfo.FormatBytes(size)})؟\n{path}",
                         $"Delete the contents of this folder ({SystemInfo.FormatBytes(size)})?\n{path}"))
                return L.Cancelled;
            long freed = await Task.Run(() => CleanupTools.ClearFolder(path));
            return L.T($"✅ اتحرر {SystemInfo.FormatBytes(freed)} (المتبقي قيد الاستخدام).",
                       $"✅ Freed {SystemInfo.FormatBytes(freed)} (remainder is in use).");
        });

    private List<ToolItem> PerformanceTools() => new()
    {
        Tool("🔋 خطة الطاقة", "🔋 Power plan",
            "متوازنة أو أداء عالي أو الأداء الأقصى",
            "Balanced, high performance or ultimate",
            async () =>
            {
                int pick = PickOneFromList("خطة الطاقة:", "Power plan:",
                    new List<string>
                    {
                        L.T("متوازنة", "Balanced"),
                        L.T("أداء عالي", "High performance"),
                        L.T("الأداء الأقصى", "Ultimate performance")
                    });
                if (pick < 0) return L.Cancelled;
                string guid = pick switch
                {
                    0 => "381b4222-f694-41f0-9685-ff5bb260df2e",
                    1 => "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c",
                    _ => ""
                };
                if (pick == 2)
                {
                    string list = await ProcessRunner.RunCaptureAsync(
                        "powercfg.exe", new[] { "/list" });
                    var existing = System.Text.RegularExpressions.Regex.Match(list,
                        @"([0-9a-fA-F-]{36})\s+\(Ultimate Performance\)");
                    if (existing.Success) guid = existing.Groups[1].Value;
                    string output = guid.Length > 0 ? guid
                        : await ProcessRunner.RunCaptureAsync(
                            "powercfg.exe",
                            new[] { "/duplicatescheme",
                                    "e9a42b02-d5df-448d-aa00-03f14749eb61" });
                    var match = System.Text.RegularExpressions.Regex.Match(output,
                        "[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");
                    if (!match.Success)
                        return L.T("⚠️ خطة الأداء الأقصى مش متاحة على الجهاز ده.",
                                   "⚠️ Ultimate Performance is not available on this machine.");
                    guid = match.Value;
                }
                var (exitCode, _) = await ProcessRunner.RunCaptureWithExitAsync(
                    "powercfg.exe", new[] { "/setactive", guid });
                return exitCode == 0
                    ? L.T("✅ خطة الطاقة اتفعّلت.", "✅ Power plan active.")
                    : L.T("⚠️ خطة الطاقة اترفضت على الجهاز ده.",
                          "⚠️ The power plan was refused on this machine.");
            }),

        Tool("🎮 وضع اللعب: تشغيل/إيقاف", "🎮 Game Mode on/off",
            "تحسين الويندوز للألعاب", "Windows gaming optimization",
            () =>
            {
                int pick = PickOneFromList("وضع اللعب:", "Game Mode:",
                    new List<string> { L.T("تشغيله", "Enable it"),
                                       L.T("إيقافه", "Disable it") });
                if (pick < 0) return Task.FromResult<string?>(L.Cancelled);
                bool enable = pick == 0;
                RegistryTools.SetGameMode(enable);
                return Task.FromResult<string?>(enable
                    ? L.T("✅ وضع اللعب شغال.", "✅ Game Mode on.")
                    : L.T("✅ وضع اللعب مقفول.", "✅ Game Mode off."));
            }),

        Tool("🖱️ تسريع الماوس: إيقاف/تشغيل", "🖱️ Mouse acceleration off/on",
            "إيقافه أدق في ألعاب التصويب", "Off is more precise for FPS games",
            () =>
            {
                int pick = PickOneFromList("تسريع الماوس:", "Mouse acceleration:",
                    new List<string> { L.T("إيقافه", "Disable it"),
                                       L.T("تشغيله", "Enable it") });
                if (pick < 0) return Task.FromResult<string?>(L.Cancelled);
                bool disable = pick == 0;
                RegistryTools.SetMouseAcceleration(!disable);
                return Task.FromResult<string?>(L.T(
                    "✅ اتطبق. سجّل خروج ودخول عشان يثبت في كل البرامج.",
                    "✅ Applied. Sign out and back in for it to apply everywhere."));
            }),

        Tool("✨ المؤثرات البصرية: أداء/افتراضي", "✨ Visual effects: performance/default",
            "تقليل المؤثرات يسرّع الأجهزة الضعيفة", "Fewer effects speed up weaker PCs",
            () =>
            {
                int pick = PickOneFromList("المؤثرات البصرية:", "Visual effects:",
                    new List<string> { L.T("وضع الأداء", "Performance mode"),
                                       L.T("الافتراضي", "Default") });
                if (pick < 0) return Task.FromResult<string?>(L.Cancelled);
                bool performance = pick == 0;
                RegistryTools.SetVisualEffectsPerformance(performance);
                return Task.FromResult<string?>(L.T(
                    "✅ اتطبق. إعادة تشغيل الجهاز تكمّل التطبيق.",
                    "✅ Applied. Restart to fully apply."));
            }),


        Tool("🔥 أعلى البرامج استهلاكاً للرام", "🔥 Top processes by RAM",
            "مين واكل الذاكرة دلوقتي", "Who is eating memory right now",
            () => Heavy(() =>
            {
                var lines = new List<string>();
                foreach (var proc in SystemInfo.TopProcessesByMemory(20))
                {
                    try { lines.Add($"{proc.ProcessName,-32} {SystemInfo.FormatBytes(proc.WorkingSet64),12}  PID {proc.Id}"); }
                    catch { /* exited */ }
                }
                return Lines(lines);
            })),

        Tool("💾 إيقاف/تشغيل الإسبات", "💾 Hibernate off/on",
            "إيقافه يحرر مساحة كبيرة من قرص النظام (مسؤول)",
            "Turning it off frees significant disk space (admin)",
            async () =>
            {
                if (!RequireAdmin()) return null;
                int pick = PickOneFromList("الإسبات:", "Hibernate:",
                    new List<string> { L.T("إيقافه وتحرير مساحته", "Turn off and free space"),
                                       L.T("تشغيله", "Turn on") });
                if (pick < 0) return L.Cancelled;
                bool off = pick == 0;
                await ProcessRunner.RunCaptureAsync("powercfg.exe",
                    new[] { "/hibernate", off ? "off" : "on" });
                return off
                    ? L.T("✅ الإسبات مقفول والمساحة اتحررت.", "✅ Hibernate off, space freed.")
                    : L.T("✅ الإسبات شغال.", "✅ Hibernate on.");
            }),

        Tool("💽 تحسين قرص النظام (TRIM/Defrag)", "💽 Optimize system drive",
            "تحسين SSD أو إلغاء تجزئة HDD (مسؤول)", "SSD trim or HDD defrag (admin)",
            async () =>
            {
                if (!RequireAdmin()) return null;
                string drive = (Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\").TrimEnd('\\');
                if (!Confirm($"تحسين قرص {drive}؟ ممكن ياخد وقت.", $"Optimize drive {drive}? It may take a while."))
                    return L.Cancelled;
                Log(L.Working);
                string output = await ProcessRunner.RunCaptureAsync("defrag.exe",
                    new[] { drive, "/O", "/U" }, timeoutSeconds: 1800);
                return output;
            })
    };
}
