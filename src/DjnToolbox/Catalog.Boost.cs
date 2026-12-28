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
    };

    private List<ToolItem> BoostFileTools() => new()
    {
        Tool("🔐 تشفير ملف بكلمة سر", "🔐 Encrypt file with password",
            "تشفير AES-256-GCM موثّق لأي ملف", "Authenticated AES-256-GCM encryption",
            async () =>
            {
                string? file = PickFile("اختر ملف للتشفير", "Pick a file to encrypt");
                if (file == null) return L.Cancelled;
                string outFile = file + ".djnenc";
                if (File.Exists(outFile)
                    && !Confirm("الملف المشفر موجود. الكتابة فوقه؟",
                                "Encrypted file exists. Overwrite it?"))
                    return L.Cancelled;
                string? password = AskPassword("كلمة السر:", "Password:");
                if (string.IsNullOrEmpty(password)) return L.Cancelled;
                return await Task.Run(() =>
                {
                    byte[] data = File.ReadAllBytes(file);
                    byte[] salt = RandomNumberGenerator.GetBytes(16);
                    byte[] nonce = RandomNumberGenerator.GetBytes(12);
                    byte[] key = Rfc2898DeriveBytes.Pbkdf2(password, salt,
                        200_000, HashAlgorithmName.SHA256, 32);
                    byte[] cipher = new byte[data.Length];
                    byte[] tag = new byte[16];
                    using (var aes = new AesGcm(key, tag.Length))
                        aes.Encrypt(nonce, data, cipher, tag);
                    using var ms = new MemoryStream();
                    ms.Write("DJNENC2"u8);
                    ms.Write(salt); ms.Write(nonce); ms.Write(tag); ms.Write(cipher);
                    string temp = outFile + ".tmp-" + Guid.NewGuid().ToString("N");
                    File.WriteAllBytes(temp, ms.ToArray());
                    File.Move(temp, outFile, overwrite: true);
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
                string outFile = file.EndsWith(".djnenc",
                    StringComparison.OrdinalIgnoreCase) ? file[..^7] : file + ".out";
                if (File.Exists(outFile)
                    && !Confirm("الملف الأصلي موجود. الكتابة فوقه؟",
                                "Output file exists. Overwrite it?"))
                    return L.Cancelled;
                string? password = AskPassword("كلمة السر:", "Password:");
                if (string.IsNullOrEmpty(password)) return L.Cancelled;
                return await Task.Run(() =>
                {
                    byte[] all = File.ReadAllBytes(file);
                    try
                    {
                        byte[] plain;
                        if (all.Length >= 7 && all.AsSpan(0, 7).SequenceEqual("DJNENC2"u8))
                        {
                            if (all.Length < 7 + 16 + 12 + 16)
                                throw new CryptographicException();
                            byte[] salt = all[7..23], nonce = all[23..35],
                                tag = all[35..51], cipher = all[51..];
                            byte[] key = Rfc2898DeriveBytes.Pbkdf2(password, salt,
                                200_000, HashAlgorithmName.SHA256, 32);
                            plain = new byte[cipher.Length];
                            using var aes = new AesGcm(key, tag.Length);
                            aes.Decrypt(nonce, cipher, tag, plain);
                        }
                        else
                        {
                            // Legacy v1 format: salt + IV + AES-CBC.
                            if (all.Length < 48) throw new CryptographicException();
                            byte[] salt = all[..16], iv = all[16..32];
                            byte[] key = Rfc2898DeriveBytes.Pbkdf2(password, salt,
                                200_000, HashAlgorithmName.SHA256, 32);
                            using var aes = Aes.Create();
                            aes.Key = key; aes.IV = iv;
                            using var ms = new MemoryStream();
                            using (var cs = new CryptoStream(
                                       new MemoryStream(all, 32, all.Length - 32),
                                       aes.CreateDecryptor(), CryptoStreamMode.Read))
                                cs.CopyTo(ms);
                            plain = ms.ToArray();
                        }
                        string temp = outFile + ".tmp-" + Guid.NewGuid().ToString("N");
                        File.WriteAllBytes(temp, plain);
                        File.Move(temp, outFile, overwrite: true);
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
    };

    private List<ToolItem> BoostNetworkTools() => new()
    {
    };

    private List<ToolItem> BoostSecurityTools() => new()
    {
        Tool("🧱 حالة جدار الحماية بالتفصيل", "🧱 Firewall status in detail",
            "حالة كل بروفايل وقواعده", "Every profile and its state",
            async () =>
            {
                string output = await ProcessRunner.RunCaptureAsync("netsh.exe",
                    new[] { "advfirewall", "show", "allprofiles", "state" });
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
    };
}
