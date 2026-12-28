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
                int failed = 0;
                foreach (var (hive, name) in new[]
                {
                    (@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion", "HKLM-CurrentVersion"),
                    (@"HKCU\Software\Microsoft\Windows\CurrentVersion", "HKCU-CurrentVersion"),
                    (@"HKLM\SYSTEM\CurrentControlSet\Control", "HKLM-Control"),
                    (@"HKCU", "HKCU-Full"),
                })
                {
                    var (exitCode, _) = await ProcessRunner.RunCaptureWithExitAsync(
                        "reg.exe", new[]
                        {
                            "export", hive, Path.Combine(dir, name + ".reg"), "/y"
                        });
                    if (exitCode != 0) failed++;
                }
                return failed == 0
                    ? L.T("💾 النسخة الاحتياطية على سطح المكتب: Djn-registry-backup",
                          "💾 Backup on your Desktop: Djn-registry-backup")
                    : L.T($"⚠️ {failed} مفتاح فشل تصديره؛ النسخة ناقصة في Djn-registry-backup",
                          $"⚠️ {failed} hive(s) failed to export; backup is incomplete.");
            }),
    };

    private List<ToolItem> DeepNetworkTools() => new()
    {
    };

    private List<ToolItem> DeepSecurityTools() => new()
    {
        Tool("💪 فحص قوة كلمة سر", "💪 Password strength check",
            "تقييم حقيقي لقوة كلمة سرك محلياً", "Real local assessment of your password",
            () =>
            {
                string? password = AskPassword("كلمة السر للفحص (مش هتتخزن):",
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
    };

    private List<ToolItem> DeepSystemTools() => new()
    {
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
