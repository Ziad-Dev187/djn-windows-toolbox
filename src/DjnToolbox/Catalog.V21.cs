using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using DjnToolbox.Services;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using QRCoder;
using SharpCompress.Archives;
using SharpCompress.Common;

namespace DjnToolbox;

/// <summary>
/// v2.1 additions: genuinely useful, self-reliant tools. PDF merging, QR
/// generation, multi-format archive extraction and screen capture are
/// bundled inside the EXE — no external programs needed.
/// </summary>
public partial class MainWindow
{
    // ---------------- Smart v2.1 ----------------
    private List<ToolItem> SmartV21Tools() => new()
    {
        Tool("🩺 معالج إصلاح الإنترنت", "🩺 Internet repair wizard",
            "تشخيص خطوة بخطوة: بوابة وDNS وإنترنت مع إصلاح تلقائي",
            "Step-by-step diagnosis: gateway, DNS, internet, with auto-fix",
            async () =>
            {
                var lines = new List<string>();
                InternalTools.FlushDns();
                lines.Add(L.T("✅ اتمسح كاش DNS داخلياً.", "✅ DNS cache flushed internally."));
                lines.Add(InternalTools.ProxyInfo());
                foreach (string host in new[] { "8.8.8.8", "1.1.1.1", "google.com" })
                    lines.Add(await NetworkTools.PingSummaryAsync(host));
                try
                {
                    lines.Add($"Public IP: {await NetworkTools.PublicIpAsync()}");
                    lines.Add(L.T("✅ الإنترنت شغال.", "✅ Internet is working."));
                }
                catch
                {
                    lines.Add(L.T("⚠️ مفيش إنترنت. جرّب: إعادة تشغيل الراوتر، تجديد IP من قسم الشبكة، أو إعادة ضبط الشبكة.",
                                  "⚠️ No internet. Try: restart the router, renew IP in the Network section, or reset the network stack."));
                }
                return Lines(lines);
            }),

        Tool("🔁 هل الجهاز محتاج إعادة تشغيل؟", "🔁 Pending restart check",
            "تحديثات أو تثبيتات معلقة", "Pending updates or installs",
            () => Heavy(() => InternalTools.PendingReboot())),

        Tool("📦 أكبر البرامج حجماً", "📦 Largest installed apps",
            "مين واكل مساحة القرص من البرامج", "Which apps eat your disk space",
            () => Heavy(() => Lines(InternalTools.LargeInstalledApps()))),

        Tool("⬇️ ملفات تثبيت قديمة في التنزيلات", "⬇️ Old installers in Downloads",
            "ملفات exe وmsi قديمة ممكن تتمسح", "Old exe/msi files you can delete",
            async () =>
            {
                string downloads = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
                if (!Directory.Exists(downloads))
                    return L.T("مجلد التنزيلات مش موجود.", "Downloads folder not found.");
                return await Task.Run(() =>
                {
                    var installers = new DirectoryInfo(downloads).EnumerateFiles()
                        .Where(f => new[] { ".exe", ".msi", ".iso" }
                            .Contains(f.Extension.ToLowerInvariant()))
                        .OrderByDescending(f => f.Length)
                        .ToList();
                    if (installers.Count == 0)
                        return L.T("مفيش ملفات تثبيت في التنزيلات 🎉", "No installers in Downloads 🎉");
                    long total = installers.Sum(f => f.Length);
                    return Lines(installers.Select(f =>
                        $"{SystemInfo.FormatBytes(f.Length),12}  {f.LastWriteTime:yyyy-MM-dd}  {f.Name}"))
                        + "\n\n" + L.T($"الإجمالي: {SystemInfo.FormatBytes(total)} — احذف اللي اتثبت خلاص.",
                                       $"Total: {SystemInfo.FormatBytes(total)} — delete what is already installed.");
                });
            }),

        Tool("🔖 نسخ احتياطي لعلامات المتصفح", "🔖 Back up browser bookmarks",
            "علامات كروم وإيدج على سطح المكتب", "Chrome and Edge bookmarks to Desktop",
            () => Heavy(() =>
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
                var lines = new List<string>();
                foreach (var (name, path) in new[]
                {
                    ("Chrome", Path.Combine(local, "Google", "Chrome", "User Data", "Default", "Bookmarks")),
                    ("Edge", Path.Combine(local, "Microsoft", "Edge", "User Data", "Default", "Bookmarks"))
                })
                {
                    if (!File.Exists(path)) continue;
                    string dest = Path.Combine(desktop,
                        $"{name}-bookmarks-{DateTime.Now:yyyyMMdd-HHmm}.json");
                    File.Copy(path, dest, overwrite: true);
                    lines.Add($"✅ {name}: {dest}");
                }
                return lines.Count == 0
                    ? L.T("ملقيناش علامات متصفح.", "No browser bookmarks found.")
                    : Lines(lines);
            }))
    };

    // ---------------- Files v2.1 ----------------
    private List<ToolItem> FilesV21Tools() => new()
    {
        Tool("📄 دمج ملفات PDF", "📄 Merge PDF files",
            "ادمج كذا PDF في ملف واحد — داخلياً بالكامل",
            "Combine PDFs into one file — fully internal",
            async () =>
            {
                string[] files = PickFiles("اختار ملفات PDF بالترتيب", "Pick PDFs in order",
                    "PDF files|*.pdf");
                if (files.Length < 2)
                    return L.T("اختار ملفين على الأقل.", "Pick at least two files.");
                string dest = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                    $"merged-{DateTime.Now:yyyyMMdd-HHmm}.pdf");
                Log(L.Working);
                int pages = await Task.Run(() =>
                {
                    using var output = new PdfDocument();
                    foreach (string file in files)
                    {
                        using var input = PdfReader.Open(file, PdfDocumentOpenMode.Import);
                        foreach (var page in input.Pages)
                            output.AddPage(page);
                    }
                    output.Save(dest);
                    return output.PageCount;
                });
                return L.T($"✅ اتدمج {files.Length} ملف ({pages} صفحة) في:\n{dest}",
                           $"✅ Merged {files.Length} files ({pages} pages) into:\n{dest}");
            }),

        Tool("📦 فك ضغط RAR/7z/TAR/ZIP", "📦 Extract RAR/7z/TAR/ZIP",
            "كل صيغ الأرشيف من غير برامج خارجية", "All archive formats, no external apps",
            async () =>
            {
                string? archive = PickFile("اختار الأرشيف", "Pick an archive",
                    "Archives|*.zip;*.rar;*.7z;*.tar;*.gz");
                if (archive == null) return null;
                string? dest = PickFolder("مكان الاستخراج", "Extraction folder");
                if (dest == null) return null;
                Log(L.Working);
                int extracted = await Task.Run(() =>
                {
                    string destFull = Path.GetFullPath(dest)
                        .TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                    int count = 0;
                    using var arc = ArchiveFactory.OpenArchive(archive);
                    foreach (var entry in arc.Entries.Where(e => !e.IsDirectory))
                    {
                        // Zip-slip guard: never write outside the chosen folder.
                        string target = Path.GetFullPath(Path.Combine(dest, entry.Key ?? string.Empty));
                        if (!target.StartsWith(destFull, StringComparison.OrdinalIgnoreCase))
                            continue;
                        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                        entry.WriteToFile(target, new ExtractionOptions { Overwrite = false });
                        count++;
                    }
                    return count;
                });
                return L.T($"✅ اتفك {extracted} ملف في {dest}",
                           $"✅ Extracted {extracted} files to {dest}");
            }),

        Tool("🖼️ تحويل صورة PNG/JPG", "🖼️ Convert image PNG/JPG",
            "تحويل بين الصيغ داخلياً", "Convert between formats internally",
            async () =>
            {
                string? file = PickFile("اختار الصورة", "Pick an image",
                    "Images|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp");
                if (file == null) return null;
                bool toPng = Confirm("تحويل إلى PNG؟ (لا = JPG)", "Convert to PNG? (No = JPG)");
                string dest = Path.Combine(Path.GetDirectoryName(file)!,
                    Path.GetFileNameWithoutExtension(file) + (toPng ? ".png" : ".jpg"));
                await Task.Run(() =>
                {
                    using var image = Image.FromFile(file);
                    image.Save(dest, toPng ? ImageFormat.Png : ImageFormat.Jpeg);
                });
                return L.T($"✅ اتحفظت: {dest}", $"✅ Saved: {dest}");
            })
    };

    // ---------------- Network v2.1 ----------------
    private List<ToolItem> NetworkV21Tools() => new()
    {
        Tool("🕸️ فحص وإصلاح البروكسي", "🕸️ Proxy check & fix",
            "بروكسي خبيث بيخطف اتصالك؟", "Is a malicious proxy hijacking your connection?",
            () =>
            {
                string info = InternalTools.ProxyInfo();
                SetOutput(info);
                if (info.Contains("⚠️") && Confirm("تعطيل البروكسي دلوقتي؟", "Disable the proxy now?"))
                {
                    InternalTools.DisableProxy();
                    return Task.FromResult<string?>(L.T(
                        "✅ البروكسي اتعطّل. أعد تشغيل المتصفح.",
                        "✅ Proxy disabled. Restart your browser."));
                }
                return Task.FromResult<string?>(null);
            })
    };

    // ---------------- Security v2.1 ----------------
    private List<ToolItem> SecurityV21Tools() => new()
    {
        Tool("🦠 برامج الحماية المسجلة", "🦠 Registered antivirus",
            "مين بيحمي جهازك فعلاً", "What actually protects this PC",
            () => Heavy(() =>
            {
                var products = InternalTools.AntivirusProducts();
                return products.Count == 0
                    ? L.T("⚠️ مفيش برنامج حماية مسجل! فعّل Windows Defender من إعدادات الأمان أو ثبّت برنامج حماية.",
                          "⚠️ No antivirus registered! Enable Windows Defender in Security settings or install one.")
                    : Lines(products.Select(p => "🛡️ " + p));
            })),

        Tool("🪟 فتح أمان ويندوز", "🪟 Open Windows Security",
            "إعدادات الحماية الرسمية", "Official protection settings",
            () => { ProcessRunner.Launch("ms-settings:windowsdefender"); return Task.FromResult<string?>(null); })
    };

    // ---------------- System v2.1 ----------------
    private List<ToolItem> SystemV21Tools() => new()
    {
        Tool("🔋 صحة البطارية الحقيقية", "🔋 Real battery health",
            "السعة الحالية مقارنة بالتصميمية — داخلياً",
            "Current capacity vs designed — internally",
            () => Heavy(() => InternalTools.BatteryHealth())),

        Tool("🚨 أخطاء النظام آخر 7 أيام", "🚨 System errors, last 7 days",
            "أهم مصادر الأخطاء الحرجة من سجل الأحداث",
            "Top critical error sources from the event log",
            () => Heavy(() => InternalTools.RecentSystemErrors())),

        Tool("🖥️ الشاشات والصوت والطابعات", "🖥️ Displays, audio & printers",
            "أجهزة الإخراج الموصلة", "Connected output devices",
            () => Heavy(() =>
            {
                var lines = new List<string> { L.T("كروت الشاشة:", "GPUs:") };
                lines.AddRange(WmiTools.VideoControllers().Select(g => "  " + g));
                lines.Add(L.T("أجهزة الصوت:", "Audio devices:"));
                lines.AddRange(InternalTools.DeviceNames("Win32_SoundDevice").Select(d => "  " + d));
                lines.Add(L.T("الطابعات:", "Printers:"));
                lines.AddRange(InternalTools.DeviceNames("Win32_Printer").Select(d => "  " + d));
                return Lines(lines);
            })),

        Tool("🔌 أجهزة USB الموصلة", "🔌 Connected USB devices",
            "كل اللي متوصل بـ USB دلوقتي", "Everything plugged into USB now",
            () => Heavy(() =>
            {
                var devices = InternalTools.DeviceNames("Win32_PnPEntity")
                    .Where(n => n.Contains("USB", StringComparison.OrdinalIgnoreCase))
                    .ToList();
                return devices.Count == 0
                    ? L.T("مفيش أجهزة USB ظاهرة.", "No USB devices detected.")
                    : Lines(devices);
            })),

        Tool("🪟 صحة تحديثات ويندوز", "🪟 Windows Update health",
            "خدمات التحديث وإعادة تشغيل معلقة", "Update services and pending restart",
            () => Heavy(() =>
            {
                var lines = new List<string>();
                foreach (string service in new[] { "wuauserv", "bits", "UsoSvc" })
                {
                    string? state = InternalTools.ServiceState(service);
                    if (state != null) lines.Add($"{service}: {state}");
                }
                lines.Add(InternalTools.PendingReboot());
                var hotfixes = WmiTools.InstalledHotfixes();
                lines.Add($"{L.T("تحديثات مثبتة", "Installed updates")}: {hotfixes.Count}");
                return Lines(lines);
            }))
    };

    // ---------------- Utilities v2.1 ----------------
    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);
    private const int SmCxScreen = 0;
    private const int SmCyScreen = 1;

    private List<ToolItem> UtilitiesV21Tools() => new()
    {
        Tool("📷 لقطة شاشة كاملة داخلية", "📷 Full screenshot (internal)",
            "حفظ الشاشة كلها PNG على سطح المكتب", "Save the whole screen as PNG to Desktop",
            async () =>
            {
                string dest = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                    $"screenshot-{DateTime.Now:yyyyMMdd-HHmmss}.png");
                await Task.Run(() =>
                {
                    int width = GetSystemMetrics(SmCxScreen);
                    int height = GetSystemMetrics(SmCyScreen);
                    using var bitmap = new Bitmap(width, height);
                    using var graphics = Graphics.FromImage(bitmap);
                    graphics.CopyFromScreen(0, 0, 0, 0, new Size(width, height));
                    bitmap.Save(dest, ImageFormat.Png);
                });
                return L.T($"✅ اللقطة على سطح المكتب: {dest}", $"✅ Screenshot on Desktop: {dest}");
            }),

        Tool("🔳 مولّد QR Code", "🔳 QR code generator",
            "حوّل أي نص أو رابط لصورة QR — داخلياً بالكامل",
            "Turn any text or link into a QR image — fully internal",
            async () =>
            {
                string? input = AskText("النص أو الرابط:", "Text or link:");
                if (string.IsNullOrWhiteSpace(input)) return null;
                string dest = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                    $"qr-{DateTime.Now:yyyyMMdd-HHmmss}.png");
                await Task.Run(() =>
                {
                    using var generator = new QRCodeGenerator();
                    using var data = generator.CreateQrCode(input, QRCodeGenerator.ECCLevel.Q);
                    var png = new PngByteQRCode(data);
                    File.WriteAllBytes(dest, png.GetGraphic(20));
                });
                ProcessRunner.Launch("explorer.exe", new[] { dest });
                return L.T($"✅ الـQR على سطح المكتب: {dest}", $"✅ QR saved to Desktop: {dest}");
            }),

        Tool("🖼️ حفظ صورة من الحافظة", "🖼️ Save clipboard image",
            "الصورة المنسوخة تبقى ملف PNG", "Turn a copied image into a PNG file",
            () =>
            {
                if (!System.Windows.Clipboard.ContainsImage())
                    return Task.FromResult<string?>(L.T(
                        "مفيش صورة في الحافظة. انسخ صورة الأول.",
                        "No image in the clipboard. Copy one first."));
                var source = System.Windows.Clipboard.GetImage();
                string dest = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                    $"clipboard-{DateTime.Now:yyyyMMdd-HHmmss}.png");
                using var stream = File.Create(dest);
                var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(source));
                encoder.Save(stream);
                return Task.FromResult<string?>(L.T(
                    $"✅ اتحفظت: {dest}", $"✅ Saved: {dest}"));
            })
    };
}
