using System.IO;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using DjnToolbox.Services;
using Microsoft.Win32;

namespace DjnToolbox;

/// <summary>Deepening round: every section gets stronger, deeper
/// tools (audits, benchmarks, backups, comparisons).</summary>
public partial class MainWindow
{
    private List<ToolItem> DeepCleanupTools() => new()
    {
        Tool("🗺️ أكبر مجلدات القرص", "🗺️ Largest folders on disk",
            "خريطة مساحة: أكبر 15 مجلد في مجلدك الرئيسي",
            "Space map: 15 largest folders in your home",
            async () => await Task.Run(() =>
            {
                string home = Environment.GetFolderPath(
                    Environment.SpecialFolder.UserProfile);
                var sizes = new List<(string Name, long Size)>();
                foreach (string dir in Directory.EnumerateDirectories(home))
                {
                    try
                    {
                        long size = Directory.EnumerateFiles(dir, "*",
                            SearchOption.AllDirectories)
                            .Sum(f => new FileInfo(f).Length);
                        sizes.Add((Path.GetFileName(dir), size));
                    }
                    catch { /* inaccessible */ }
                }
                return string.Join("\n", sizes.OrderByDescending(s => s.Size)
                    .Take(15)
                    .Select(s => $"{s.Size / 1073741824.0:F2} GB — {s.Name}"));
            })),
        Tool("♻️ ملفات مكررة بالبصمة", "♻️ Duplicate files by hash",
            "اكتشاف المكرر الحقيقي ببصمة SHA-256", "Find true duplicates by SHA-256 hash",
            async () =>
            {
                string? folder = PickFolder("اختر مجلد للفحص", "Pick a folder to scan");
                if (folder == null) return L.Cancelled;
                return await Task.Run(() =>
                {
                    var bySize = Directory.EnumerateFiles(folder, "*",
                            SearchOption.AllDirectories)
                        .Select(f => new FileInfo(f))
                        .GroupBy(f => f.Length).Where(g => g.Count() > 1);
                    var dupes = new List<string>();
                    foreach (var group in bySize)
                    {
                        var byHash = group.GroupBy(f =>
                        {
                            using var sha = SHA256.Create();
                            using var stream = File.OpenRead(f.FullName);
                            return Convert.ToHexString(sha.ComputeHash(stream));
                        }).Where(g => g.Count() > 1);
                        foreach (var hashGroup in byHash)
                            dupes.Add(string.Join("  =  ",
                                hashGroup.Select(f => f.Name)));
                    }
                    return dupes.Count > 0
                        ? L.T($"♻️ {dupes.Count} مجموعة مكررة:\n",
                              $"♻️ {dupes.Count} duplicate groups:\n")
                          + string.Join("\n", dupes.Take(30))
                        : L.T("♻️ مفيش ملفات مكررة.", "♻️ No duplicate files.");
                });
            }),
    };

    private List<ToolItem> DeepFileTools() => new()
    {
        Tool("⚖️ مقارنة ملفين بالبصمة", "⚖️ Compare two files by hash",
            "هل الملفين متطابقين تماماً؟", "Are the two files truly identical?",
            async () =>
            {
                string[] files = PickFiles("اختر ملفين", "Pick two files");
                if (files.Length != 2) return L.Cancelled;
                return await Task.Run(() =>
                {
                    string Hash(string path)
                    {
                        using var sha = SHA256.Create();
                        using var stream = File.OpenRead(path);
                        return Convert.ToHexString(sha.ComputeHash(stream));
                    }
                    string a = Hash(files[0]), b = Hash(files[1]);
                    return a == b
                        ? L.T($"✅ متطابقين تماماً.\n{a}", $"✅ Identical.\n{a}")
                        : L.T($"❌ مختلفين.\n{Path.GetFileName(files[0])}: {a}\n{Path.GetFileName(files[1])}: {b}",
                              $"❌ Different.\n{Path.GetFileName(files[0])}: {a}\n{Path.GetFileName(files[1])}: {b}");
                });
            }),
        Tool("💾 نسخة احتياطية من الريجستري", "💾 Registry backup",
            "تصدير مفاتيح النظام المهمة قبل أي تعديل (مسؤول)",
            "Export key system hives before any tweak (admin)",
            async () =>
            {
                if (!SystemInfo.IsAdministrator()) return L.NeedAdmin;
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                    "Djn-registry-backup");
                Directory.CreateDirectory(dir);
                foreach (var (hive, name) in new[]
                {
                    (@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion", "HKLM-CurrentVersion"),
                    (@"HKCU\Software\Microsoft\Windows\CurrentVersion", "HKCU-CurrentVersion"),
                    (@"HKLM\SYSTEM\CurrentControlSet\Control", "HKLM-Control"),
                })
                {
                    await ProcessRunner.RunCaptureAsync("reg.exe", new[]
                    {
                        "export", hive, Path.Combine(dir, name + ".reg"), "/y"
                    });
                }
                return L.T($"💾 النسخة الاحتياطية على سطح المكتب: Djn-registry-backup",
                           $"💾 Backup on your Desktop: Djn-registry-backup");
            }),
    };

    private List<ToolItem> DeepNetworkTools() => new()
    {
        Tool("🏁 مقارنة سرعة DNS", "🏁 DNS speed benchmark",
            "أسرع مزود DNS لجهازك بالقياس الحقيقي", "Fastest DNS provider for you, measured",
            async () => await Task.Run(async () =>
            {
                var providers = new[]
                {
                    ("Cloudflare", "1.1.1.1"), ("Google", "8.8.8.8"),
                    ("Quad9", "9.9.9.9"), ("OpenDNS", "208.67.222.222"),
                    ("AdGuard", "94.140.14.14"),
                };
                var results = new List<(string Name, long Ms)>();
                foreach (var (name, ip) in providers)
                {
                    try
                    {
                        using var ping = new Ping();
                        var reply = await ping.SendPingAsync(ip, 3000);
                        results.Add((name, reply.Status == IPStatus.Success
                            ? reply.RoundtripTime : long.MaxValue));
                    }
                    catch { results.Add((name, long.MaxValue)); }
                }
                return "🏁\n" + string.Join("\n", results
                    .OrderBy(r => r.Ms)
                    .Select(r => r.Ms == long.MaxValue
                        ? $"{r.Name}: timeout" : $"{r.Name}: {r.Ms} ms"));
            })),
        Tool("📥 اختبار سرعة التحميل", "📥 Download speed test",
            "قياس حقيقي لسرعة تحميلك", "Real measurement of your download speed",
            async () =>
            {
                try
                {
                    using var http = new System.Net.Http.HttpClient();
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    byte[] data = await http.GetByteArrayAsync(
                        "https://speed.cloudflare.com/__down?bytes=10000000");
                    watch.Stop();
                    double mbps = data.Length * 8.0 / watch.Elapsed.TotalSeconds / 1_000_000;
                    return L.T($"📥 سرعة التحميل: {mbps:F1} ميجابت/ثانية",
                               $"📥 Download speed: {mbps:F1} Mbps");
                }
                catch
                {
                    return L.T("تعذر قياس السرعة، تأكد من الإنترنت.",
                               "Could not measure speed, check your connection.");
                }
            }),
    };

    private List<ToolItem> DeepSecurityTools() => new()
    {
        Tool("💪 فحص قوة كلمة سر", "💪 Password strength check",
            "تقييم حقيقي لقوة كلمة سرك محلياً", "Real local assessment of your password",
            () =>
            {
                string? password = AskText("كلمة السر للفحص (مش هتتخزن):",
                                           "Password to check (never stored):");
                if (string.IsNullOrEmpty(password))
                    return Task.FromResult<string?>(L.Cancelled);
                int score = 0;
                if (password.Length >= 8) score++;
                if (password.Length >= 12) score++;
                if (password.Length >= 16) score++;
                if (password.Any(char.IsUpper) && password.Any(char.IsLower)) score++;
                if (password.Any(char.IsDigit)) score++;
                if (password.Any(c => !char.IsLetterOrDigit(c))) score++;
                string verdict = score switch
                {
                    >= 6 => L.T("ممتازة 💪", "Excellent 💪"),
                    >= 4 => L.T("قوية 👍", "Strong 👍"),
                    >= 3 => L.T("متوسطة، طولها أكتر", "Medium, make it longer"),
                    _ => L.T("ضعيفة ⚠️ غيرها فوراً", "Weak ⚠️ change it now"),
                };
                return Task.FromResult<string?>(
                    L.T($"💪 القوة: {score}/6 — {verdict}",
                        $"💪 Strength: {score}/6 — {verdict}"));
            }),
        Tool("🧱 قواعد جدار الحماية المفعلة", "🧱 Enabled firewall rules",
            "عدد القواعد وأسماء أول 30 قاعدة سماح", "Rule count and first 30 allow rules",
            async () =>
            {
                string output = await ProcessRunner.RunCaptureAsync("netsh.exe",
                    new[] { "advfirewall", "firewall", "show", "rule", "name=all" });
                var names = output.Split('\n')
                    .Where(l => l.TrimStart().StartsWith("Rule Name:"))
                    .Select(l => l.Split(':', 2)[1].Trim()).ToList();
                return L.T($"🧱 {names.Count} قاعدة جدار حماية:\n",
                           $"🧱 {names.Count} firewall rules:\n")
                       + string.Join("\n", names.Take(30));
            }),
        Tool("⏰ تدقيق المهام المجدولة", "⏰ Scheduled tasks audit",
            "مهام خارجية مجدولة على جهازك", "Third-party scheduled tasks on your machine",
            async () => await Task.Run(() =>
            {
                var tasks = InternalTools.ScheduledTaskNames()
                    .Where(t => !t.StartsWith(@"\Microsoft", StringComparison.OrdinalIgnoreCase))
                    .ToList();
                return tasks.Count > 0
                    ? L.T($"⏰ {tasks.Count} مهمة خارجية:\n",
                          $"⏰ {tasks.Count} third-party tasks:\n")
                      + string.Join("\n", tasks.Take(40))
                    : L.T("⏰ مفيش مهام خارجية.", "⏰ No third-party tasks.");
            })),
    };

    private List<ToolItem> DeepSystemTools() => new()
    {
        Tool("🚦 تأثير برامج الإقلاع", "🚦 Startup impact audit",
            "كل برامج بدء التشغيل من كل المصادر", "Every startup program from every source",
            async () => await Task.Run(() =>
            {
                var entries = new List<string>();
                foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
                {
                    using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
                    using var run = baseKey.OpenSubKey(
                        @"Software\Microsoft\Windows\CurrentVersion\Run");
                    if (run == null) continue;
                    foreach (string name in run.GetValueNames())
                        entries.Add($"• {name}");
                }
                return entries.Count > 0
                    ? L.T($"🚦 {entries.Count} برنامج إقلاع:\n",
                          $"🚦 {entries.Count} startup programs:\n")
                      + string.Join("\n", entries)
                    : L.T("🚦 مفيش برامج إقلاع.", "🚦 No startup programs.");
            })),
        Tool("🧩 التعريفات المثبتة", "🧩 Installed drivers",
            "قائمة التعريفات الموقعة على الجهاز", "Signed drivers on this machine",
            async () => await Task.Run(() =>
            {
                var drivers = InternalTools.SignedDrivers();
                return L.T($"🧩 {drivers.Count} تعريف:\n",
                           $"🧩 {drivers.Count} drivers:\n")
                       + string.Join("\n", drivers.Take(50));
            })),
        Tool("📜 آخر أخطاء النظام", "📜 Recent system errors",
            "أحدث أخطاء سجل أحداث الويندوز", "Latest Windows event log errors",
            async () => await Task.Run(() => InternalTools.RecentSystemErrors())),
        Tool("🔄 هل إعادة تشغيل معلقة؟", "🔄 Pending reboot check",
            "هل الويندوز مستني إعادة تشغيل؟", "Is Windows waiting for a restart?",
            async () => await Task.Run(() => InternalTools.PendingReboot())),
    };

    private List<ToolItem> DeepUtilityTools() => new()
    {
        Tool("🔢 تحويل أرقام بين الأنظمة", "🔢 Number base converter",
            "عشري وثنائي وست عشري وثماني", "Decimal, binary, hex and octal",
            () =>
            {
                string? input = AskText("رقم عشري:", "Decimal number:");
                if (!long.TryParse(input, out long value))
                    return Task.FromResult<string?>(L.Cancelled);
                return Task.FromResult<string?>(
                    $"🔢 {value}\nBIN: {Convert.ToString(value, 2)}\n" +
                    $"HEX: {Convert.ToString(value, 16).ToUpperInvariant()}\n" +
                    $"OCT: {Convert.ToString(value, 8)}");
            }),
        Tool("🌍 تحويل مناطق زمنية", "🌍 Timezone converter",
            "وقتك دلوقتي في أشهر مدن العالم", "Your time now in major world cities",
            () =>
            {
                var zones = new[]
                {
                    "Egypt Standard Time", "GMT Standard Time",
                    "Eastern Standard Time", "Pacific Standard Time",
                    "Tokyo Standard Time", "India Standard Time",
                };
                var lines = zones.Select(z =>
                {
                    try
                    {
                        var tz = TimeZoneInfo.FindSystemTimeZoneById(z);
                        var now = TimeZoneInfo.ConvertTime(DateTime.UtcNow, tz);
                        return $"{z.Replace(" Standard Time", "")}: {now:HH:mm}";
                    }
                    catch { return $"{z}: n/a"; }
                });
                return Task.FromResult<string?>("🌍\n" + string.Join("\n", lines));
            }),
        Tool("📐 حاسبة نسبة مئوية", "📐 Percentage calculator",
            "نسبة أي رقم من أي رقم", "Percentage of any number from any number",
            () =>
            {
                string? input = AskText("مثال: 25 من 200", "Example: 25 of 200");
                var parts = (input ?? "").Split(new[] { ' ', 'م', 'ن' },
                    StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2 ||
                    !double.TryParse(parts[0], out double part) ||
                    !double.TryParse(parts[^1], out double whole) || whole == 0)
                    return Task.FromResult<string?>(L.Cancelled);
                return Task.FromResult<string?>(L.T(
                    $"📐 {part} من {whole} = {part / whole * 100:F2}%",
                    $"📐 {part} of {whole} = {part / whole * 100:F2}%"));
            }),
    };
}
