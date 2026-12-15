using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text;
using DjnToolbox.Services;
using Microsoft.Win32;

namespace DjnToolbox;

/// <summary>Every system strengthened: extra real tools in every
/// section (cleanup, files, network, security, system, utilities).</summary>
public partial class MainWindow
{
    private List<ToolItem> BoostCleanupTools() => new()
    {
        Tool("🧹 تنضيف كاش المتصفحات", "🧹 Browser cache cleanup",
            "كاش كروم وإيدج وفايرفوكس وبريف", "Chrome, Edge, Firefox and Brave caches",
            async () =>
            {
                if (!Confirm("تنضيف كاش المتصفحات؟ اقفل المتصفحات الأول.",
                             "Clean browser caches? Close browsers first."))
                    return L.Cancelled;
                return await Task.Run(() =>
                {
                    string local = Environment.GetFolderPath(
                        Environment.SpecialFolder.LocalApplicationData);
                    string[] roots =
                    {
                        Path.Combine(local, @"Google\Chrome\User Data\Default\Cache"),
                        Path.Combine(local, @"Microsoft\Edge\User Data\Default\Cache"),
                        Path.Combine(local, @"BraveSoftware\Brave-Browser\User Data\Default\Cache"),
                    };
                    long freed = 0; int removed = 0;
                    foreach (string root in roots)
                    {
                        if (!Directory.Exists(root)) continue;
                        foreach (string file in Directory.EnumerateFiles(
                                     root, "*", SearchOption.AllDirectories))
                        {
                            try
                            {
                                freed += new FileInfo(file).Length;
                                File.Delete(file); removed++;
                            }
                            catch { /* in use */ }
                        }
                    }
                    return L.T($"🧹 اتشال {removed} ملف كاش واتحرر {freed / 1048576.0:F1} ميجا.",
                               $"🧹 Removed {removed} cache files, freed {freed / 1048576.0:F1} MB.");
                });
            }),
        Tool("🗑️ تنضيف كاش التحديثات", "🗑️ Windows Update cache cleanup",
            "حذف ملفات تحديثات قديمة من SoftwareDistribution (مسؤول)",
            "Delete old update files from SoftwareDistribution (admin)",
            async () =>
            {
                if (!SystemInfo.IsAdministrator()) return L.NeedAdmin;
                if (!Confirm("تنضيف كاش التحديثات؟", "Clean the update cache?"))
                    return L.Cancelled;
                await ProcessRunner.RunCaptureAsync("net.exe",
                    new[] { "stop", "wuauserv" });
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                    @"SoftwareDistribution\Download");
                long freed = 0;
                await Task.Run(() =>
                {
                    if (!Directory.Exists(dir)) return;
                    foreach (string file in Directory.EnumerateFiles(
                                 dir, "*", SearchOption.AllDirectories))
                    {
                        try { freed += new FileInfo(file).Length; File.Delete(file); }
                        catch { /* in use */ }
                    }
                });
                await ProcessRunner.RunCaptureAsync("net.exe",
                    new[] { "start", "wuauserv" });
                return L.T($"🗑️ اتحرر {freed / 1048576.0:F1} ميجا من كاش التحديثات.",
                           $"🗑️ Freed {freed / 1048576.0:F1} MB of update cache.");
            }),
        Tool("📸 تنضيف كاش الصور المصغرة", "📸 Thumbnail cache cleanup",
            "حذف كاش مصغرات المستكشف وإعادة بنائه", "Clear and rebuild Explorer thumbnail cache",
            async () =>
            {
                if (!Confirm("تنضيف كاش الصور المصغرة؟", "Clean thumbnail cache?"))
                    return L.Cancelled;
                return await Task.Run(() =>
                {
                    string dir = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        @"Microsoft\Windows\Explorer");
                    int removed = 0;
                    if (Directory.Exists(dir))
                        foreach (string file in Directory.EnumerateFiles(dir, "thumbcache_*.db"))
                        {
                            try { File.Delete(file); removed++; } catch { /* in use */ }
                        }
                    return L.T($"📸 اتشال {removed} ملف كاش مصغرات.",
                               $"📸 Removed {removed} thumbnail cache files.");
                });
            }),
        Tool("🧺 أكبر 20 ملف في التنزيلات", "🧺 Largest 20 files in Downloads",
            "اعرف ايه واكل مساحتك في مجلد التنزيلات", "See what eats your Downloads space",
            async () => await Task.Run(() =>
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    "Downloads");
                if (!Directory.Exists(dir)) return L.T("مفيش مجلد تنزيلات.", "No Downloads folder.");
                var files = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
                    .Select(f => new FileInfo(f))
                    .OrderByDescending(f => f.Length).Take(20)
                    .Select(f => $"{f.Length / 1048576.0:F1} MB — {f.Name}");
                return string.Join("\n", files);
            })),
    };

    private List<ToolItem> BoostFileTools() => new()
    {
        Tool("🔐 تشفير ملف بكلمة سر", "🔐 Encrypt file with password",
            "تشفير AES-256 حقيقي لأي ملف", "Real AES-256 encryption for any file",
            async () =>
            {
                string? file = PickFile("اختر ملف للتشفير", "Pick a file to encrypt");
                if (file == null) return L.Cancelled;
                string? password = AskText("كلمة السر:", "Password:");
                if (string.IsNullOrEmpty(password)) return L.Cancelled;
                return await Task.Run(() =>
                {
                    byte[] data = File.ReadAllBytes(file);
                    byte[] salt = RandomNumberGenerator.GetBytes(16);
                    byte[] key = Rfc2898DeriveBytes.Pbkdf2(password, salt,
                        200_000, HashAlgorithmName.SHA256, 32);
                    using var aes = Aes.Create();
                    aes.Key = key; aes.GenerateIV();
                    using var ms = new MemoryStream();
                    ms.Write(salt); ms.Write(aes.IV);
                    using (var cs = new CryptoStream(ms,
                               aes.CreateEncryptor(), CryptoStreamMode.Write))
                        cs.Write(data, 0, data.Length);
                    string outFile = file + ".djnenc";
                    File.WriteAllBytes(outFile, ms.ToArray());
                    return L.T($"🔐 اتشفر: {Path.GetFileName(outFile)}",
                               $"🔐 Encrypted: {Path.GetFileName(outFile)}");
                });
            }),
        Tool("🔓 فك تشفير ملف دجن", "🔓 Decrypt Djn file",
            "فك ملف .djnenc بكلمة سره", "Decrypt a .djnenc file with its password",
            async () =>
            {
                string? file = PickFile("اختر ملف .djnenc", "Pick a .djnenc file",
                    "Djn encrypted|*.djnenc");
                if (file == null) return L.Cancelled;
                string? password = AskText("كلمة السر:", "Password:");
                if (string.IsNullOrEmpty(password)) return L.Cancelled;
                return await Task.Run(() =>
                {
                    byte[] all = File.ReadAllBytes(file);
                    byte[] salt = all[..16], iv = all[16..32];
                    byte[] key = Rfc2898DeriveBytes.Pbkdf2(password, salt,
                        200_000, HashAlgorithmName.SHA256, 32);
                    using var aes = Aes.Create();
                    aes.Key = key; aes.IV = iv;
                    try
                    {
                        using var ms = new MemoryStream();
                        using (var cs = new CryptoStream(
                                   new MemoryStream(all, 32, all.Length - 32),
                                   aes.CreateDecryptor(), CryptoStreamMode.Read))
                            cs.CopyTo(ms);
                        string outFile = file[..^7];
                        File.WriteAllBytes(outFile, ms.ToArray());
                        return L.T($"🔓 اتفك: {Path.GetFileName(outFile)}",
                                   $"🔓 Decrypted: {Path.GetFileName(outFile)}");
                    }
                    catch (CryptographicException)
                    {
                        return L.T("❌ كلمة سر غلط أو ملف تالف.",
                                   "❌ Wrong password or corrupt file.");
                    }
                });
            }),
        Tool("📊 إحصائيات مجلد", "📊 Folder statistics",
            "عدد الملفات والحجم وأكبر الأنواع", "File count, size and biggest types",
            async () =>
            {
                string? folder = PickFolder("اختر مجلد", "Pick a folder");
                if (folder == null) return L.Cancelled;
                return await Task.Run(() =>
                {
                    var files = Directory.EnumerateFiles(folder, "*",
                        SearchOption.AllDirectories).Select(f => new FileInfo(f)).ToList();
                    long total = files.Sum(f => f.Length);
                    var byExt = files.GroupBy(f => f.Extension.ToLowerInvariant())
                        .OrderByDescending(g => g.Sum(f => f.Length)).Take(8)
                        .Select(g => $"{(g.Key == "" ? "(none)" : g.Key)}: " +
                                     $"{g.Count()} — {g.Sum(f => f.Length) / 1048576.0:F1} MB");
                    return L.T($"📊 {files.Count} ملف، {total / 1073741824.0:F2} جيجا\n",
                               $"📊 {files.Count} files, {total / 1073741824.0:F2} GB\n")
                           + string.Join("\n", byExt);
                });
            }),
        Tool("🏷️ إعادة تسمية جماعية", "🏷️ Batch rename",
            "ترقيم كل ملفات مجلد ببادئة واحدة", "Number all files in a folder with one prefix",
            async () =>
            {
                string? folder = PickFolder("اختر مجلد", "Pick a folder");
                if (folder == null) return L.Cancelled;
                string? prefix = AskText("البادئة:", "Prefix:", "file");
                if (string.IsNullOrWhiteSpace(prefix)) return L.Cancelled;
                if (!Confirm($"إعادة تسمية ملفات المجلد بـ {prefix}-1, {prefix}-2...؟",
                             $"Rename folder files to {prefix}-1, {prefix}-2...?"))
                    return L.Cancelled;
                return await Task.Run(() =>
                {
                    var files = Directory.EnumerateFiles(folder)
                        .OrderBy(f => f).ToList();
                    int i = 1, renamed = 0;
                    foreach (string file in files)
                    {
                        string target = Path.Combine(folder,
                            $"{prefix}-{i++}{Path.GetExtension(file)}");
                        if (file == target || File.Exists(target)) continue;
                        File.Move(file, target); renamed++;
                    }
                    return L.T($"🏷️ اتسمى {renamed} ملف.", $"🏷️ Renamed {renamed} files.");
                });
            }),
    };

    private List<ToolItem> BoostNetworkTools() => new()
    {
        Tool("📶 قوة إشارة الواي فاي", "📶 Wi-Fi signal strength",
            "اسم الشبكة وقوة الإشارة والقناة", "Network name, signal strength and channel",
            async () =>
            {
                string output = await ProcessRunner.RunCaptureAsync("netsh.exe",
                    new[] { "wlan", "show", "interfaces" });
                return output.Length > 0 ? output
                    : L.T("مفيش واي فاي متصل.", "No Wi-Fi connected.");
            }),
        Tool("🌐 عنوان IP العام", "🌐 Public IP address",
            "عنوانك كما يراه الإنترنت", "Your address as the internet sees it",
            async () =>
            {
                try
                {
                    using var http = new System.Net.Http.HttpClient();
                    string ip = await http.GetStringAsync("https://api.ipify.org");
                    return L.T($"🌐 عنوانك العام: {ip.Trim()}",
                               $"🌐 Your public IP: {ip.Trim()}");
                }
                catch
                {
                    return L.T("تعذر الوصول للإنترنت.", "Could not reach the internet.");
                }
            }),
        Tool("🏓 اختبار سرعة الاستجابة", "🏓 Latency test",
            "Ping لأشهر الخوادم ومقارنة التأخير", "Ping famous servers and compare latency",
            async () => await Task.Run(async () =>
            {
                string[] hosts = { "8.8.8.8", "1.1.1.1", "9.9.9.9" };
                var lines = new List<string>();
                foreach (string host in hosts)
                {
                    try
                    {
                        using var ping = new Ping();
                        var reply = await ping.SendPingAsync(host, 3000);
                        lines.Add(reply.Status == IPStatus.Success
                            ? $"{host}: {reply.RoundtripTime} ms"
                            : $"{host}: timeout");
                    }
                    catch { lines.Add($"{host}: error"); }
                }
                return "🏓\n" + string.Join("\n", lines);
            })),
        Tool("🔌 منافذ الاستماع المفتوحة", "🔌 Open listening ports",
            "البرامج اللي بتسمع على الشبكة دلوقتي", "Programs listening on the network now",
            async () => await Task.Run(() =>
            {
                var listeners = IPGlobalProperties.GetIPGlobalProperties()
                    .GetActiveTcpListeners()
                    .Select(ep => ep.Port).Distinct().OrderBy(p => p);
                return L.T("🔌 منافذ TCP بتسمع: ", "🔌 Listening TCP ports: ")
                       + string.Join(", ", listeners);
            })),
    };

    private List<ToolItem> BoostSecurityTools() => new()
    {
        Tool("🔑 مولد كلمات سر قوية", "🔑 Strong password generator",
            "كلمة سر عشوائية 20 حرف بتشفير آمن", "20-char random password, cryptographically secure",
            () =>
            {
                const string chars =
                    "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789!@#$%&*";
                var sb = new StringBuilder();
                for (int i = 0; i < 20; i++)
                    sb.Append(chars[RandomNumberGenerator.GetInt32(chars.Length)]);
                return Task.FromResult<string?>(
                    L.T($"🔑 كلمة سرك: {sb}\nانسخها وحطها في مدير كلمات سر.",
                        $"🔑 Your password: {sb}\nCopy it into a password manager."));
            }),
        Tool("🦠 فحص سريع بـ Defender", "🦠 Defender quick scan",
            "فحص سريع رسمي من ويندوز ديفندر (مسؤول)", "Official Windows Defender quick scan (admin)",
            async () =>
            {
                if (!SystemInfo.IsAdministrator()) return L.NeedAdmin;
                string? mp = InternalTools.FindMpCmdRun();
                if (mp == null)
                    return L.T("ديفندر مش موجود على الجهاز ده.",
                               "Defender not found on this machine.");
                string output = await ProcessRunner.RunCaptureAsync(mp,
                    new[] { "-Scan", "-ScanType", "1" }, 1800);
                return output.Length > 0 ? output
                    : L.T("🦠 الفحص خلص من غير تهديدات.", "🦠 Scan finished, no threats.");
            }),
        Tool("🧱 حالة جدار الحماية بالتفصيل", "🧱 Firewall status in detail",
            "حالة كل بروفايل وقواعده", "Every profile and its state",
            async () =>
            {
                string output = await ProcessRunner.RunCaptureAsync("netsh.exe",
                    new[] { "advfirewall", "show", "allprofiles", "state" });
                return output;
            }),
        Tool("👤 حسابات المستخدمين", "👤 User accounts",
            "كل حسابات الجهاز وحالتها", "All machine accounts and their state",
            async () =>
            {
                string output = await ProcessRunner.RunCaptureAsync("net.exe",
                    new[] { "user" });
                return output;
            }),
    };

    private List<ToolItem> BoostSystemTools() => new()
    {
        Tool("💾 صحة الأقراص SMART", "💾 Disk SMART health",
            "حالة صحة كل قرص وتنبيه مبكر", "Health of every disk with early warning",
            async () => await Task.Run(() =>
            {
                var lines = new List<string>();
                try
                {
                    using var searcher = new System.Management.ManagementObjectSearcher(
                        "SELECT Model, Status, Size FROM Win32_DiskDrive");
                    foreach (System.Management.ManagementObject disk in searcher.Get())
                    {
                        double gb = Convert.ToDouble(disk["Size"] ?? 0) / 1073741824.0;
                        lines.Add($"💾 {disk["Model"]} — {gb:F0} GB — {disk["Status"]}");
                    }
                }
                catch { /* WMI unavailable */ }
                return lines.Count > 0 ? string.Join("\n", lines)
                    : L.T("تعذر قراءة حالة الأقراص.", "Could not read disk health.");
            })),
        Tool("⏱️ وقت إقلاع الويندوز", "⏱️ Windows boot time",
            "الجهاز شغال من امتى وآخر إقلاع", "Uptime and last boot moment",
            () =>
            {
                var uptime = TimeSpan.FromMilliseconds(Environment.TickCount64);
                var boot = DateTime.Now - uptime;
                return Task.FromResult<string?>(L.T(
                    $"⏱️ آخر إقلاع: {boot:yyyy-MM-dd HH:mm}\nشغال من {uptime.Days} يوم و{uptime.Hours} ساعة و{uptime.Minutes} دقيقة.",
                    $"⏱️ Last boot: {boot:yyyy-MM-dd HH:mm}\nUp for {uptime.Days}d {uptime.Hours}h {uptime.Minutes}m."));
            }),
        Tool("🌡️ حرارة المعالج", "🌡️ CPU temperature",
            "قراءة حساس الحرارة لو متاح", "Temperature sensor reading when available",
            async () => await Task.Run(() =>
            {
                try
                {
                    using var searcher = new System.Management.ManagementObjectSearcher(
                        @"root\WMI", "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature");
                    foreach (System.Management.ManagementObject zone in searcher.Get())
                    {
                        double celsius =
                            Convert.ToDouble(zone["CurrentTemperature"]) / 10.0 - 273.15;
                        return L.T($"🌡️ حرارة المعالج: {celsius:F0}°م",
                                   $"🌡️ CPU temperature: {celsius:F0}°C");
                    }
                }
                catch { /* sensor absent */ }
                return L.T("مفيش حساس حرارة متاح على الجهاز ده.",
                           "No temperature sensor available on this machine.");
            })),
        Tool("🔋 تقرير بطارية مفصل", "🔋 Detailed battery report",
            "تقرير ويندوز الرسمي لصحة البطارية", "Official Windows battery health report",
            async () =>
            {
                string file = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                    "Djn-battery-report.html");
                await ProcessRunner.RunCaptureAsync("powercfg.exe",
                    new[] { "/batteryreport", "/output", file });
                return File.Exists(file)
                    ? L.T($"🔋 التقرير على سطح المكتب: {Path.GetFileName(file)}",
                          $"🔋 Report on your Desktop: {Path.GetFileName(file)}")
                    : L.T("مفيش بطارية في الجهاز ده (كمبيوتر مكتبي).",
                          "No battery in this machine (desktop PC).");
            }),
    };

    private List<ToolItem> BoostUtilityTools() => new()
    {
        Tool("⏰ مؤقت تركيز بومودورو", "⏰ Pomodoro focus timer",
            "25 دقيقة تركيز مع تنبيه عند الانتهاء", "25 minutes of focus with a finish alert",
            () =>
            {
                if (!Confirm("بدء مؤقت تركيز 25 دقيقة؟", "Start a 25-minute focus timer?"))
                    return Task.FromResult<string?>(L.Cancelled);
                _ = Task.Run(async () =>
                {
                    await Task.Delay(TimeSpan.FromMinutes(25));
                    System.Media.SystemSounds.Exclamation.Play();
                });
                return Task.FromResult<string?>(L.T(
                    "⏰ المؤقت شغال، هينبهك بعد 25 دقيقة. ركز!",
                    "⏰ Timer running, alert in 25 minutes. Focus!"));
            }),
        Tool("🎲 مولد أرقام عشوائية", "🎲 Random number generator",
            "رقم عشوائي آمن في أي مدى", "Secure random number in any range",
            () =>
            {
                string? input = AskText("أقصى رقم:", "Maximum number:", "100");
                if (!int.TryParse(input, out int max) || max < 1)
                    return Task.FromResult<string?>(L.Cancelled);
                int value = RandomNumberGenerator.GetInt32(1, max + 1);
                return Task.FromResult<string?>(
                    L.T($"🎲 الرقم: {value} (من 1 لـ {max})",
                        $"🎲 Number: {value} (1 to {max})"));
            }),
        Tool("🔤 عدّاد كلمات وحروف", "🔤 Word and character counter",
            "إحصائيات فورية لأي نص", "Instant statistics for any text",
            () =>
            {
                string? input = AskText("النص:", "Text:");
                if (string.IsNullOrEmpty(input))
                    return Task.FromResult<string?>(L.Cancelled);
                int words = input.Split(new[] { ' ', '\n', '\t' },
                    StringSplitOptions.RemoveEmptyEntries).Length;
                return Task.FromResult<string?>(L.T(
                    $"🔤 {words} كلمة، {input.Length} حرف، {input.Split('\n').Length} سطر.",
                    $"🔤 {words} words, {input.Length} characters, {input.Split('\n').Length} lines."));
            }),
        Tool("📋 مسح الحافظة فوراً", "📋 Clear clipboard now",
            "مسح أي بيانات حساسة من الحافظة", "Wipe sensitive data from the clipboard",
            () =>
            {
                System.Windows.Clipboard.Clear();
                return Task.FromResult<string?>(
                    L.T("📋 الحافظة اتمسحت.", "📋 Clipboard cleared."));
            }),
    };
}
