using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using DjnToolbox.Services;
using Microsoft.Win32;

namespace DjnToolbox;

/// <summary>Smart maintenance suite plus extended tools for every section.</summary>
public partial class MainWindow
{
    // ---------------- Smart Maintenance ----------------
    private List<ToolItem> SmartTools() => new()
    {
        Tool("👑 صيانة شاملة بضغطة واحدة", "👑 One-click full maintenance",
            "فحص ثم تنضيف المؤقتات والسلة وكاش المتصفحات وDNS بعد تأكيدك",
            "Scan, then clean temp, Recycle Bin, browser caches and DNS after your confirmation",
            async () =>
            {
                Log(L.T("جاري الفحص الشامل...", "Running full scan..."));
                var browserCaches = CleanupTools.BrowserCaches();
                long userTemp = await Task.Run(() => CleanupTools.FolderSize(CleanupTools.UserTemp));
                long browserSize = await Task.Run(() =>
                    browserCaches.Sum(c => CleanupTools.FolderSize(c.Path)));
                long wer = await Task.Run(() => CleanupTools.FolderSize(CleanupTools.WerReports));
                long shader = await Task.Run(() => CleanupTools.FolderSize(CleanupTools.ShaderCache));
                long total = userTemp + browserSize + wer + shader;
                string report = Lines(new[]
                {
                    L.HealthScore(SystemInfo.HealthScore()),
                    $"{L.T("مؤقت المستخدم", "User temp")}: {SystemInfo.FormatBytes(userTemp)}",
                    $"{L.T("كاش المتصفحات", "Browser caches")}: {SystemInfo.FormatBytes(browserSize)}",
                    $"{L.T("تقارير الأخطاء", "Error reports")}: {SystemInfo.FormatBytes(wer)}",
                    $"{L.T("كاش الشيدر", "Shader cache")}: {SystemInfo.FormatBytes(shader)}",
                    $"{L.T("الإجمالي القابل للتحرير", "Total reclaimable")}: {SystemInfo.FormatBytes(total)}",
                    L.T("+ إفراغ سلة المحذوفات ومسح كاش DNS", "+ empty Recycle Bin and flush DNS")
                });
                SetOutput(report);
                if (!Confirm("تنفيذ الصيانة الشاملة دلوقتي؟ اقفل المتصفح الأول.",
                             "Run full maintenance now? Close browsers first."))
                    return L.Cancelled;
                long freed = await Task.Run(() =>
                    CleanupTools.ClearFolder(CleanupTools.UserTemp)
                    + browserCaches.Sum(c => CleanupTools.ClearFolder(c.Path))
                    + CleanupTools.ClearFolder(CleanupTools.WerReports)
                    + CleanupTools.ClearFolder(CleanupTools.ShaderCache));
                try { CleanupTools.EmptyRecycleBin(); } catch { /* empty already */ }
                InternalTools.FlushDns();
                return report + "\n\n" + L.T(
                    $"✅ الصيانة خلصت. اتحرر {SystemInfo.FormatBytes(freed)} + السلة فاضية + DNS نضيف. صحة الجهاز دلوقتي: {SystemInfo.HealthScore()}/100",
                    $"✅ Maintenance done. Freed {SystemInfo.FormatBytes(freed)} + Recycle Bin empty + DNS flushed. Health now: {SystemInfo.HealthScore()}/100");
            }),

        Tool("🩺 تقرير صحة ذكي", "🩺 Smart health report",
            "تشخيص شامل: مساحة ورام وبدء تشغيل وتعريفات وحماية",
            "Full diagnosis: space, RAM, startup, drivers, protection",
            () => Heavy(() =>
            {
                var lines = new List<string> { L.HealthScore(SystemInfo.HealthScore()), "" };
                var sys = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\");
                double freePct = 100.0 * sys.AvailableFreeSpace / sys.TotalSize;
                lines.Add($"{(freePct < 10 ? "⚠️" : "✅")} {L.T("مساحة قرص النظام الفاضية", "System drive free")}: {freePct:N1}%");
                var (ramPct, _, _) = SystemInfo.RamUsage();
                lines.Add($"{(ramPct > 85 ? "⚠️" : "✅")} {L.T("استهلاك الرام", "RAM usage")}: {ramPct}%");
                long temp = CleanupTools.FolderSize(CleanupTools.UserTemp);
                lines.Add($"{(temp > 1024L * 1024 * 1024 ? "⚠️" : "✅")} {L.T("ملفات مؤقتة", "Temp files")}: {SystemInfo.FormatBytes(temp)}");
                int startup = WmiTools.StartupItems().Count;
                lines.Add($"{(startup > 15 ? "⚠️" : "✅")} {L.T("برامج بدء التشغيل", "Startup programs")}: {startup}");
                int problems = WmiTools.ProblemDevices().Count;
                lines.Add($"{(problems > 0 ? "⚠️" : "✅")} {L.T("مشاكل تعريفات", "Driver problems")}: {problems}");
                lines.Add("");
                lines.Add(WmiTools.DefenderStatus());
                lines.Add("");
                lines.Add(L.T("💡 الصيانة الشاملة بضغطة واحدة تصلح أغلب التحذيرات دي.",
                              "💡 One-click maintenance fixes most of these warnings."));
                return Lines(lines);
            })),

        Tool("🎮 وضع تعزيز الألعاب", "🎮 Gaming boost mode",
            "خطة أداء قصوى + وضع اللعب + تحرير رام",
            "Ultimate power plan + Game Mode + free RAM",
            async () =>
            {
                if (!Confirm("تفعيل وضع تعزيز الألعاب؟", "Enable gaming boost mode?"))
                    return L.Cancelled;
                RegistryTools.SetGameMode(true);
                string output = await ProcessRunner.RunCaptureAsync("powercfg.exe",
                    new[] { "/duplicatescheme", "e9a42b02-d5df-448d-aa00-03f14749eb61" });
                var match = Regex.Match(output,
                    "[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");
                if (match.Success)
                    await ProcessRunner.RunCaptureAsync("powercfg.exe", new[] { "/setactive", match.Value });
                int trimmed = await Task.Run(FreeWorkingSets);
                return L.T($"🎮 وضع الألعاب شغال. اتحررت رام من {trimmed} عملية. استمتع!",
                           $"🎮 Gaming boost on. Trimmed RAM from {trimmed} processes. Enjoy!");
            }),

        Tool("🧠 تحرير الرام", "🧠 Free up RAM",
            "تقليص ذاكرة العمليات الخاملة", "Trim idle processes' memory",
            async () =>
            {
                var (before, _, _) = SystemInfo.RamUsage();
                int trimmed = await Task.Run(FreeWorkingSets);
                await Task.Delay(600);
                var (after, _, _) = SystemInfo.RamUsage();
                return L.T($"✅ اتقلصت ذاكرة {trimmed} عملية. استهلاك الرام: {before}% ← {after}%",
                           $"✅ Trimmed {trimmed} processes. RAM usage: {before}% → {after}%");
            }),

        Tool("💾 نسخ احتياطي لمجلداتك المهمة", "💾 Back up your important folders",
            "سطح المكتب والمستندات والصور في ملفات ZIP",
            "Desktop, Documents and Pictures as ZIP files",
            async () =>
            {
                string? dest = PickFolder("مكان حفظ النسخ الاحتياطية", "Where to save backups");
                if (dest == null) return null;
                Log(L.Working);
                return await Task.Run(() =>
                {
                    var folders = new[]
                    {
                        Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                        Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)
                    };
                    var lines = new List<string>();
                    foreach (string folder in folders.Where(Directory.Exists))
                    {
                        try
                        {
                            string zip = FileTools.BackupFolderToZip(folder, dest);
                            lines.Add($"✅ {Path.GetFileName(folder)}: {SystemInfo.FormatBytes(new FileInfo(zip).Length)}");
                        }
                        catch (Exception ex)
                        {
                            lines.Add($"⚠️ {Path.GetFileName(folder)}: {ex.Message}");
                        }
                    }
                    return Lines(lines);
                });
            }),

        Tool("🧾 نسخة احتياطية من الريجستري", "🧾 Registry backup",
            "تصدير إعدادات المستخدم لملف استرجاع", "Export user settings to a restore file",
            async () =>
            {
                string path = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                    $"registry-backup-{DateTime.Now:yyyyMMdd-HHmm}.reg");
                await ProcessRunner.RunCaptureAsync("reg.exe",
                    new[] { "export", @"HKCU", path, "/y" }, timeoutSeconds: 300);
                return File.Exists(path)
                    ? L.T($"✅ النسخة على سطح المكتب: {path}", $"✅ Backup on Desktop: {path}")
                    : L.T("⚠️ تعذر التصدير.", "⚠️ Export failed.");
            }),

        Tool("🧩 نسخة احتياطية من التعريفات", "🧩 Driver backup",
            "تصدير كل التعريفات لمجلد (مسؤول)", "Export all drivers to a folder (admin)",
            async () =>
            {
                if (!RequireAdmin()) return null;
                string? dest = PickFolder("مكان حفظ التعريفات", "Where to save drivers");
                if (dest == null) return null;
                Log(L.Working);
                string output = await ProcessRunner.RunCaptureAsync("pnputil.exe",
                    new[] { "/export-driver", "*", dest }, timeoutSeconds: 1800);
                return output + "\n" + L.T($"✅ التعريفات في {dest}", $"✅ Drivers saved to {dest}");
            }),

        Tool("🕰️ ملفات قديمة كبيرة", "🕰️ Old large files",
            "ملفات أكبر من 100 ميجا ومتلمستش من 6 شهور",
            "Files over 100 MB untouched for 6 months",
            async () =>
            {
                string? folder = PickFolder("اختار المجلد", "Pick a folder");
                if (folder == null) return null;
                Log(L.Working);
                return await Task.Run(() =>
                {
                    var cutoff = DateTime.Now.AddMonths(-6);
                    var old = new List<FileInfo>();
                    foreach (string path in FileTools.SafeEnumerateFiles(folder))
                    {
                        try
                        {
                            var info = new FileInfo(path);
                            if (info.Length > 100L * 1024 * 1024 && info.LastAccessTime < cutoff)
                                old.Add(info);
                        }
                        catch { /* vanished */ }
                    }
                    return old.Count == 0
                        ? L.T("مفيش ملفات قديمة كبيرة 🎉", "No old large files 🎉")
                        : Lines(old.OrderByDescending(f => f.Length)
                            .Select(f => $"{SystemInfo.FormatBytes(f.Length),12}  {f.LastAccessTime:yyyy-MM-dd}  {f.FullName}"));
                });
            }),

        Tool("⏰ صيانة أسبوعية مجدولة", "⏰ Weekly maintenance reminder",
            "الأداة تفتح كل جمعة 6 مساءً للصيانة", "Open the toolbox every Friday 6 PM",
            async () =>
            {
                string exe = Environment.ProcessPath ?? "Djn.exe";
                bool create = Confirm("إنشاء مهمة أسبوعية؟ (لا = حذفها)",
                    "Create the weekly task? (No = delete it)");
                if (create)
                {
                    await ProcessRunner.RunCaptureAsync("schtasks.exe", new[]
                    {
                        "/create", "/tn", "Djn Weekly Maintenance",
                        "/tr", $"\"{exe}\"", "/sc", "WEEKLY", "/d", "FRI", "/st", "18:00", "/f"
                    });
                    return L.T("✅ المهمة اتعملت: كل جمعة 6 مساءً.", "✅ Task created: every Friday 6 PM.");
                }
                await ProcessRunner.RunCaptureAsync("schtasks.exe", new[]
                {
                    "/delete", "/tn", "Djn Weekly Maintenance", "/f"
                });
                return L.T("✅ المهمة اتحذفت.", "✅ Task deleted.");
            }),

        Tool("☠️ إنهاء عملية بالاسم", "☠️ Kill process by name",
            "إغلاق برنامج عالق — العمليات النظامية محمية",
            "Close a stuck app — system processes are protected",
            async () =>
            {
                string? name = AskText("اسم العملية (مثال: chrome):", "Process name (e.g. chrome):");
                if (string.IsNullOrWhiteSpace(name)) return null;
                string clean = Path.GetFileNameWithoutExtension(name.Trim());
                string[] protectedNames =
                {
                    "system", "idle", "csrss", "wininit", "winlogon", "services",
                    "lsass", "svchost", "dwm", "explorer", "registry", "smss"
                };
                if (protectedNames.Contains(clean.ToLowerInvariant()))
                    return L.T("⛔ دي عملية نظام محمية، مش هقفلها.", "⛔ Protected system process, refusing to kill it.");
                var procs = Process.GetProcessesByName(clean);
                if (procs.Length == 0)
                    return L.T($"مفيش عملية باسم {clean} شغالة.", $"No running process named {clean}.");
                if (!Confirm($"إنهاء {procs.Length} عملية باسم {clean}؟ شغل غير محفوظ فيها هيضيع.",
                             $"Kill {procs.Length} process(es) named {clean}? Unsaved work will be lost."))
                    return L.Cancelled;
                int killed = await Task.Run(() =>
                {
                    int count = 0;
                    foreach (var proc in procs)
                    {
                        try { proc.Kill(); count++; } catch { /* access denied */ }
                    }
                    return count;
                });
                return L.T($"✅ اتقفلت {killed} عملية.", $"✅ Killed {killed} process(es).");
            }),

        Tool("🔍 تدقيق أمني شامل", "🔍 Full security audit",
            "بدء تشغيل ومهام مجدولة ومنافذ وبرامج مشبوهة المكان",
            "Startup, scheduled tasks, ports, suspicious locations",
            async () =>
            {
                Log(L.Working);
                var lines = new List<string> { RegistryTools.SecurityPosture(), "" };
                lines.Add(WmiTools.DefenderStatus());
                lines.Add("");
                lines.Add($"{L.T("برامج بدء التشغيل", "Startup programs")}: {WmiTools.StartupItems().Count}");
                lines.Add($"{L.T("منافذ مستمعة", "Listening ports")}: {NetworkTools.ListeningPorts().Count}");
                lines.Add($"{L.T("مشاكل تعريفات", "Driver problems")}: {WmiTools.ProblemDevices().Count}");
                var suspicious = await Task.Run(SuspiciousProcesses);
                lines.Add("");
                lines.Add(suspicious.Count == 0
                    ? L.T("✅ مفيش عمليات شغالة من مجلدات مؤقتة.", "✅ No processes running from temp folders.")
                    : L.T("⚠️ عمليات شغالة من أماكن مشبوهة:\n", "⚠️ Processes running from suspicious locations:\n")
                      + Lines(suspicious));
                return Lines(lines);
            })
    };

    [DllImport("psapi.dll")]
    private static extern bool EmptyWorkingSet(IntPtr process);

    private static int FreeWorkingSets()
    {
        int trimmed = 0;
        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                if (EmptyWorkingSet(proc.Handle)) trimmed++;
            }
            catch { /* access denied for system processes */ }
            finally { proc.Dispose(); }
        }
        return trimmed;
    }

    private static List<string> SuspiciousProcesses()
    {
        string temp = Path.GetTempPath();
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var result = new List<string>();
        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                string? path = proc.MainModule?.FileName;
                if (path != null && (path.StartsWith(temp, StringComparison.OrdinalIgnoreCase)
                                     || path.StartsWith(appData, StringComparison.OrdinalIgnoreCase)))
                    result.Add($"{proc.ProcessName} (PID {proc.Id}) — {path}");
            }
            catch { /* access denied */ }
            finally { proc.Dispose(); }
        }
        return result;
    }

    // ---------------- More performance ----------------
    private List<ToolItem> MorePerformanceTools() => new()
    {
        ToggleTool("🌙 الوضع الليلي/النهاري", "🌙 Dark / light mode",
            "مظهر الويندوز والبرامج", "Windows and apps appearance",
            "تشغيل الوضع الليلي؟ (لا = النهاري)", "Enable dark mode? (No = light)",
            enabled =>
            {
                RegistryTools.Set(RegistryHive.CurrentUser,
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    "AppsUseLightTheme", enabled ? 0 : 1, RegistryValueKind.DWord);
                RegistryTools.Set(RegistryHive.CurrentUser,
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    "SystemUsesLightTheme", enabled ? 0 : 1, RegistryValueKind.DWord);
            }),

        ToggleTool("📄 إظهار امتدادات الملفات", "📄 Show file extensions",
            "حماية من ملفات متنكرة", "Protection against disguised files",
            "إظهار الامتدادات؟ (لا = إخفاؤها)", "Show extensions? (No = hide)",
            show => RegistryTools.Set(RegistryHive.CurrentUser,
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced",
                "HideFileExt", show ? 0 : 1, RegistryValueKind.DWord)),

        ToggleTool("👁️ إظهار الملفات المخفية", "👁️ Show hidden files",
            "للمستخدمين المتقدمين", "For advanced users",
            "إظهار المخفي؟ (لا = إخفاؤه)", "Show hidden? (No = hide)",
            show => RegistryTools.Set(RegistryHive.CurrentUser,
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced",
                "Hidden", show ? 1 : 2, RegistryValueKind.DWord)),

        ToggleTool("🎞️ شفافية الواجهة", "🎞️ UI transparency",
            "إيقافها يوفر موارد", "Turning it off saves resources",
            "تشغيل الشفافية؟ (لا = إيقافها)", "Enable transparency? (No = disable)",
            enabled => RegistryTools.Set(RegistryHive.CurrentUser,
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "EnableTransparency", enabled ? 1 : 0, RegistryValueKind.DWord)),

        Tool("🎯 جدولة كارت الشاشة HAGS", "🎯 GPU scheduling (HAGS)",
            "تقليل تأخير الألعاب على كروت حديثة (مسؤول)",
            "Lower game latency on modern GPUs (admin)",
            () =>
            {
                if (!RequireAdmin()) return Task.FromResult<string?>(null);
                bool enable = Confirm("تفعيل HAGS؟ يحتاج إعادة تشغيل. (لا = إيقافه)",
                    "Enable HAGS? Restart required. (No = disable)");
                RegistryTools.Set(RegistryHive.LocalMachine,
                    @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers",
                    "HwSchMode", enable ? 2 : 1, RegistryValueKind.DWord);
                return Task.FromResult<string?>(L.T(
                    "✅ اتطبق. أعد تشغيل الجهاز.", "✅ Applied. Restart the PC."));
            }),

        Tool("📏 مسارات طويلة Long Paths", "📏 Long paths support",
            "إلغاء حد 260 حرف لمسارات الملفات (مسؤول)",
            "Remove the 260-char path limit (admin)",
            () =>
            {
                if (!RequireAdmin()) return Task.FromResult<string?>(null);
                RegistryTools.Set(RegistryHive.LocalMachine,
                    @"SYSTEM\CurrentControlSet\Control\FileSystem",
                    "LongPathsEnabled", 1, RegistryValueKind.DWord);
                return Task.FromResult<string?>(L.T(
                    "✅ المسارات الطويلة مفعّلة بعد إعادة التشغيل.",
                    "✅ Long paths enabled after restart."));
            })
    };

    private ToolItem ToggleTool(string ar, string en, string descAr, string descEn,
        string askAr, string askEn, Action<bool> apply) =>
        Tool(ar, en, descAr, descEn, () =>
        {
            bool enable = Confirm(askAr, askEn);
            apply(enable);
            return Task.FromResult<string?>(L.T("✅ اتطبق.", "✅ Applied."));
        });

    // ---------------- More network ----------------
    private List<ToolItem> MoreNetworkTools() => new()
    {
        Tool("🏆 مقارنة سرعة خوادم DNS", "🏆 DNS server benchmark",
            "أي DNS أسرع على شبكتك؟", "Which DNS is fastest on your network?",
            async () =>
            {
                Log(L.Working);
                var results = new List<string>();
                foreach (string host in new[] { "8.8.8.8", "1.1.1.1", "9.9.9.9", "208.67.222.222" })
                    results.Add(await NetworkTools.PingSummaryAsync(host));
                return Lines(results) + "\n\n" + L.T(
                    "💡 الأقل مللي ثانية هو الأسرع. غيّره من أداة تغيير DNS.",
                    "💡 Lowest ms wins. Change it with the Change DNS tool.");
            }),

        Tool("📈 مراقبة استهلاك الشبكة", "📈 Live bandwidth monitor",
            "قياس التحميل والرفع لمدة 5 ثواني", "Measure download/upload for 5 seconds",
            async () =>
            {
                (long received, long sent) Snapshot()
                {
                    long r = 0, s = 0;
                    foreach (var nic in NetworkInterface.GetAllNetworkInterfaces()
                                 .Where(n => n.OperationalStatus == OperationalStatus.Up
                                             && n.NetworkInterfaceType != NetworkInterfaceType.Loopback))
                    {
                        var stats = nic.GetIPStatistics();
                        r += stats.BytesReceived;
                        s += stats.BytesSent;
                    }
                    return (r, s);
                }
                var first = Snapshot();
                Log(L.T("جاري القياس 5 ثواني...", "Measuring for 5 seconds..."));
                await Task.Delay(5000);
                var second = Snapshot();
                double downMbps = (second.received - first.received) * 8.0 / 5 / 1_000_000;
                double upMbps = (second.sent - first.sent) * 8.0 / 5 / 1_000_000;
                return L.T($"⬇️ تحميل: {downMbps:N2} Mbps\n⬆️ رفع: {upMbps:N2} Mbps",
                           $"⬇️ Download: {downMbps:N2} Mbps\n⬆️ Upload: {upMbps:N2} Mbps");
            }),

        Tool("🔄 تجديد عنوان IP", "🔄 Renew IP address",
            "تحرير وطلب عنوان جديد من الراوتر", "Release and request a new address",
            async () =>
            {
                await ProcessRunner.RunCaptureAsync("ipconfig.exe", new[] { "/release" }, timeoutSeconds: 60);
                string output = await ProcessRunner.RunCaptureAsync("ipconfig.exe",
                    new[] { "/renew" }, timeoutSeconds: 120);
                return output;
            }),

        Tool("💾 تصدير شبكات الواي فاي", "💾 Export Wi-Fi profiles",
            "نسخة احتياطية من الشبكات من غير كلمات سر",
            "Back up networks without passwords",
            async () =>
            {
                string? dest = PickFolder("مكان التصدير", "Export folder");
                if (dest == null) return null;
                string output = await ProcessRunner.RunCaptureAsync("netsh.exe",
                    new[] { "wlan", "export", "profile", $"folder={dest}" });
                return output + "\n" + L.T($"✅ اتصدرت في {dest}", $"✅ Exported to {dest}");
            })
    };

    // ---------------- More security ----------------
    private List<ToolItem> MoreSecurityTools() => new()
    {
        Tool("🧩 إضافات المتصفحات", "🧩 Browser extensions",
            "إضافات كروم وإيدج المثبتة", "Installed Chrome and Edge extensions",
            () => Heavy(() =>
            {
                var lines = new List<string>();
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                foreach (var (name, path) in new[]
                {
                    ("Chrome", Path.Combine(local, "Google", "Chrome", "User Data", "Default", "Extensions")),
                    ("Edge", Path.Combine(local, "Microsoft", "Edge", "User Data", "Default", "Extensions"))
                })
                {
                    if (!Directory.Exists(path)) continue;
                    var ids = Directory.EnumerateDirectories(path)
                        .Select(Path.GetFileName).ToList();
                    lines.Add($"{name}: {ids.Count} {L.T("إضافة", "extensions")}");
                    lines.AddRange(ids.Select(id => "    " + id));
                }
                return lines.Count == 0
                    ? L.T("مفيش إضافات لقيناها.", "No extensions found.")
                    : Lines(lines);
            })),

        Tool("📝 فحص ملف Hosts", "📝 Hosts file check",
            "تحويلات مشبوهة لمواقع؟", "Suspicious site redirects?",
            () => Heavy(() =>
            {
                string hosts = Path.Combine(Environment.SystemDirectory, "drivers", "etc", "hosts");
                var entries = File.ReadAllLines(hosts)
                    .Select(l => l.Trim())
                    .Where(l => l.Length > 0 && !l.StartsWith('#'))
                    .ToList();
                return entries.Count == 0
                    ? L.T("✅ ملف Hosts نضيف، مفيش تحويلات.", "✅ Hosts file is clean, no redirects.")
                    : L.T("⚠️ تحويلات موجودة — راجعها لو مش انت اللي عملتها:\n",
                          "⚠️ Redirect entries found — review them if you did not add them:\n")
                      + Lines(entries);
            })),

        Tool("🎥 خصوصية الكاميرا والمايك", "🎥 Camera & mic privacy",
            "مين يقدر يستخدمهم من البرامج", "Which apps can use them",
            () =>
            {
                ProcessRunner.Launch("ms-settings:privacy-webcam");
                return Task.FromResult<string?>(L.T(
                    "اتفتحت إعدادات الكاميرا. المايك في نفس قسم الخصوصية.",
                    "Camera settings opened. Microphone is in the same privacy section."));
            }),

        Tool("📍 خصوصية الموقع", "📍 Location privacy",
            "البرامج اللي تعرف مكانك", "Apps that know your location",
            () => { ProcessRunner.Launch("ms-settings:privacy-location"); return Task.FromResult<string?>(null); }),

        Tool("🕵️ عمليات من أماكن مشبوهة", "🕵️ Suspicious-location processes",
            "برامج شغالة من مجلدات مؤقتة", "Programs running from temp folders",
            async () =>
            {
                var suspicious = await Task.Run(SuspiciousProcesses);
                return suspicious.Count == 0
                    ? L.T("✅ مفيش عمليات مشبوهة المكان.", "✅ No suspicious-location processes.")
                    : Lines(suspicious);
            })
    };

    // ---------------- More system ----------------
    private List<ToolItem> MoreSystemTools() => new()
    {
        Tool("🪟 ميزات الويندوز المفعّلة", "🪟 Enabled Windows features",
            "Hyper-V وWSL وغيرها", "Hyper-V, WSL and more",
            async () =>
            {
                Log(L.Working);
                string output = await ProcessRunner.RunCaptureAsync("dism.exe",
                    new[] { "/Online", "/Get-Features", "/Format:Table" }, timeoutSeconds: 300);
                var enabled = output.Split('\n')
                    .Where(l => l.Contains("Enabled"))
                    .Select(l => l.Trim())
                    .ToList();
                return enabled.Count == 0 ? output : Lines(enabled);
            }),

        Tool("👻 نسخ الظل Shadow Copies", "👻 Shadow copies",
            "نسخ استرجاع النظام المخزنة (مسؤول)", "Stored system restore snapshots (admin)",
            async () =>
            {
                if (!RequireAdmin()) return null;
                return await ProcessRunner.RunCaptureAsync("vssadmin.exe",
                    new[] { "list", "shadows" }, timeoutSeconds: 120);
            }),

        Tool("↩️ استعادة النظام", "↩️ System Restore",
            "الرجوع لنقطة استعادة سابقة", "Roll back to a previous restore point",
            () => { ProcessRunner.Launch("rstrui.exe"); return Task.FromResult<string?>(null); }),

        Tool("🆘 إعدادات الاسترداد", "🆘 Recovery settings",
            "إعادة ضبط الويندوز وخيارات الإقلاع", "Reset Windows and boot options",
            () => { ProcessRunner.Launch("ms-settings:recovery"); return Task.FromResult<string?>(null); }),

        Tool("🔎 العدسة المكبرة", "🔎 Magnifier",
            "تكبير الشاشة", "Screen magnification",
            () => { ProcessRunner.Launch("magnify.exe"); return Task.FromResult<string?>(null); }),

        Tool("📤 تصدير قائمة البرامج", "📤 Export installed apps list",
            "ملف نصي على سطح المكتب", "Text file on the Desktop",
            () => Heavy(() =>
            {
                var apps = RegistryTools.InstalledPrograms();
                string path = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                    $"installed-apps-{DateTime.Now:yyyyMMdd}.txt");
                File.WriteAllLines(path, apps);
                return L.T($"✅ {apps.Count} برنامج في {path}", $"✅ {apps.Count} apps in {path}");
            }))
    };

    // ---------------- More utilities ----------------
    private readonly Stopwatch _stopwatch = new();

    private List<ToolItem> MoreUtilityTools() => new()
    {
        Tool("🆔 مولّد UUID", "🆔 UUID generator",
            "معرّف فريد ونسخه", "Unique ID, copied for you",
            () =>
            {
                string uuid = Guid.NewGuid().ToString();
                System.Windows.Clipboard.SetText(uuid);
                return Task.FromResult<string?>($"{uuid}\n\n{L.T("(اتنسخ)", "(copied)")}");
            }),

        Tool("🧾 تنسيق والتحقق من JSON", "🧾 Format & validate JSON",
            "تنسيق جميل أو رسالة خطأ واضحة", "Pretty-print or a clear error",
            () =>
            {
                string? input = AskText("الصق JSON:", "Paste JSON:");
                if (string.IsNullOrWhiteSpace(input)) return Task.FromResult<string?>(null);
                try
                {
                    using var doc = JsonDocument.Parse(input);
                    string pretty = JsonSerializer.Serialize(doc.RootElement,
                        new JsonSerializerOptions { WriteIndented = true });
                    return Task.FromResult<string?>("✅ JSON " + L.T("سليم", "valid") + "\n\n" + pretty);
                }
                catch (JsonException ex)
                {
                    return Task.FromResult<string?>(
                        L.T($"❌ JSON غير سليم: {ex.Message}", $"❌ Invalid JSON: {ex.Message}"));
                }
            }),

        Tool("🎨 تحويل ألوان HEX/RGB", "🎨 HEX/RGB color converter",
            "مثال: #FFC83C أو 255,200,60", "e.g. #FFC83C or 255,200,60",
            () =>
            {
                string? input = AskText("اللون:", "Color:", "#FFC83C");
                if (input == null) return Task.FromResult<string?>(null);
                input = input.Trim();
                try
                {
                    int r, g, b;
                    if (input.StartsWith('#') && input.Length == 7)
                    {
                        r = Convert.ToInt32(input.Substring(1, 2), 16);
                        g = Convert.ToInt32(input.Substring(3, 2), 16);
                        b = Convert.ToInt32(input.Substring(5, 2), 16);
                    }
                    else
                    {
                        var parts = input.Split(',').Select(p => int.Parse(p.Trim())).ToArray();
                        (r, g, b) = (parts[0], parts[1], parts[2]);
                    }
                    return Task.FromResult<string?>(
                        $"HEX: #{r:X2}{g:X2}{b:X2}\nRGB: rgb({r}, {g}, {b})");
                }
                catch
                {
                    return Task.FromResult<string?>(L.T("⚠️ صيغة لون غير صالحة.", "⚠️ Invalid color format."));
                }
            }),

        Tool("🎲 رقم عشوائي", "🎲 Random number",
            "بين حدين تختارهم", "Between limits you choose",
            () =>
            {
                string? input = AskText("الصيغة: من-إلى (مثال 1-100):", "Format: from-to (e.g. 1-100):", "1-100");
                var parts = input?.Split('-');
                if (parts == null || parts.Length != 2
                    || !int.TryParse(parts[0], out int min)
                    || !int.TryParse(parts[1], out int max) || max <= min)
                    return Task.FromResult<string?>(L.T("⚠️ صيغة غير صالحة.", "⚠️ Invalid format."));
                int value = RandomNumberGenerator.GetInt32(min, max + 1);
                return Task.FromResult<string?>($"🎲 {value}");
            }),

        Tool("🌍 ساعة العالم", "🌍 World clock",
            "الوقت دلوقتي في مدن رئيسية", "Current time in major cities",
            () => Heavy(() =>
            {
                var cities = new (string Ar, string En, string Zone)[]
                {
                    ("القاهرة", "Cairo", "Egypt Standard Time"),
                    ("الرياض", "Riyadh", "Arab Standard Time"),
                    ("دبي", "Dubai", "Arabian Standard Time"),
                    ("لندن", "London", "GMT Standard Time"),
                    ("نيويورك", "New York", "Eastern Standard Time"),
                    ("طوكيو", "Tokyo", "Tokyo Standard Time")
                };
                var lines = new List<string>();
                foreach (var city in cities)
                {
                    try
                    {
                        var zone = TimeZoneInfo.FindSystemTimeZoneById(city.Zone);
                        var time = TimeZoneInfo.ConvertTime(DateTimeOffset.Now, zone);
                        lines.Add($"{L.T(city.Ar, city.En),-12} {time:HH:mm}  ({time:yyyy-MM-dd})");
                    }
                    catch { /* zone missing */ }
                }
                return Lines(lines);
            })),

        Tool("⏱️ ساعة إيقاف", "⏱️ Stopwatch",
            "دوس للبدء ودوس تاني للإيقاف", "Press to start, press again to stop",
            () =>
            {
                if (_stopwatch.IsRunning)
                {
                    _stopwatch.Stop();
                    string elapsed = _stopwatch.Elapsed.ToString(@"hh\:mm\:ss\.fff");
                    _stopwatch.Reset();
                    return Task.FromResult<string?>($"⏱️ {elapsed}");
                }
                _stopwatch.Start();
                return Task.FromResult<string?>(L.T(
                    "⏱️ بدأت. دوس على الأداة تاني للإيقاف.",
                    "⏱️ Started. Press the tool again to stop."));
            }),

        Tool("🔍 اختبار تعبير نمطي Regex", "🔍 Regex tester",
            "جرّب نمط على نص", "Test a pattern against text",
            () =>
            {
                string? pattern = AskText("النمط:", "Pattern:", @"\d+");
                if (pattern == null) return Task.FromResult<string?>(null);
                string? text = AskText("النص:", "Text:");
                if (text == null) return Task.FromResult<string?>(null);
                try
                {
                    var matches = Regex.Matches(text, pattern, RegexOptions.None,
                        TimeSpan.FromSeconds(2));
                    return Task.FromResult<string?>(matches.Count == 0
                        ? L.T("مفيش مطابقات.", "No matches.")
                        : $"{L.T("مطابقات", "Matches")}: {matches.Count}\n" +
                          Lines(matches.Take(50).Select(m => "• " + m.Value)));
                }
                catch (Exception ex)
                {
                    return Task.FromResult<string?>(
                        L.T($"⚠️ نمط غير صالح: {ex.Message}", $"⚠️ Invalid pattern: {ex.Message}"));
                }
            })
    };
}
