using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DjnToolbox.Services;
using Microsoft.Win32;
using MediaColor = System.Windows.Media.Color;
using WpfBrush = System.Windows.Media.Brush;
using MediaBrushes = System.Windows.Media.Brushes;

namespace DjnToolbox;

/// <summary>
/// Compensation batch: extra utilities and performance tools.
/// Everything runs inside Djn (no shell, no new packages). Background
/// monitors (clipboard history, wallpaper rotation, screen time, break
/// reminder) live only while Djn is open and keep their data in memory.
/// WSL and Git are the only external programs used, and only from fixed
/// official install paths with ArgumentList arguments (never a shell,
/// never PATH lookup), mirroring the ProcessRunner security model.
/// </summary>
public partial class MainWindow
{
    // ---- shared state for the in-session monitors ----
    private DispatcherTimer? _cuClipTimer;
    private readonly List<(DateTime At, string Text)> _cuClipHistory = new();
    private string? _cuClipLastSeen;
    private int _cuClipSkipped;
    private DispatcherTimer? _cuWallpaperTimer;
    private List<string> _cuWallpapers = new();
    private int _cuWallpaperIndex;
    private string? _cuOriginalWallpaper;
    private DispatcherTimer? _cuScreenTimeTimer;
    private readonly Dictionary<string, TimeSpan> _cuScreenTime = new();
    private string? _cuScreenTimeCurrent;
    private DateTime _cuScreenTimeLastSample;
    private DateTime _cuScreenTimeStarted;
    private DispatcherTimer? _cuBreakTimer;
    private DateTime _cuBreakNextDue;
    private int _cuBreakMinutes;
    private readonly Dictionary<IntPtr, string> _cuPinnedWindows = new();

    private static string CuSettingsDir =>
        CompensationSystem.PortableMarkerExists()
            ? CompensationSystem.ExeDirectory
            : Path.Combine(
                Environment.GetFolderPath(
                    Environment.SpecialFolder.ApplicationData),
                "DjnToolbox");

    private static void CuSaveTextAtomic(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, content);
        File.Move(tmp, path, overwrite: true);
    }

    private static string CuOneLine(string text, int max)
    {
        string flat = text.Replace("\r", " ").Replace("\n", " ").Trim();
        return flat.Length <= max ? flat : flat[..max] + "…";
    }

    /// <summary>Heuristic guard so the clipboard history does not keep
    /// things that look like passwords, tokens, keys or card numbers.
    /// It can skip innocent text that merely looks secret; that is the
    /// safe direction to err in.</summary>
    private static bool CuLooksSensitive(string text)
    {
        string t = text.Trim();
        string lower = t.ToLowerInvariant();
        foreach (string word in new[]
                 {
                     "password", "passwd", "secret", "api_key", "apikey",
                     "api key", "access_token", "private key", "كلمة السر",
                     "كلمة المرور", "الرقم السري"
                 })
            if (lower.Contains(word)) return true;
        if (Regex.IsMatch(t, @"\beyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\."))
            return true; // JWT-shaped
        if (Regex.IsMatch(t, @"\b(?:\d[ -]?){13,19}\b")
            && t.Count(char.IsDigit) is >= 13 and <= 19
            && !t.Contains('\n'))
            return true; // card-number-shaped
        if (!t.Contains(' ') && !t.Contains('\n') && t.Length >= 20)
        {
            bool upper = t.Any(char.IsUpper), lowerC = t.Any(char.IsLower),
                 digit = t.Any(char.IsDigit);
            if (upper && lowerC && digit) return true; // password/token-shaped
            if (t.Length >= 32 && t.All(c => Uri.IsHexDigit(c))) return true;
        }
        return false;
    }

    /// <summary>Run one fixed executable with ArgumentList only: no shell,
    /// no PATH search (the caller passes a verified full path), a hard
    /// timeout, and output drained but capped so a chatty tool cannot
    /// flood memory.</summary>
    private static async Task<(int Exit, string Output)> CuRunExeAsync(
        string exePath, IReadOnlyList<string> args, int timeoutSeconds,
        bool unicodeOutput = false,
        IReadOnlyDictionary<string, string>? environment = null)
    {
        var psi = new ProcessStartInfo(exePath)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (string arg in args) psi.ArgumentList.Add(arg);
        if (unicodeOutput)
        {
            psi.StandardOutputEncoding = Encoding.Unicode;
            psi.StandardErrorEncoding = Encoding.Unicode;
        }
        if (environment != null)
            foreach (var (key, value) in environment)
                psi.Environment[key] = value;
        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException(
                $"Could not start {Path.GetFileName(exePath)}.");
        var stdout = CuReadCappedAsync(process.StandardOutput, 262_144);
        var stderr = CuReadCappedAsync(process.StandardError, 65_536);
        using var timeout = new CancellationTokenSource(
            TimeSpan.FromSeconds(timeoutSeconds));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { /* gone */ }
            throw new TimeoutException(
                $"{Path.GetFileName(exePath)} did not finish within " +
                $"{timeoutSeconds}s and was stopped.");
        }
        string output = (await stdout).TrimEnd();
        string errors = (await stderr).TrimEnd();
        if (errors.Length > 0)
            output = output.Length > 0 ? output + "\n" + errors : errors;
        return (process.ExitCode, output);
    }

    private static async Task<string> CuReadCappedAsync(
        StreamReader reader, int cap)
    {
        var sb = new StringBuilder();
        char[] buffer = new char[4096];
        int read;
        while ((read = await reader.ReadAsync(buffer, 0, buffer.Length)) > 0)
            if (sb.Length < cap)
                sb.Append(buffer, 0, Math.Min(read, cap - sb.Length));
        return sb.ToString();
    }

    private List<ToolItem> CompensationUtilityTools() => new()
    {
        Tool("📋 سجل الحافظة النصي", "📋 Clipboard text history",
            "يحفظ آخر النصوص المنسوخة أثناء تشغيل دجن فقط، في الذاكرة، مع تخطي ما يشبه كلمات السر",
            "Keeps recent copied text while Djn runs, in memory only, skipping anything that looks like a password",
            () =>
            {
                int pick = PickOneFromList("سجل الحافظة:", "Clipboard history:",
                    new List<string>
                    {
                        L.T("بدء المراقبة", "Start watching"),
                        L.T("إيقاف المراقبة", "Stop watching"),
                        L.T("عرض السجل ونسخ عنصر", "View history and copy an item"),
                        L.T("مسح السجل", "Clear history")
                    });
                if (pick < 0) return Task.FromResult<string?>(L.Cancelled);
                switch (pick)
                {
                    case 0:
                    {
                        if (_cuClipTimer != null)
                            return Task.FromResult<string?>(L.T(
                                "المراقبة شغالة أصلًا. العناصر المحفوظة: " +
                                $"{_cuClipHistory.Count}.",
                                "Already watching. Saved items: " +
                                $"{_cuClipHistory.Count}."));
                        if (!Confirm(
                                "هيبدأ دجن يراقب النصوص المنسوخة ويحفظ آخر 50 نص " +
                                "(كل نص بحد أقصى 2000 حرف) في الذاكرة فقط — مفيش " +
                                "حاجة بتتكتب على القرص، والسجل بيضيع لما دجن يقفل.\n\n" +
                                "النصوص اللي شكلها كلمة سر أو توكن أو رقم كارت " +
                                "بيتم تخطيها تلقائيًا، لكن الحماية دي تقريبية: " +
                                "متعتمدش عليها ومتسيبش المراقبة شغالة وانت بتنسخ " +
                                "حاجات حساسة.\n\nنكمل؟",
                                "Djn will watch copied text and keep the last 50 " +
                                "items (max 2000 chars each) in memory only — " +
                                "nothing is written to disk and the history is " +
                                "lost when Djn closes.\n\nText that looks like a " +
                                "password, token or card number is skipped " +
                                "automatically, but that guard is approximate: " +
                                "do not rely on it, and do not leave watching on " +
                                "while copying sensitive material.\n\nContinue?"))
                            return Task.FromResult<string?>(L.Cancelled);
                        _cuClipLastSeen = null;
                        _cuClipTimer = new DispatcherTimer
                        {
                            Interval = TimeSpan.FromMilliseconds(800)
                        };
                        _cuClipTimer.Tick += (_, _) => CuClipSample();
                        _cuClipTimer.Start();
                        return Task.FromResult<string?>(L.T(
                            "✅ المراقبة بدأت. انسخ أي نص وهيتحفظ هنا. " +
                            "شغّل الأداة تاني للعرض أو الإيقاف.",
                            "✅ Watching started. Copy any text and it will be " +
                            "kept here. Run this tool again to view or stop."));
                    }
                    case 1:
                    {
                        if (_cuClipTimer == null)
                            return Task.FromResult<string?>(L.T(
                                "المراقبة مش شغالة أصلًا.",
                                "Watching is not running."));
                        _cuClipTimer.Stop();
                        _cuClipTimer = null;
                        return Task.FromResult<string?>(L.T(
                            $"⏸️ المراقبة وقفت. السجل لسه فيه {_cuClipHistory.Count} " +
                            $"عنصر في الذاكرة (اتخطينا {_cuClipSkipped} نص حساس " +
                            "الشكل أو طويل) لحد ما تمسحه أو تقفل دجن.",
                            $"⏸️ Watching stopped. {_cuClipHistory.Count} item(s) " +
                            $"remain in memory ({_cuClipSkipped} sensitive-looking " +
                            "or over-long item(s) were skipped) until you clear " +
                            "them or close Djn."));
                    }
                    case 2:
                    {
                        if (_cuClipHistory.Count == 0)
                            return Task.FromResult<string?>(L.T(
                                "السجل فاضي. " + (_cuClipTimer == null
                                    ? "ابدأ المراقبة الأول."
                                    : "انسخ نص وهيظهر هنا."),
                                "History is empty. " + (_cuClipTimer == null
                                    ? "Start watching first."
                                    : "Copy some text and it will appear here.")));
                        var items = _cuClipHistory.AsEnumerable().Reverse()
                            .Select(e => $"{e.At:HH:mm:ss}  {CuOneLine(e.Text, 110)}")
                            .ToList();
                        int chosen = PickOneFromList(
                            "اختر عنصرًا لنسخه للحافظة:",
                            "Pick an item to copy back:", items);
                        if (chosen < 0)
                            return Task.FromResult<string?>(L.Cancelled);
                        var entry = _cuClipHistory[_cuClipHistory.Count - 1 - chosen];
                        _cuClipLastSeen = entry.Text; // do not re-record our copy
                        System.Windows.Clipboard.SetText(entry.Text);
                        return Task.FromResult<string?>(L.T(
                            $"✅ اتنسخ للحافظة ({entry.Text.Length} حرف):\n" +
                            CuOneLine(entry.Text, 300),
                            $"✅ Copied back ({entry.Text.Length} chars):\n" +
                            CuOneLine(entry.Text, 300)));
                    }
                    default:
                    {
                        int count = _cuClipHistory.Count;
                        if (count > 0 && !Confirm(
                                $"مسح {count} عنصر من سجل الحافظة نهائيًا؟",
                                $"Permanently clear {count} clipboard history item(s)?"))
                            return Task.FromResult<string?>(L.Cancelled);
                        _cuClipHistory.Clear();
                        _cuClipSkipped = 0;
                        return Task.FromResult<string?>(L.T(
                            "✅ السجل اتمسح من الذاكرة.",
                            "✅ History cleared from memory."));
                    }
                }
            }),

        Tool("🎞️ تسجيل شاشة GIF قصير", "🎞️ Short GIF screen recording",
            "يسجل الشاشة ثواني محدودة ويحفظها GIF على سطح المكتب",
            "Records the screen for a few bounded seconds and saves a GIF to the Desktop",
            async () =>
            {
                string? secondsText = AskText(
                    "مدة التسجيل بالثواني (1 إلى 12):",
                    "Recording length in seconds (1 to 12):", "5");
                if (secondsText == null
                    || !int.TryParse(secondsText, out int seconds))
                    return L.Cancelled;
                seconds = Math.Clamp(seconds, 1, 12);
                int fpsPick = PickOneFromList("معدل الإطارات:", "Frame rate:",
                    new List<string> { "5 fps", "8 fps" });
                if (fpsPick < 0) return L.Cancelled;
                int fps = fpsPick == 0 ? 5 : 8;
                int areaPick = PickOneFromList("منطقة التسجيل:", "Capture area:",
                    new List<string>
                    {
                        L.T("كل الشاشات", "All screens"),
                        L.T("الشاشة الرئيسية فقط", "Primary screen only")
                    });
                if (areaPick < 0) return L.Cancelled;
                var bounds = areaPick == 0
                    ? new Rectangle(GetSystemMetrics(76), GetSystemMetrics(77),
                        GetSystemMetrics(78), GetSystemMetrics(79))
                    : System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
                if (bounds.Width <= 0 || bounds.Height <= 0)
                    return L.T("⚠️ مقدرناش نحدد أبعاد الشاشة.",
                               "⚠️ Could not determine the screen size.");
                if (!Confirm(
                        $"تسجيل {seconds} ثانية بمعدل {fps} إطار/ثانية من منطقة " +
                        $"{bounds.Width}x{bounds.Height}؟\n\n" +
                        "العرض هيتصغر لحد أقصى 800 بكسل عشان حجم الملف يفضل " +
                        "معقول، والألوان هتتقلل لـ256 لون. التسجيل هيبدأ بعد " +
                        "عدّ تنازلي 3 ثواني — بدّل للنافذة اللي عاوز تسجلها. " +
                        "أي حاجة ظاهرة على الشاشة هتتسجل.",
                        $"Record {seconds}s at {fps} fps from a " +
                        $"{bounds.Width}x{bounds.Height} area?\n\n" +
                        "Width is scaled down to at most 800px to keep the file " +
                        "reasonable, and colors are reduced to 256. Recording " +
                        "starts after a 3-second countdown — switch to the " +
                        "window you want to record. Anything visible will be " +
                        "captured."))
                    return L.Cancelled;
                for (int i = 3; i >= 1; i--)
                {
                    Log(L.T($"🎞️ التسجيل يبدأ بعد {i}...",
                            $"🎞️ Recording starts in {i}..."));
                    await Task.Delay(1000);
                }
                int frameCount = seconds * fps;
                var frames = new List<byte[]>(frameCount);
                int outW = 0, outH = 0;
                var clock = Stopwatch.StartNew();
                for (int f = 0; f < frameCount; f++)
                {
                    var (indices, w, h) = await Task.Run(
                        () => CuCaptureQuantized(bounds, 800));
                    outW = w; outH = h;
                    frames.Add(indices);
                    double dueMs = (f + 1) * 1000.0 / fps;
                    double wait = dueMs - clock.Elapsed.TotalMilliseconds;
                    if (wait > 0) await Task.Delay((int)wait);
                }
                string dest = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                    $"djn-rec-{DateTime.Now:yyyyMMdd-HHmmss}.gif");
                await Task.Run(() =>
                {
                    using var stream = File.Create(dest);
                    CuWriteAnimatedGif(stream, frames, outW, outH,
                        Math.Max(2, (int)Math.Round(100.0 / fps)));
                });
                return L.T(
                    $"✅ اتحفظ التسجيل: {dest}\n" +
                    $"{frames.Count} إطار، {outW}x{outH}، " +
                    $"{SystemInfo.FormatBytes(new FileInfo(dest).Length)}.",
                    $"✅ Recording saved: {dest}\n" +
                    $"{frames.Count} frames, {outW}x{outH}, " +
                    $"{SystemInfo.FormatBytes(new FileInfo(dest).Length)}.");
            }),

        Tool("🎨 ملتقط لون من الشاشة", "🎨 Screen color picker",
            "يلتقط لون البكسل تحت مؤشر الفأرة ويعرض HEX وRGB وHSL وينسخ HEX",
            "Picks the pixel color under the mouse cursor, shows HEX/RGB/HSL and copies the HEX",
            async () =>
            {
                int pick = PickOneFromList("التقاط اللون:", "Pick a color:",
                    new List<string>
                    {
                        L.T("بعد 3 ثواني (حرّك المؤشر فوق اللون)",
                            "In 3 seconds (hover the cursor over the color)"),
                        L.T("فورًا عند المؤشر الحالي", "Immediately at the cursor")
                    });
                if (pick < 0) return L.Cancelled;
                if (pick == 0)
                {
                    for (int i = 3; i >= 1; i--)
                    {
                        Log(L.T($"🎨 الالتقاط بعد {i} — ثبّت المؤشر فوق اللون...",
                                $"🎨 Picking in {i} — hold the cursor over the color..."));
                        await Task.Delay(1000);
                    }
                }
                if (!CuGetCursorPos(out var pt))
                    return L.T("⚠️ مقدرناش نقرأ مكان المؤشر.",
                               "⚠️ Could not read the cursor position.");
                IntPtr dc = CuGetDC(IntPtr.Zero);
                if (dc == IntPtr.Zero)
                    return L.T("⚠️ مقدرناش نوصل لسياق الشاشة.",
                               "⚠️ Could not access the screen device context.");
                uint colorRef;
                try { colorRef = CuGetPixel(dc, pt.X, pt.Y); }
                finally { CuReleaseDC(IntPtr.Zero, dc); }
                if (colorRef == 0xFFFFFFFF)
                    return L.T("⚠️ البكسل ده بره منطقة قابلة للقراءة.",
                               "⚠️ That pixel is outside a readable area.");
                int r = (int)(colorRef & 0xFF);
                int g = (int)((colorRef >> 8) & 0xFF);
                int b = (int)((colorRef >> 16) & 0xFF);
                string hex = $"#{r:X2}{g:X2}{b:X2}";
                var (h, s, l) = CuRgbToHsl(r, g, b);
                System.Windows.Clipboard.SetText(hex);
                return L.T(
                    $"🎨 اللون عند ({pt.X}, {pt.Y}):\nHEX: {hex} (اتنسخ للحافظة)\n" +
                    $"RGB: {r}, {g}, {b}\nHSL: {h:F0}°, {s:F0}%, {l:F0}%",
                    $"🎨 Color at ({pt.X}, {pt.Y}):\nHEX: {hex} (copied)\n" +
                    $"RGB: {r}, {g}, {b}\nHSL: {h:F0}°, {s:F0}%, {l:F0}%");
            }),

        Tool("📌 تثبيت نافذة فوق الكل", "📌 Pin a window on top",
            "يثبّت أي نافذة فوق باقي النوافذ أو يلغي التثبيت",
            "Pins any window above the others, or unpins it",
            async () =>
            {
                int pick = PickOneFromList("تثبيت نافذة:", "Pin a window:",
                    new List<string>
                    {
                        L.T("تثبيت نافذة تختارها (عدّ 3 ثواني للتبديل ليها)",
                            "Pin a window you switch to (3-second countdown)"),
                        L.T("إلغاء تثبيت النافذة الأمامية (عدّ 3 ثواني)",
                            "Unpin the foreground window (3-second countdown)"),
                        L.T("تثبيت/إلغاء تثبيت نافذة دجن نفسها",
                            "Pin/unpin the Djn window itself"),
                        L.T($"إلغاء تثبيت الكل ({_cuPinnedWindows.Count} مثبتة بدجن)",
                            $"Unpin all ({_cuPinnedWindows.Count} pinned by Djn)")
                    });
                if (pick < 0) return L.Cancelled;
                if (pick == 2)
                {
                    Topmost = !Topmost;
                    return Topmost
                        ? L.T("📌 نافذة دجن مثبتة فوق الكل. شغّل الأداة تاني للإلغاء.",
                              "📌 Djn is pinned on top. Run again to unpin.")
                        : L.T("✅ اتلغى تثبيت نافذة دجن.",
                              "✅ Djn is no longer pinned.");
                }
                if (pick == 3)
                {
                    int done = 0;
                    foreach (IntPtr hwnd in _cuPinnedWindows.Keys.ToList())
                        if (CuIsWindow(hwnd) && CuSetWindowTopmost(hwnd, false))
                            done++;
                    _cuPinnedWindows.Clear();
                    return L.T($"✅ اتلغى تثبيت {done} نافذة.",
                               $"✅ Unpinned {done} window(s).");
                }
                for (int i = 3; i >= 1; i--)
                {
                    Log(L.T($"📌 بدّل للنافذة المطلوبة... {i}",
                            $"📌 Switch to the target window... {i}"));
                    await Task.Delay(1000);
                }
                IntPtr target = CuGetForegroundWindow();
                if (target == IntPtr.Zero)
                    return L.T("⚠️ مفيش نافذة أمامية دلوقتي.",
                               "⚠️ There is no foreground window right now.");
                if (target == new System.Windows.Interop.WindowInteropHelper(this).Handle)
                    return L.T(
                        "دي نافذة دجن نفسها — استخدم خيار تثبيت دجن، أو بدّل " +
                        "لنافذة تانية أثناء العدّ التنازلي.",
                        "That is the Djn window itself — use the Djn option, " +
                        "or switch to another window during the countdown.");
                string className = CuWindowClass(target);
                if (className is "Progman" or "WorkerW" or "Shell_TrayWnd")
                    return L.T("⚠️ دي سطح المكتب أو شريط المهام، مش هينفع تتثبت.",
                               "⚠️ That is the desktop or taskbar; it cannot be pinned.");
                string title = CuWindowTitle(target);
                bool pin = pick == 0;
                if (!CuSetWindowTopmost(target, pin))
                    return L.T(
                        $"⚠️ الويندوز رفض تغيير حالة النافذة «{title}» " +
                        "(ممكن تكون شغالة كمسؤول ودجن لأ).",
                        $"⚠️ Windows refused to change \"{title}\" " +
                        "(it may be running as administrator while Djn is not).");
                if (pin) _cuPinnedWindows[target] = title;
                else _cuPinnedWindows.Remove(target);
                return pin
                    ? L.T($"📌 اتثبتت «{title}» فوق الكل. للإلغاء شغّل الأداة واختار إلغاء التثبيت.",
                          $"📌 \"{title}\" is pinned on top. Run this tool and choose unpin to undo.")
                    : L.T($"✅ اتلغى تثبيت «{title}».",
                          $"✅ \"{title}\" is no longer pinned.");
            }),

        Tool("🖼️ مبدّل خلفيات من مجلد", "🖼️ Wallpaper rotator from a folder",
            "يبدّل خلفية سطح المكتب من صور مجلد كل فترة أثناء تشغيل دجن",
            "Rotates the desktop wallpaper from a folder's images while Djn runs",
            () =>
            {
                int pick = PickOneFromList("مبدّل الخلفيات:", "Wallpaper rotator:",
                    new List<string>
                    {
                        L.T("بدء التبديل من مجلد", "Start rotating from a folder"),
                        L.T("الخلفية التالية دلوقتي", "Next wallpaper now"),
                        L.T("إيقاف التبديل", "Stop rotating")
                    });
                if (pick < 0) return Task.FromResult<string?>(L.Cancelled);
                if (pick == 1)
                {
                    if (_cuWallpapers.Count == 0)
                        return Task.FromResult<string?>(L.T(
                            "مفيش تبديل شغال. ابدأ من مجلد الأول.",
                            "No rotation is set up. Start from a folder first."));
                    return Task.FromResult<string?>(CuApplyNextWallpaper());
                }
                if (pick == 2)
                {
                    if (_cuWallpaperTimer == null && _cuWallpapers.Count == 0)
                        return Task.FromResult<string?>(L.T(
                            "التبديل مش شغال أصلًا.", "Rotation is not running."));
                    _cuWallpaperTimer?.Stop();
                    _cuWallpaperTimer = null;
                    string note = "";
                    if (_cuOriginalWallpaper != null
                        && File.Exists(_cuOriginalWallpaper)
                        && Confirm(
                            "ترجع الخلفية الأصلية اللي كانت قبل التبديل؟",
                            "Restore the wallpaper from before rotation?"))
                    {
                        note = CuSetWallpaper(_cuOriginalWallpaper, null)
                            ? L.T("\n✅ رجعت الخلفية الأصلية.",
                                  "\n✅ Original wallpaper restored.")
                            : L.T("\n⚠️ مقدرناش نرجع الخلفية الأصلية.",
                                  "\n⚠️ Could not restore the original wallpaper.");
                    }
                    _cuWallpapers = new List<string>();
                    _cuOriginalWallpaper = null;
                    return Task.FromResult<string?>(L.T(
                        "⏸️ وقف تبديل الخلفيات.", "⏸️ Wallpaper rotation stopped.")
                        + note);
                }
                string? folder = PickFolder(
                    "اختار مجلد الصور", "Pick the images folder");
                if (folder == null) return Task.FromResult<string?>(L.Cancelled);
                var images = Directory.EnumerateFiles(folder)
                    .Where(f => new[] { ".jpg", ".jpeg", ".png", ".bmp" }
                        .Contains(Path.GetExtension(f).ToLowerInvariant()))
                    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                    .Take(500).ToList();
                if (images.Count == 0)
                    return Task.FromResult<string?>(L.T(
                        "⚠️ المجلد مفيهوش صور JPG/PNG/BMP في المستوى الأول.",
                        "⚠️ No JPG/PNG/BMP images in the folder's top level."));
                string? minutesText = AskText(
                    "التبديل كل كام دقيقة؟ (1 إلى 240)",
                    "Rotate every how many minutes? (1 to 240)", "15");
                if (minutesText == null
                    || !int.TryParse(minutesText, out int minutes))
                    return Task.FromResult<string?>(L.Cancelled);
                minutes = Math.Clamp(minutes, 1, 240);
                int stylePick = PickOneFromList(
                    "طريقة عرض الخلفية:", "Wallpaper fit:",
                    new List<string>
                    {
                        L.T("ملء الشاشة (قصّ)", "Fill (crop)"),
                        L.T("احتواء كامل", "Fit"),
                        L.T("تمديد", "Stretch"),
                        L.T("في المنتصف", "Center"),
                        L.T("تكرار (بلاط)", "Tile")
                    });
                if (stylePick < 0) return Task.FromResult<string?>(L.Cancelled);
                (string style, string tile) = stylePick switch
                {
                    0 => ("10", "0"), 1 => ("6", "0"), 2 => ("2", "0"),
                    3 => ("0", "0"), _ => ("0", "1")
                };
                _cuOriginalWallpaper = CuCurrentWallpaperPath();
                // Shuffle once so the order feels random, then cycle.
                var rng = new Random();
                _cuWallpapers = images.OrderBy(_ => rng.Next()).ToList();
                _cuWallpaperIndex = 0;
                _cuWallpaperTimer?.Stop();
                _cuWallpaperTimer = new DispatcherTimer
                {
                    Interval = TimeSpan.FromMinutes(minutes)
                };
                _cuWallpaperTimer.Tick += (_, _) =>
                    Log(CuApplyNextWallpaper());
                _cuWallpaperTimer.Start();
                string first = CuApplyNextWallpaper((style, tile));
                return Task.FromResult<string?>(L.T(
                    $"✅ التبديل بدأ: {_cuWallpapers.Count} صورة، كل {minutes} " +
                    "دقيقة، طول ما دجن شغال.\n",
                    $"✅ Rotation started: {_cuWallpapers.Count} image(s), every " +
                    $"{minutes} min, while Djn runs.\n") + first);
            }),

        Tool("⏱️ وقت الشاشة حسب البرنامج", "⏱️ Screen time by program",
            "يقيس وقت استخدام كل برنامج أمامي أثناء تشغيل دجن ويعرض تقريرًا",
            "Measures foreground time per program while Djn runs and shows a report",
            () =>
            {
                int pick = PickOneFromList("وقت الشاشة:", "Screen time:",
                    new List<string>
                    {
                        L.T("بدء القياس", "Start measuring"),
                        L.T("عرض التقرير", "Show report"),
                        L.T("تصدير التقرير لملف على سطح المكتب",
                            "Export report to a Desktop file"),
                        L.T("إيقاف وتصفير", "Stop and reset")
                    });
                if (pick < 0) return Task.FromResult<string?>(L.Cancelled);
                switch (pick)
                {
                    case 0:
                    {
                        if (_cuScreenTimeTimer != null)
                            return Task.FromResult<string?>(L.T(
                                "القياس شغال أصلًا من " +
                                $"{_cuScreenTimeStarted:HH:mm:ss}.",
                                "Already measuring since " +
                                $"{_cuScreenTimeStarted:HH:mm:ss}."));
                        _cuScreenTime.Clear();
                        _cuScreenTimeCurrent = null;
                        _cuScreenTimeStarted = DateTime.Now;
                        _cuScreenTimeLastSample = DateTime.Now;
                        _cuScreenTimeTimer = new DispatcherTimer
                        {
                            Interval = TimeSpan.FromSeconds(2)
                        };
                        _cuScreenTimeTimer.Tick += (_, _) => CuScreenTimeSample();
                        _cuScreenTimeTimer.Start();
                        return Task.FromResult<string?>(L.T(
                            "✅ القياس بدأ. بنسجل اسم البرنامج الأمامي بس " +
                            "(مش عناوين النوافذ)، والوقت اللي مفيهوش نشاط " +
                            "أكتر من دقيقة بيتحسب «خامل». البيانات في الذاكرة " +
                            "وبتضيع لما دجن يقفل إلا لو صدّرت التقرير.",
                            "✅ Measuring started. Only the foreground program " +
                            "name is recorded (never window titles); over a " +
                            "minute without input counts as idle. Data lives in " +
                            "memory and is lost when Djn closes unless exported."));
                    }
                    case 1:
                        return Task.FromResult<string?>(CuScreenTimeReport());
                    case 2:
                    {
                        string dest = Path.Combine(
                            Environment.GetFolderPath(
                                Environment.SpecialFolder.Desktop),
                            $"djn-screen-time-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
                        File.WriteAllText(dest, CuScreenTimeReport());
                        return Task.FromResult<string?>(L.T(
                            $"✅ اتصدّر التقرير: {dest}",
                            $"✅ Report exported: {dest}"));
                    }
                    default:
                    {
                        if (_cuScreenTimeTimer == null
                            && _cuScreenTime.Count == 0)
                            return Task.FromResult<string?>(L.T(
                                "مفيش قياس شغال ولا بيانات.",
                                "No measurement running and no data."));
                        if (!Confirm(
                                "إيقاف القياس ومسح البيانات المسجلة؟ " +
                                "(صدّر التقرير الأول لو عاوزه)",
                                "Stop measuring and erase the recorded data? " +
                                "(Export first if you want to keep it)"))
                            return Task.FromResult<string?>(L.Cancelled);
                        _cuScreenTimeTimer?.Stop();
                        _cuScreenTimeTimer = null;
                        _cuScreenTime.Clear();
                        _cuScreenTimeCurrent = null;
                        return Task.FromResult<string?>(L.T(
                            "✅ وقف القياس واتمسحت البيانات.",
                            "✅ Measuring stopped and data erased."));
                    }
                }
            }),

        Tool("🧘 تذكير استراحة دوري", "🧘 Recurring break reminder",
            "ينبّهك كل فترة تاخد استراحة وتريّح عينك، أثناء تشغيل دجن",
            "Reminds you at a set interval to take a break and rest your eyes, while Djn runs",
            () =>
            {
                int pick = PickOneFromList("تذكير الاستراحة:", "Break reminder:",
                    new List<string>
                    {
                        L.T("بدء التذكير", "Start reminders"),
                        L.T("الحالة والموعد الجاي", "Status and next reminder"),
                        L.T("إيقاف التذكير", "Stop reminders")
                    });
                if (pick < 0) return Task.FromResult<string?>(L.Cancelled);
                if (pick == 1)
                    return Task.FromResult<string?>(_cuBreakTimer == null
                        ? L.T("التذكير مش شغال.", "Reminders are not running.")
                        : L.T($"التذكير شغال كل {_cuBreakMinutes} دقيقة. " +
                              $"الموعد الجاي: {_cuBreakNextDue:HH:mm:ss}.",
                              $"Reminding every {_cuBreakMinutes} min. " +
                              $"Next: {_cuBreakNextDue:HH:mm:ss}."));
                if (pick == 2)
                {
                    if (_cuBreakTimer == null)
                        return Task.FromResult<string?>(L.T(
                            "التذكير مش شغال أصلًا.", "Reminders are not running."));
                    _cuBreakTimer.Stop();
                    _cuBreakTimer = null;
                    return Task.FromResult<string?>(L.T(
                        "⏸️ وقف تذكير الاستراحة.", "⏸️ Break reminders stopped."));
                }
                string? minutesText = AskText(
                    "التذكير كل كام دقيقة؟ (5 إلى 240)",
                    "Remind every how many minutes? (5 to 240)", "45");
                if (minutesText == null
                    || !int.TryParse(minutesText, out int minutes))
                    return Task.FromResult<string?>(L.Cancelled);
                minutes = Math.Clamp(minutes, 5, 240);
                string? message = AskText(
                    "رسالة التذكير (اختياري):", "Reminder message (optional):",
                    L.T("قوم اتحرك وريّح عينك شوية 🧘",
                        "Stand up, move, and rest your eyes 🧘"));
                if (message == null) return Task.FromResult<string?>(L.Cancelled);
                if (string.IsNullOrWhiteSpace(message))
                    message = L.T("خد استراحة 🧘", "Take a break 🧘");
                _cuBreakMinutes = minutes;
                _cuBreakTimer?.Stop();
                _cuBreakTimer = new DispatcherTimer
                {
                    Interval = TimeSpan.FromMinutes(minutes)
                };
                _cuBreakTimer.Tick += (_, _) => CuBreakDue(message);
                _cuBreakTimer.Start();
                _cuBreakNextDue = DateTime.Now.AddMinutes(minutes);
                return Task.FromResult<string?>(L.T(
                    $"✅ التذكير هيظهر كل {minutes} دقيقة طول ما دجن شغال. " +
                    $"أول موعد: {_cuBreakNextDue:HH:mm:ss}.",
                    $"✅ A reminder will appear every {minutes} min while Djn " +
                    $"runs. First at {_cuBreakNextDue:HH:mm:ss}."));
            }),

        Tool("🎨 ثيمات لون التطبيق", "🎨 App accent themes",
            "يغيّر لون دجن المميز فورًا ويحفظ اختيارك",
            "Changes Djn's accent color instantly and saves your choice",
            () =>
            {
                var presets = new List<(string NameAr, string NameEn,
                    string Accent, string Dark)>
                {
                    ("ذهبي (الافتراضي)", "Gold (default)", "#FFC83C", "#E8A90C"),
                    ("أزرق", "Blue", "#4DA3FF", "#2B7CD3"),
                    ("أخضر", "Green", "#3ED97E", "#25A85A"),
                    ("بنفسجي", "Purple", "#B07CFF", "#8A52E8"),
                    ("وردي", "Pink", "#FF6FA5", "#E04A84"),
                    ("سماوي", "Teal", "#2FD4C4", "#1AA79A"),
                    ("برتقالي", "Orange", "#FF8A3C", "#E06A1C"),
                    ("أحمر", "Red", "#FF5252", "#D93636")
                };
                var labels = presets
                    .Select(p => $"{L.T(p.NameAr, p.NameEn)}  {p.Accent}")
                    .Append(L.T("لون مخصص بصيغة #RRGGBB", "Custom #RRGGBB color"))
                    .ToList();
                int pick = PickOneFromList(
                    "اختر لون التطبيق:", "Choose the app accent:", labels);
                if (pick < 0) return Task.FromResult<string?>(L.Cancelled);
                string name, accent, dark;
                if (pick < presets.Count)
                {
                    var p = presets[pick];
                    name = L.T(p.NameAr, p.NameEn);
                    accent = p.Accent; dark = p.Dark;
                }
                else
                {
                    string? hex = AskText(
                        "اللون بصيغة #RRGGBB:", "Color as #RRGGBB:", "#FFC83C");
                    if (string.IsNullOrWhiteSpace(hex)
                        || !Regex.IsMatch(hex.Trim(), "^#[0-9A-Fa-f]{6}$"))
                        return Task.FromResult<string?>(L.T(
                            "⚠️ الصيغة لازم تكون #RRGGBB (ست خانات hex).",
                            "⚠️ Use #RRGGBB format (six hex digits)."));
                    accent = hex.Trim().ToUpperInvariant();
                    dark = CuDarkenHex(accent, 0.78);
                    name = L.T("مخصص", "Custom");
                }
                if (!CuApplyAccentTheme(accent, dark))
                    return Task.FromResult<string?>(L.T(
                        "⚠️ مقدرناش نطبق اللون على الواجهة.",
                        "⚠️ Could not apply the color to the interface."));
                string path = Path.Combine(CuSettingsDir, "accent-theme.json");
                CuSaveTextAtomic(path, JsonSerializer.Serialize(new
                {
                    name, accent, dark
                }));
                return Task.FromResult<string?>(L.T(
                    $"✅ اتطبق ثيم «{name}» ({accent}) واتحفظ اختيارك في:\n{path}",
                    $"✅ \"{name}\" theme ({accent}) applied and saved to:\n{path}"));
            }),

        Tool("⌨️ اختصارات الأقسام القابلة للتعديل", "⌨️ Editable section shortcuts",
            "يخصّص اختصار لوحة مفاتيح لكل قسم ويحفظ الخريطة",
            "Customizes a keyboard shortcut per section and saves the map",
            () =>
            {
                var sections = CuShortcutSections();
                int pick = PickOneFromList("اختصارات الأقسام:", "Section shortcuts:",
                    new List<string>
                    {
                        L.T("عرض الخريطة الحالية", "View current map"),
                        L.T("تعديل اختصار قسم", "Edit a section's shortcut"),
                        L.T("استعادة الافتراضي (Ctrl+أرقام)",
                            "Restore defaults (Ctrl+digits)")
                    });
                if (pick < 0) return Task.FromResult<string?>(L.Cancelled);
                var map = CuLoadSectionShortcuts();
                if (pick == 0)
                {
                    var lines = sections.Select(s =>
                        $"{CuSectionLabel(s)}: {map[s]}").ToList();
                    lines.Add("");
                    lines.Add(L.T(
                        "الخريطة محفوظة في section-shortcuts.json داخل مجلد " +
                        "إعدادات دجن، وتُفعَّل من معالج مفاتيح النافذة الرئيسية.",
                        "The map is saved in section-shortcuts.json in Djn's " +
                        "settings folder and is activated by the main window's " +
                        "key handler."));
                    return Task.FromResult<string?>(Lines(lines));
                }
                if (pick == 2)
                {
                    if (!Confirm(
                            "استعادة الاختصارات الافتراضية ومسح تعديلاتك؟",
                            "Restore default shortcuts and erase your edits?"))
                        return Task.FromResult<string?>(L.Cancelled);
                    string path = Path.Combine(
                        CuSettingsDir, "section-shortcuts.json");
                    if (File.Exists(path)) File.Delete(path);
                    return Task.FromResult<string?>(L.T(
                        "✅ رجعت الاختصارات الافتراضية (Ctrl+1 ... Ctrl+0، Ctrl+-).",
                        "✅ Default shortcuts restored (Ctrl+1 ... Ctrl+0, Ctrl+-)."));
                }
                var labels = sections
                    .Select(s => $"{CuSectionLabel(s)}  [{map[s]}]").ToList();
                int sectionPick = PickOneFromList(
                    "اختر القسم:", "Pick the section:", labels);
                if (sectionPick < 0) return Task.FromResult<string?>(L.Cancelled);
                string section = sections[sectionPick];
                string? combo = AskText(
                    $"الاختصار الجديد لقسم {CuSectionLabel(section)} " +
                    "(مثال: Ctrl+Shift+D أو Alt+F5):",
                    $"New shortcut for {CuSectionLabel(section)} " +
                    "(e.g. Ctrl+Shift+D or Alt+F5):", map[section]);
                if (string.IsNullOrWhiteSpace(combo))
                    return Task.FromResult<string?>(L.Cancelled);
                combo = CuNormalizeShortcut(combo);
                if (!CuTryParseShortcut(combo, out _, out _))
                    return Task.FromResult<string?>(L.T(
                        "⚠️ صيغة غير صالحة. استخدم معدّلات Ctrl/Alt/Shift " +
                        "مع حرف أو رقم أو F1-F12، ولازم معدّل واحد على الأقل.",
                        "⚠️ Invalid format. Use Ctrl/Alt/Shift modifiers with " +
                        "a letter, digit or F1-F12; at least one modifier is required."));
                if (combo.Equals("Ctrl+F", StringComparison.OrdinalIgnoreCase))
                    return Task.FromResult<string?>(L.T(
                        "⚠️ Ctrl+F محجوز للبحث داخل دجن.",
                        "⚠️ Ctrl+F is reserved for in-app search."));
                string? conflict = map
                    .Where(kv => kv.Key != section
                        && kv.Value.Equals(combo,
                            StringComparison.OrdinalIgnoreCase))
                    .Select(kv => kv.Key).FirstOrDefault();
                if (conflict != null)
                    return Task.FromResult<string?>(L.T(
                        $"⚠️ الاختصار {combo} مستخدم أصلًا لقسم " +
                        $"{CuSectionLabel(conflict)}.",
                        $"⚠️ {combo} is already used by " +
                        $"{CuSectionLabel(conflict)}."));
                map[section] = combo;
                CuSaveTextAtomic(
                    Path.Combine(CuSettingsDir, "section-shortcuts.json"),
                    JsonSerializer.Serialize(map,
                        new JsonSerializerOptions { WriteIndented = true }));
                return Task.FromResult<string?>(L.T(
                    $"✅ اختصار {CuSectionLabel(section)} بقى {combo} واتحفظ.",
                    $"✅ {CuSectionLabel(section)} shortcut is now {combo} and saved."));
            }),

        Tool("⌨️ اختبار لوحة المفاتيح", "⌨️ Keyboard test",
            "نافذة تفاعلية تسجل كل مفتاح تدوسه عشان تكتشف المفاتيح الميتة أو العالقة",
            "Interactive window recording every key you press to spot dead or stuck keys",
            () =>
            {
                var pressed = new HashSet<string>();
                var held = new HashSet<string>();
                var log = new TextBox
                {
                    IsReadOnly = true,
                    AcceptsReturn = true,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    Height = 260,
                    Background = new SolidColorBrush(
                        MediaColor.FromRgb(0x10, 0x10, 0x1E)),
                    Foreground = MediaBrushes.White,
                    FontFamily = new System.Windows.Media.FontFamily("Consolas"),
                    FontSize = 13
                };
                var status = new TextBlock
                {
                    Text = L.T("دوس أي مفاتيح... (الإغلاق من الزرار تحت)",
                               "Press any keys... (close with the button below)"),
                    Foreground = MediaBrushes.White,
                    FontWeight = FontWeights.Bold,
                    Margin = new Thickness(0, 0, 0, 8)
                };
                var close = new Button
                {
                    Content = L.T("إغلاق وعرض الملخص", "Close and show summary"),
                    MinWidth = 180,
                    Margin = new Thickness(0, 10, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                var stack = new StackPanel { Margin = new Thickness(16) };
                stack.Children.Add(status);
                stack.Children.Add(log);
                stack.Children.Add(close);
                var dialog = new Window
                {
                    Title = L.T("⌨️ اختبار لوحة المفاتيح", "⌨️ Keyboard test"),
                    Content = stack,
                    Owner = this,
                    WindowStartupLocation = WindowStartupLocation.CenterOwner,
                    Width = 560,
                    SizeToContent = SizeToContent.Height,
                    ResizeMode = ResizeMode.NoResize,
                    Background = new SolidColorBrush(
                        MediaColor.FromRgb(0x18, 0x18, 0x2A)),
                    FlowDirection = FlowDirection
                };
                string KeyName(KeyEventArgs e)
                {
                    Key key = e.Key == Key.System ? e.SystemKey : e.Key;
                    return key.ToString();
                }
                dialog.PreviewKeyDown += (_, e) =>
                {
                    string name = KeyName(e);
                    bool repeat = e.IsRepeat;
                    held.Add(name);
                    pressed.Add(name);
                    status.Text = L.T(
                        $"آخر مفتاح: {name}{(repeat ? " (تكرار)" : "")} | " +
                        $"مفاتيح مختلفة اتجربت: {pressed.Count} | " +
                        $"مضغوط دلوقتي: {string.Join("+", held)}",
                        $"Last key: {name}{(repeat ? " (repeat)" : "")} | " +
                        $"Distinct keys tested: {pressed.Count} | " +
                        $"Held now: {string.Join("+", held)}");
                    if (!repeat)
                    {
                        log.AppendText(
                            $"[{DateTime.Now:HH:mm:ss}] ↓ {name}\n");
                        log.ScrollToEnd();
                    }
                    e.Handled = true;
                };
                dialog.PreviewKeyUp += (_, e) =>
                {
                    held.Remove(KeyName(e));
                    e.Handled = true;
                };
                close.Click += (_, _) => dialog.DialogResult = true;
                dialog.ShowDialog();
                if (pressed.Count == 0)
                    return Task.FromResult<string?>(L.T(
                        "مفيش مفاتيح اتسجلت. افتح الاختبار ودوس مفاتيح " +
                        "عشان تتأكد إنها شغالة.",
                        "No keys were recorded. Open the test and press keys " +
                        "to verify they work."));
                string stuck = held.Count > 0
                    ? L.T($"\n⚠️ مفاتيح لسه مسجلة كمضغوطة عند الإغلاق: " +
                          $"{string.Join(", ", held)} — ممكن تكون عالقة.",
                          $"\n⚠️ Keys still registered as held at close: " +
                          $"{string.Join(", ", held)} — possibly stuck.")
                    : "";
                return Task.FromResult<string?>(L.T(
                    $"✅ اتجرب {pressed.Count} مفتاح مختلف:\n" +
                    string.Join(", ", pressed.OrderBy(k => k)) + stuck,
                    $"✅ {pressed.Count} distinct key(s) tested:\n" +
                    string.Join(", ", pressed.OrderBy(k => k)) + stuck));
            }),

        Tool("🖥️ اختبار بكسلات الشاشة", "🖥️ Dead pixel test",
            "شاشة كاملة بألوان صلبة وتدرج لاكتشاف البكسلات الميتة أو العالقة",
            "Full-screen solid colors and a gradient to spot dead or stuck pixels",
            () =>
            {
                var steps = new List<(string Ar, string En, WpfBrush Brush)>
                {
                    ("أسود", "Black", MediaBrushes.Black),
                    ("أبيض", "White", MediaBrushes.White),
                    ("أحمر", "Red", new SolidColorBrush(
                        MediaColor.FromRgb(255, 0, 0))),
                    ("أخضر", "Green", new SolidColorBrush(
                        MediaColor.FromRgb(0, 255, 0))),
                    ("أزرق", "Blue", new SolidColorBrush(
                        MediaColor.FromRgb(0, 0, 255))),
                    ("رمادي", "Gray", new SolidColorBrush(
                        MediaColor.FromRgb(128, 128, 128))),
                    ("تدرج (فحص التقطيع اللوني)", "Gradient (banding check)",
                        new LinearGradientBrush(
                            MediaColor.FromRgb(0, 0, 0),
                            MediaColor.FromRgb(255, 255, 255), 0))
                };
                int index = 0;
                var label = new TextBlock
                {
                    Foreground = MediaBrushes.White,
                    Background = new SolidColorBrush(
                        MediaColor.FromArgb(160, 0, 0, 0)),
                    FontSize = 15,
                    Padding = new Thickness(10, 5, 10, 5),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(14)
                };
                var grid = new Grid();
                grid.Children.Add(label);
                var dialog = new Window
                {
                    Title = L.T("اختبار البكسلات", "Pixel test"),
                    Content = grid,
                    Owner = this,
                    WindowStyle = WindowStyle.None,
                    WindowState = WindowState.Maximized,
                    Topmost = true,
                    ResizeMode = ResizeMode.NoResize,
                    ShowInTaskbar = false
                };
                void Show()
                {
                    dialog.Background = steps[index].Brush;
                    label.Text = L.T(
                        $"{index + 1}/{steps.Count}: {steps[index].Ar} — " +
                        "دوس مسافة أو كليك للتالي، Esc للإنهاء. " +
                        "دوّر على نقط ثابتة لونها مختلف.",
                        $"{index + 1}/{steps.Count}: {steps[index].En} — " +
                        "Space or click for next, Esc to finish. " +
                        "Look for fixed dots of a different color.");
                }
                void Next()
                {
                    if (index >= steps.Count - 1) dialog.Close();
                    else { index++; Show(); }
                }
                dialog.KeyDown += (_, e) =>
                {
                    if (e.Key == Key.Escape) dialog.Close();
                    else Next();
                    e.Handled = true;
                };
                dialog.MouseLeftButtonDown += (_, _) => Next();
                dialog.MouseRightButtonDown += (_, _) => dialog.Close();
                Show();
                dialog.ShowDialog();
                return Task.FromResult<string?>(L.T(
                    $"✅ خلص اختبار البكسلات (وصلت للخطوة {index + 1} من " +
                    $"{steps.Count}). أي نقطة ثابتة ظهرت بلون مختلف على " +
                    "الألوان الصلبة هي بكسل ميت أو عالق.",
                    $"✅ Pixel test finished (reached step {index + 1} of " +
                    $"{steps.Count}). Any fixed dot of a different color on " +
                    "the solid screens is a dead or stuck pixel."));
            }),

        Tool("🖥️ أوضاع الشاشة: الدقة ومعدل التحديث",
             "🖥️ Display modes: resolution & refresh rate",
            "يعرض أوضاع الشاشة الرئيسية ويبدّل بينها بتأكيد وتراجع تلقائي آمن",
            "Lists primary display modes and switches with confirmation and safe auto-revert",
            () =>
            {
                var current = CuCurrentDisplayMode();
                if (current == null)
                    return Task.FromResult<string?>(L.T(
                        "⚠️ مقدرناش نقرأ وضع الشاشة الحالي.",
                        "⚠️ Could not read the current display mode."));
                var modes = CuListDisplayModes();
                if (modes.Count == 0)
                    return Task.FromResult<string?>(L.T(
                        "⚠️ مفيش أوضاع عرض متاحة للتبديل.",
                        "⚠️ No display modes available to switch to."));
                string Describe(CuDisplayMode m) =>
                    $"{m.Width}x{m.Height} @ {m.Frequency}Hz" +
                    (m.Equals(current) ? L.T("  (الحالي)", "  (current)") : "");
                int pick = PickOneFromList(
                    $"وضع الشاشة الحالي: {Describe(current)} — اختر وضعًا:",
                    $"Current mode: {Describe(current)} — pick a mode:",
                    modes.Select(Describe).ToList());
                if (pick < 0) return Task.FromResult<string?>(L.Cancelled);
                var target = modes[pick];
                if (target.Equals(current))
                    return Task.FromResult<string?>(L.T(
                        "ده الوضع الحالي أصلًا، مفيش تغيير.",
                        "That is already the current mode; nothing changed."));
                if (!Confirm(
                        $"التبديل إلى {Describe(target)}؟\n\n" +
                        "الشاشة ممكن تسودّ لحظات. بعد التبديل هيظهر تأكيد " +
                        "لمدة 15 ثانية: لو مدوستش «الاحتفاظ» هنرجع للوضع " +
                        "الحالي تلقائيًا. التغيير مؤقت ومبيتثبتش بعد إعادة " +
                        "التشغيل إلا لو اخترت تثبيته.",
                        $"Switch to {Describe(target)}?\n\n" +
                        "The screen may go black briefly. A 15-second " +
                        "confirmation will appear after switching: unless you " +
                        "click Keep, the current mode is restored automatically. " +
                        "The change is temporary and does not survive a restart " +
                        "unless you choose to persist it."))
                    return Task.FromResult<string?>(L.Cancelled);
                int test = CuChangeDisplayMode(target, testOnly: true);
                if (test != 0)
                    return Task.FromResult<string?>(L.T(
                        $"⚠️ التعريف رفض الوضع ده في الاختبار (كود {test})، " +
                        "ومفيش حاجة اتغيرت.",
                        $"⚠️ The driver rejected this mode in testing " +
                        $"(code {test}); nothing changed."));
                int applied = CuChangeDisplayMode(target, testOnly: false);
                if (applied != 0)
                    return Task.FromResult<string?>(L.T(
                        $"⚠️ التبديل فشل (كود {applied}). الوضع الحالي زي ما هو.",
                        $"⚠️ Switch failed (code {applied}). Current mode unchanged."));
                if (!CuConfirmKeepDisplayMode(target))
                {
                    int reverted = CuChangeDisplayMode(current, testOnly: false);
                    return Task.FromResult<string?>(reverted == 0
                        ? L.T($"↩️ رجعنا للوضع السابق {Describe(current)}.",
                              $"↩️ Reverted to the previous mode {Describe(current)}.")
                        : L.T("⚠️ مقدرناش نرجع تلقائيًا! بدّل يدويًا من " +
                              "إعدادات العرض في الويندوز، أو أعد تشغيل الجهاز " +
                              "(التغيير مؤقت ومش هيتثبت).",
                              "⚠️ Automatic revert failed! Switch back in " +
                              "Windows display settings, or restart (the change " +
                              "is temporary and will not persist)."));
                }
                string persistNote = "";
                if (Confirm(
                        "تثبيت الوضع ده بعد إعادة التشغيل كمان؟",
                        "Also persist this mode across restarts?"))
                {
                    int persisted = CuChangeDisplayMode(target,
                        testOnly: false, persist: true);
                    persistNote = persisted == 0
                        ? L.T("\n✅ اتثبت الوضع بعد إعادة التشغيل.",
                              "\n✅ Mode persisted across restarts.")
                        : L.T("\n⚠️ التثبيت فشل، الوضع شغال مؤقتًا بس.",
                              "\n⚠️ Persisting failed; the mode is temporary only.");
                }
                return Task.FromResult<string?>(L.T(
                    $"✅ الشاشة دلوقتي {Describe(target)}.",
                    $"✅ Display is now {Describe(target)}.") + persistNote);
            })
    };

    private List<ToolItem> CompensationPerformanceTools() => new()
    {
        Tool("💽 قياس سرعة القرص", "💽 Disk speed benchmark",
            "يقيس سرعة القراءة والكتابة المتسلسلة بملف مؤقت محدود بيتمسح بعدها",
            "Measures sequential read/write speed with a bounded temp file that is deleted after",
            async () =>
            {
                string? folder = PickFolder(
                    "اختار مجلد على القرص اللي عاوز تقيسه",
                    "Pick a folder on the drive to benchmark");
                if (folder == null) return L.Cancelled;
                int sizePick = PickOneFromList(
                    "حجم ملف الاختبار:", "Test file size:",
                    new List<string> { "64 MB", "128 MB", "256 MB" });
                if (sizePick < 0) return L.Cancelled;
                long totalBytes = (64L << 20) << sizePick;
                string root = Path.GetPathRoot(Path.GetFullPath(folder)) ?? "";
                var drive = new DriveInfo(root);
                if (drive.AvailableFreeSpace < totalBytes + (256L << 20))
                    return L.T(
                        $"⚠️ المساحة الفاضية على {root} مش كفاية لاختبار " +
                        $"{totalBytes >> 20}MB بأمان.",
                        $"⚠️ Not enough free space on {root} to safely run a " +
                        $"{totalBytes >> 20}MB test.");
                if (!Confirm(
                        $"هنكتب ملف مؤقت {totalBytes >> 20}MB في:\n{folder}\n" +
                        "ونقرأه تاني لقياس السرعة، وبعدين نمسحه. على أقراص " +
                        "SSD ده بيستهلك جزء صغير من عمر الكتابة.\n\nنكمل؟",
                        $"A temporary {totalBytes >> 20}MB file will be written " +
                        $"in:\n{folder}\nread back to measure speed, then " +
                        "deleted. On SSDs this uses a small amount of write " +
                        "endurance.\n\nContinue?"))
                    return L.Cancelled;
                Log(L.Working);
                return await Heavy(() =>
                {
                    string path = Path.Combine(folder,
                        $"djn-bench-{Guid.NewGuid():N}.tmp");
                    try
                    {
                        byte[] buffer = new byte[1 << 20];
                        new Random(12345).NextBytes(buffer);
                        long blocks = totalBytes / buffer.Length;
                        var writeClock = Stopwatch.StartNew();
                        using (var stream = new FileStream(path,
                                   FileMode.CreateNew, FileAccess.Write,
                                   FileShare.None, buffer.Length,
                                   FileOptions.WriteThrough))
                        {
                            for (long i = 0; i < blocks; i++)
                            {
                                buffer[0] = (byte)i; // defeat dedup/compression
                                buffer[1] = (byte)(i >> 8);
                                stream.Write(buffer, 0, buffer.Length);
                            }
                            stream.Flush(flushToDisk: true);
                        }
                        writeClock.Stop();
                        long checksum = 0;
                        var readClock = Stopwatch.StartNew();
                        using (var stream = new FileStream(path,
                                   FileMode.Open, FileAccess.Read,
                                   FileShare.None, buffer.Length,
                                   FileOptions.SequentialScan))
                        {
                            int read;
                            while ((read = stream.Read(
                                       buffer, 0, buffer.Length)) > 0)
                                checksum += buffer[0] + buffer[read - 1];
                        }
                        readClock.Stop();
                        double writeMbps = totalBytes / 1048576.0
                            / writeClock.Elapsed.TotalSeconds;
                        double readMbps = totalBytes / 1048576.0
                            / readClock.Elapsed.TotalSeconds;
                        return L.T(
                            $"💽 نتيجة قياس {root} (ملف {totalBytes >> 20}MB):\n" +
                            $"الكتابة المتسلسلة: {writeMbps:N1} MB/s\n" +
                            $"القراءة المتسلسلة: {readMbps:N1} MB/s\n" +
                            "ملحوظة: القراءة ممكن تستفيد جزئيًا من كاش " +
                            "الويندوز فتظهر أسرع من القرص نفسه، والنتائج " +
                            $"بتتأثر بنشاط الخلفية. (بصمة تحقق: {checksum})",
                            $"💽 Benchmark for {root} ({totalBytes >> 20}MB file):\n" +
                            $"Sequential write: {writeMbps:N1} MB/s\n" +
                            $"Sequential read: {readMbps:N1} MB/s\n" +
                            "Note: reads may partly hit the Windows cache and " +
                            "look faster than the disk itself; background " +
                            $"activity affects results. (checksum: {checksum})");
                    }
                    finally
                    {
                        try
                        {
                            if (File.Exists(path)) File.Delete(path);
                        }
                        catch { /* reported by existence check below */ }
                        if (File.Exists(path))
                            Log(L.T(
                                $"⚠️ مقدرناش نمسح ملف الاختبار، امسحه يدويًا: {path}",
                                $"⚠️ Could not delete the test file; remove it manually: {path}"));
                    }
                });
            }),

        Tool("🧠 قياس سرعة المعالج", "🧠 CPU benchmark",
            "يقيس أداء نواة واحدة وكل الأنوية معًا بحمل حسابي ثابت",
            "Measures single-core and all-core performance with a fixed compute load",
            async () =>
            {
                if (!Confirm(
                        "القياس هيشغّل المعالج بكامل طاقته حوالي 5 ثواني " +
                        "(نواة واحدة ثم كل الأنوية). المراوح ممكن تعلى.\n\nنكمل؟",
                        "The benchmark will load the CPU fully for about 5 " +
                        "seconds (one core, then all cores). Fans may spin up." +
                        "\n\nContinue?"))
                    return L.Cancelled;
                Log(L.Working);
                return await Heavy(() =>
                {
                    // Warm up the JIT so it is not part of the measurement.
                    CuCpuWorkload(TimeSpan.FromMilliseconds(250));
                    var (singleOps, singleChecksum) =
                        CuCpuWorkload(TimeSpan.FromSeconds(2));
                    int threads = Environment.ProcessorCount;
                    var results = new (long Ops, long Checksum)[threads];
                    Parallel.For(0, threads, i =>
                        results[i] = CuCpuWorkload(TimeSpan.FromSeconds(2)));
                    long multiOps = results.Sum(r => r.Ops);
                    double singleRate = singleOps / 2.0 / 1e6;
                    double multiRate = multiOps / 2.0 / 1e6;
                    double scaling = singleOps > 0
                        ? (double)multiOps / singleOps : 0;
                    return L.T(
                        $"🧠 المعالج: {SystemInfo.CpuName()} ({threads} خيط)\n" +
                        $"نواة واحدة: {singleRate:N1} مليون عملية/ثانية\n" +
                        $"كل الأنوية: {multiRate:N1} مليون عملية/ثانية\n" +
                        $"التوسع مع الأنوية: x{scaling:N2}\n" +
                        "ملحوظة: الحمل حسابي صحيح ثابت للمقارنة النسبية، " +
                        "والحرارة ونشاط الخلفية بيأثروا على النتيجة. " +
                        $"(بصمة: {singleChecksum ^ results[0].Checksum})",
                        $"🧠 CPU: {SystemInfo.CpuName()} ({threads} threads)\n" +
                        $"Single core: {singleRate:N1} Mops/s\n" +
                        $"All cores: {multiRate:N1} Mops/s\n" +
                        $"Core scaling: x{scaling:N2}\n" +
                        "Note: a fixed integer workload for relative " +
                        "comparison; thermals and background load affect " +
                        $"results. (checksum: {singleChecksum ^ results[0].Checksum})");
                });
            }),

        Tool("🐏 قياس سرعة الذاكرة", "🐏 Memory bandwidth benchmark",
            "يقيس عرض نطاق نسخ وملء الذاكرة بمصفوفات محدودة الحجم",
            "Measures memory copy and fill bandwidth with bounded buffers",
            async () =>
            {
                var (_, ramTotal, ramFree) = SystemInfo.RamUsage();
                const int bufferBytes = 128 << 20; // 128 MB per buffer
                if (ramFree > 0 && ramFree < (ulong)bufferBytes * 4)
                    return L.T(
                        "⚠️ الرام الفاضية قليلة دلوقتي " +
                        $"({SystemInfo.FormatBytes(ramFree)}). اقفل برامج " +
                        "تقيلة وحاول تاني عشان القياس ميضغطش الجهاز.",
                        "⚠️ Free RAM is low right now " +
                        $"({SystemInfo.FormatBytes(ramFree)}). Close heavy " +
                        "programs and retry so the test does not strain the PC.");
                Log(L.Working);
                return await Heavy(() =>
                {
                    byte[] source = new byte[bufferBytes];
                    byte[] target = new byte[bufferBytes];
                    Array.Fill(source, (byte)0x5A);
                    // Copy bandwidth, time-boxed.
                    long copied = 0;
                    var clock = Stopwatch.StartNew();
                    while (clock.Elapsed < TimeSpan.FromSeconds(2))
                    {
                        Buffer.BlockCopy(source, 0, target, 0, bufferBytes);
                        copied += bufferBytes;
                    }
                    clock.Stop();
                    double copyGbps = copied / 1073741824.0
                        / clock.Elapsed.TotalSeconds;
                    // Fill (write) bandwidth, time-boxed.
                    long filled = 0;
                    byte value = 0xA5;
                    clock.Restart();
                    while (clock.Elapsed < TimeSpan.FromSeconds(2))
                    {
                        Array.Fill(target, value);
                        value ^= 0xFF;
                        filled += bufferBytes;
                    }
                    clock.Stop();
                    double fillGbps = filled / 1073741824.0
                        / clock.Elapsed.TotalSeconds;
                    long checksum = target[0] + target[bufferBytes - 1]
                        + source[bufferBytes / 2];
                    return L.T(
                        $"🐏 الرام: {SystemInfo.FormatBytes(ramTotal)} " +
                        $"(مصفوفتا اختبار 128MB)\n" +
                        $"نسخ الذاكرة: {copyGbps:N2} GB/s " +
                        $"(حركة فعلية قراءة+كتابة ≈ {copyGbps * 2:N2} GB/s)\n" +
                        $"ملء/كتابة الذاكرة: {fillGbps:N2} GB/s\n" +
                        "ملحوظة: النتائج تقريبية وبتتأثر بعدد قنوات الرام " +
                        $"ونشاط الخلفية. (بصمة: {checksum})",
                        $"🐏 RAM: {SystemInfo.FormatBytes(ramTotal)} " +
                        "(two 128MB test buffers)\n" +
                        $"Memory copy: {copyGbps:N2} GB/s " +
                        $"(actual read+write traffic ≈ {copyGbps * 2:N2} GB/s)\n" +
                        $"Memory fill/write: {fillGbps:N2} GB/s\n" +
                        "Note: approximate results; RAM channels and " +
                        $"background load matter. (checksum: {checksum})");
                });
            }),

        Tool("🐧 مدير WSL", "🐧 WSL manager",
            "يعرض توزيعات لينكس وحالتها ويقدر يوقف توزيعة أو يقفل WSL كله",
            "Lists Linux distributions and their state; can terminate one or shut WSL down",
            async () =>
            {
                string? wsl = CuFindWsl();
                if (wsl == null)
                    return L.T(
                        "⚠️ ملقيناش wsl.exe في مجلد النظام الرسمي " +
                        "(System32). غالبًا WSL مش مثبت على الجهاز ده.",
                        "⚠️ wsl.exe was not found in the official system " +
                        "folder (System32). WSL is probably not installed.");
                int pick = PickOneFromList("مدير WSL:", "WSL manager:",
                    new List<string>
                    {
                        L.T("عرض التوزيعات وحالتها", "List distributions and state"),
                        L.T("حالة WSL العامة", "Overall WSL status"),
                        L.T("إيقاف توزيعة معينة (Terminate)",
                            "Terminate a distribution"),
                        L.T("إيقاف WSL بالكامل (Shutdown)", "Shut down all of WSL")
                    });
                if (pick < 0) return L.Cancelled;
                try
                {
                    switch (pick)
                    {
                        case 0:
                        {
                            var (exit, output) = await CuRunExeAsync(wsl,
                                new[] { "--list", "--verbose" }, 30,
                                unicodeOutput: true);
                            return exit == 0 && output.Length > 0
                                ? "🐧 WSL:\n" + output
                                : L.T($"⚠️ wsl رجّع كود {exit}:\n{output}",
                                      $"⚠️ wsl returned code {exit}:\n{output}");
                        }
                        case 1:
                        {
                            var (exit, output) = await CuRunExeAsync(wsl,
                                new[] { "--status" }, 30, unicodeOutput: true);
                            return exit == 0 && output.Length > 0
                                ? "🐧 WSL:\n" + output
                                : L.T($"⚠️ wsl رجّع كود {exit}:\n{output}",
                                      $"⚠️ wsl returned code {exit}:\n{output}");
                        }
                        case 2:
                        {
                            var (listExit, listOutput) = await CuRunExeAsync(wsl,
                                new[] { "--list", "--quiet" }, 30,
                                unicodeOutput: true);
                            var distros = listOutput
                                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                                .Select(d => d.Trim().Trim('\0'))
                                .Where(d => d.Length > 0
                                    && Regex.IsMatch(d, @"^[A-Za-z0-9][A-Za-z0-9._\- ]*$"))
                                .ToList();
                            if (listExit != 0 || distros.Count == 0)
                                return L.T(
                                    "⚠️ مفيش توزيعات WSL مثبتة أو مقدرناش نقرأ القائمة.",
                                    "⚠️ No WSL distributions installed, or the list could not be read.");
                            int chosen = PickOneFromList(
                                "اختر توزيعة للإيقاف الفوري:",
                                "Pick a distribution to terminate:", distros);
                            if (chosen < 0) return L.Cancelled;
                            string distro = distros[chosen];
                            if (!Confirm(
                                    $"إيقاف «{distro}» فورًا؟ أي عمليات شغالة " +
                                    "جواها هتتقتل وممكن شغل غير محفوظ يضيع.",
                                    $"Terminate \"{distro}\" now? Running processes " +
                                    "inside it will be killed and unsaved work may be lost."))
                                return L.Cancelled;
                            var (exit, output) = await CuRunExeAsync(wsl,
                                new[] { "--terminate", distro }, 30,
                                unicodeOutput: true);
                            return exit == 0
                                ? L.T($"✅ اتوقفت «{distro}».",
                                      $"✅ \"{distro}\" terminated.")
                                : L.T($"⚠️ الإيقاف فشل (كود {exit}):\n{output}",
                                      $"⚠️ Terminate failed (code {exit}):\n{output}");
                        }
                        default:
                        {
                            if (!Confirm(
                                    "إيقاف WSL بالكامل؟ كل التوزيعات الشغالة " +
                                    "هتتقفل فورًا وممكن شغل غير محفوظ يضيع.",
                                    "Shut down all of WSL? Every running " +
                                    "distribution will stop immediately and " +
                                    "unsaved work may be lost."))
                                return L.Cancelled;
                            var (exit, output) = await CuRunExeAsync(wsl,
                                new[] { "--shutdown" }, 60, unicodeOutput: true);
                            return exit == 0
                                ? L.T("✅ اتقفل WSL بالكامل.",
                                      "✅ WSL shut down completely.")
                                : L.T($"⚠️ الإيقاف فشل (كود {exit}):\n{output}",
                                      $"⚠️ Shutdown failed (code {exit}):\n{output}");
                        }
                    }
                }
                catch (Exception ex)
                {
                    return L.T($"⚠️ خطأ أثناء تشغيل wsl.exe: {ex.Message}",
                               $"⚠️ Error running wsl.exe: {ex.Message}");
                }
            }),

        Tool("🌿 حالة Git لمجلد", "🌿 Git status for a folder",
            "يعرض فرع Git والتعديلات وآخر commit لمجلد تختاره، للقراءة فقط",
            "Shows the Git branch, changes and last commit for a folder you pick, read-only",
            async () =>
            {
                string? git = CuFindGit();
                if (git == null)
                    return L.T(
                        "⚠️ ملقيناش Git في أماكن التثبيت الرسمية " +
                        "(Program Files). ثبّت Git for Windows الأول، " +
                        "أو لو مثبته في مكان مخصص فالأداة دي مش هتستخدمه " +
                        "لأسباب أمان (مبنبحثش في PATH).",
                        "⚠️ Git was not found in the official install " +
                        "locations (Program Files). Install Git for Windows " +
                        "first; a custom-location install is not used for " +
                        "safety (we never search PATH).");
                string? folder = PickFolder(
                    "اختار مجلد مشروع Git", "Pick the Git project folder");
                if (folder == null) return L.Cancelled;
                // Read-only, hardened invocation: no optional locks (no
                // index writes), fsmonitor/hooks from repo config disabled,
                // and no credential prompts.
                string[] BaseArgs(params string[] rest) =>
                    new[] { "--no-optional-locks", "-c", "core.fsmonitor=false",
                            "-C", folder }.Concat(rest).ToArray();
                var env = new Dictionary<string, string>
                {
                    ["GIT_TERMINAL_PROMPT"] = "0",
                    ["GIT_OPTIONAL_LOCKS"] = "0"
                };
                try
                {
                    var (checkExit, checkOut) = await CuRunExeAsync(git,
                        BaseArgs("rev-parse", "--is-inside-work-tree"), 30,
                        environment: env);
                    if (checkExit != 0
                        || !checkOut.Trim().Equals("true",
                            StringComparison.OrdinalIgnoreCase))
                        return L.T(
                            $"⚠️ المجلد ده مش مستودع Git:\n{folder}\n{checkOut}",
                            $"⚠️ This folder is not a Git repository:\n{folder}\n{checkOut}");
                    var (_, branch) = await CuRunExeAsync(git,
                        BaseArgs("branch", "--show-current"), 30,
                        environment: env);
                    var (statusExit, status) = await CuRunExeAsync(git,
                        BaseArgs("status", "--porcelain=v1", "-b"), 60,
                        environment: env);
                    var (_, lastCommit) = await CuRunExeAsync(git,
                        BaseArgs("log", "-1",
                            "--format=%h %ad %s", "--date=short"), 30,
                        environment: env);
                    if (statusExit != 0)
                        return L.T($"⚠️ git status فشل:\n{status}",
                                   $"⚠️ git status failed:\n{status}");
                    var statusLines = status
                        .Split('\n', StringSplitOptions.RemoveEmptyEntries);
                    var changes = statusLines.Skip(1).ToList();
                    var lines = new List<string>
                    {
                        $"🌿 {folder}",
                        L.T($"الفرع: {(branch.Trim().Length > 0 ? branch.Trim() : "(منفصل عن فرع)")}",
                            $"Branch: {(branch.Trim().Length > 0 ? branch.Trim() : "(detached HEAD)")}"),
                        statusLines.Length > 0 ? statusLines[0] : "",
                        L.T($"آخر commit: {lastCommit.Trim()}",
                            $"Last commit: {lastCommit.Trim()}"),
                        ""
                    };
                    if (changes.Count == 0)
                        lines.Add(L.T("✅ شجرة العمل نظيفة، مفيش تعديلات.",
                                      "✅ Working tree clean, no changes."));
                    else
                    {
                        lines.Add(L.T($"التعديلات ({changes.Count}):",
                                      $"Changes ({changes.Count}):"));
                        lines.AddRange(changes.Take(100));
                        if (changes.Count > 100)
                            lines.Add(L.T(
                                $"… و{changes.Count - 100} تعديل كمان مش معروض.",
                                $"… and {changes.Count - 100} more not shown."));
                    }
                    return Lines(lines);
                }
                catch (Exception ex)
                {
                    return L.T($"⚠️ خطأ أثناء تشغيل Git: {ex.Message}",
                               $"⚠️ Error running Git: {ex.Message}");
                }
            })
    };

    // ---- clipboard history sampling ----
    private void CuClipSample()
    {
        try
        {
            if (!System.Windows.Clipboard.ContainsText()) return;
            string text = System.Windows.Clipboard.GetText();
            if (string.IsNullOrWhiteSpace(text) || text == _cuClipLastSeen)
                return;
            _cuClipLastSeen = text;
            if (text.Length > 2000 || CuLooksSensitive(text))
            {
                _cuClipSkipped++;
                return;
            }
            _cuClipHistory.Add((DateTime.Now, text));
            while (_cuClipHistory.Count > 50) _cuClipHistory.RemoveAt(0);
        }
        catch { /* clipboard busy/locked by another app: skip this tick */ }
    }

    // ---- wallpaper rotation ----
    private static string? CuCurrentWallpaperPath()
    {
        using var key = Registry.CurrentUser.OpenSubKey(
            @"Control Panel\Desktop");
        return key?.GetValue("Wallpaper") as string;
    }

    private static bool CuSetWallpaper(string path,
        (string Style, string Tile)? fit)
    {
        if (fit != null)
        {
            using var key = Registry.CurrentUser.CreateSubKey(
                @"Control Panel\Desktop");
            key.SetValue("WallpaperStyle", fit.Value.Style);
            key.SetValue("TileWallpaper", fit.Value.Tile);
        }
        // SPI_SETDESKWALLPAPER with UPDATEINIFILE | SENDCHANGE.
        return CuSystemParametersInfo(20, 0, path, 0x01 | 0x02);
    }

    private string CuApplyNextWallpaper(
        (string Style, string Tile)? fit = null)
    {
        if (_cuWallpapers.Count == 0)
            return L.T("⚠️ مفيش صور خلفيات محملة.",
                       "⚠️ No wallpaper images loaded.");
        // Skip files deleted since the rotation started.
        for (int tries = 0; tries < _cuWallpapers.Count; tries++)
        {
            string next = _cuWallpapers[_cuWallpaperIndex % _cuWallpapers.Count];
            _cuWallpaperIndex++;
            if (!File.Exists(next)) continue;
            return CuSetWallpaper(next, fit)
                ? L.T($"🖼️ الخلفية دلوقتي: {Path.GetFileName(next)}",
                      $"🖼️ Wallpaper now: {Path.GetFileName(next)}")
                : L.T($"⚠️ مقدرناش نعيّن الخلفية: {Path.GetFileName(next)}",
                      $"⚠️ Could not set wallpaper: {Path.GetFileName(next)}");
        }
        _cuWallpaperTimer?.Stop();
        _cuWallpaperTimer = null;
        return L.T("⚠️ كل صور الخلفيات اختفت من المجلد، وقف التبديل.",
                   "⚠️ All wallpaper images vanished from the folder; rotation stopped.");
    }

    // ---- screen time ----
    private void CuScreenTimeSample()
    {
        DateTime now = DateTime.Now;
        double elapsed = (now - _cuScreenTimeLastSample).TotalSeconds;
        _cuScreenTimeLastSample = now;
        // Credit the previous program, capped so sleep/hibernation gaps
        // are not counted as screen time.
        if (_cuScreenTimeCurrent != null && elapsed > 0)
        {
            double credit = Math.Min(elapsed, 6);
            _cuScreenTime[_cuScreenTimeCurrent] =
                _cuScreenTime.GetValueOrDefault(_cuScreenTimeCurrent)
                + TimeSpan.FromSeconds(credit);
        }
        _cuScreenTimeCurrent = CuIdleSeconds() > 60
            ? L.T("(خامل)", "(idle)")
            : CuForegroundProcessName();
    }

    private string CuScreenTimeReport()
    {
        if (_cuScreenTime.Count == 0)
            return L.T(
                "مفيش بيانات وقت شاشة لسه. ابدأ القياس وسيبه شغال شوية.",
                "No screen-time data yet. Start measuring and let it run a while.");
        var ordered = _cuScreenTime
            .OrderByDescending(kv => kv.Value).ToList();
        double total = ordered.Sum(kv => kv.Value.TotalSeconds);
        var lines = new List<string>
        {
            L.T($"⏱️ وقت الشاشة من {_cuScreenTimeStarted:yyyy-MM-dd HH:mm} " +
                $"إلى {DateTime.Now:HH:mm} (الإجمالي {CuFormatDuration(total)}):",
                $"⏱️ Screen time from {_cuScreenTimeStarted:yyyy-MM-dd HH:mm} " +
                $"to {DateTime.Now:HH:mm} (total {CuFormatDuration(total)}):"),
            ""
        };
        foreach (var (name, span) in ordered)
        {
            double pct = total > 0 ? 100.0 * span.TotalSeconds / total : 0;
            lines.Add($"{name,-28} {CuFormatDuration(span.TotalSeconds),10}  {pct:N1}%");
        }
        lines.Add("");
        lines.Add(L.T(
            "القياس أثناء تشغيل دجن بس، وباسم البرنامج الأمامي فقط.",
            "Measured only while Djn runs, by foreground program name only."));
        return Lines(lines);
    }

    private static string CuFormatDuration(double seconds)
    {
        var span = TimeSpan.FromSeconds(seconds);
        return span.TotalHours >= 1
            ? $"{(int)span.TotalHours}h {span.Minutes:00}m"
            : span.TotalMinutes >= 1
                ? $"{span.Minutes}m {span.Seconds:00}s"
                : $"{span.Seconds}s";
    }

    private static string CuForegroundProcessName()
    {
        try
        {
            IntPtr hwnd = CuGetForegroundWindow();
            if (hwnd == IntPtr.Zero) return "(desktop)";
            CuGetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0) return "(unknown)";
            using var process = Process.GetProcessById((int)pid);
            return process.ProcessName;
        }
        catch { return "(unknown)"; }
    }

    private static uint CuIdleSeconds()
    {
        var info = new CuLastInputInfo
        {
            CbSize = (uint)Marshal.SizeOf<CuLastInputInfo>()
        };
        if (!CuGetLastInputInfo(ref info)) return 0;
        return ((uint)Environment.TickCount - info.DwTime) / 1000;
    }

    // ---- break reminder ----
    private void CuBreakDue(string message)
    {
        if (_cuBreakTimer == null) return;
        _cuBreakTimer.Stop(); // modal below must not re-enter via the timer
        Log(L.T($"🧘 وقت الاستراحة: {message}",
                $"🧘 Break time: {message}"));
        try { System.Media.SystemSounds.Exclamation.Play(); } catch { }
        bool tookBreak = Confirm(
            $"{message}\n\nخدت استراحة فعلًا؟\n" +
            "نعم = التذكير الجاي بعد الفترة الكاملة، لا = تذكير تاني بعد 5 دقائق.",
            $"{message}\n\nDid you actually take a break?\n" +
            "Yes = next reminder after the full interval, " +
            "No = remind again in 5 minutes.");
        int nextMinutes = tookBreak ? _cuBreakMinutes : 5;
        _cuBreakTimer.Interval = TimeSpan.FromMinutes(nextMinutes);
        _cuBreakNextDue = DateTime.Now.AddMinutes(nextMinutes);
        _cuBreakTimer.Start();
    }

    // ---- accent themes ----
    /// <summary>Apply an accent by mutating the shared brushes in place,
    /// so every StaticResource user updates immediately. The parent can
    /// call CuLoadSavedAccentTheme() once at startup.</summary>
    private static bool CuApplyAccentTheme(string accentHex, string darkHex)
    {
        try
        {
            var accent = (MediaColor)System.Windows.Media.ColorConverter
                .ConvertFromString(accentHex);
            var dark = (MediaColor)System.Windows.Media.ColorConverter
                .ConvertFromString(darkHex);
            var resources = System.Windows.Application.Current.Resources;
            if (resources["AccentBrush"] is SolidColorBrush accentBrush
                && !accentBrush.IsFrozen)
                accentBrush.Color = accent;
            else
                resources["AccentBrush"] = new SolidColorBrush(accent);
            if (resources["AccentDarkBrush"] is SolidColorBrush darkBrush
                && !darkBrush.IsFrozen)
                darkBrush.Color = dark;
            else
                resources["AccentDarkBrush"] = new SolidColorBrush(dark);
            if (resources["GoldGradient"] is LinearGradientBrush gradient
                && !gradient.IsFrozen && gradient.GradientStops.Count >= 3)
            {
                gradient.GradientStops[0].Color = CuLighten(accent, 0.45);
                gradient.GradientStops[1].Color = accent;
                gradient.GradientStops[2].Color = dark;
            }
            return true;
        }
        catch { return false; }
    }

    private static void CuLoadSavedAccentTheme()
    {
        try
        {
            string path = Path.Combine(CuSettingsDir, "accent-theme.json");
            if (!File.Exists(path)) return;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            string? accent = doc.RootElement
                .GetProperty("accent").GetString();
            string? dark = doc.RootElement.GetProperty("dark").GetString();
            if (accent != null && dark != null
                && Regex.IsMatch(accent, "^#[0-9A-Fa-f]{6}$")
                && Regex.IsMatch(dark, "^#[0-9A-Fa-f]{6}$"))
                CuApplyAccentTheme(accent, dark);
        }
        catch { /* a broken theme file must never block startup */ }
    }

    private static MediaColor CuLighten(MediaColor color, double amount) =>
        MediaColor.FromRgb(
            (byte)(color.R + (255 - color.R) * amount),
            (byte)(color.G + (255 - color.G) * amount),
            (byte)(color.B + (255 - color.B) * amount));

    private static string CuDarkenHex(string hex, double factor)
    {
        var color = (MediaColor)System.Windows.Media.ColorConverter
            .ConvertFromString(hex);
        return $"#{(byte)(color.R * factor):X2}" +
               $"{(byte)(color.G * factor):X2}" +
               $"{(byte)(color.B * factor):X2}";
    }

    // ---- section shortcuts ----
    private static List<string> CuShortcutSections() => new()
    {
        "dashboard", "favorites", "smart", "cleanup", "performance",
        "files", "network", "security", "system", "software", "utilities"
    };

    private static string CuSectionLabel(string key) => key switch
    {
        "dashboard" => L.T("لوحة المعلومات", "Dashboard"),
        "favorites" => L.T("المفضلة", "Favorites"),
        "smart" => L.T("الصيانة الذكية", "Smart Maintenance"),
        "cleanup" => L.T("التنضيف والتسريع", "Cleanup"),
        "performance" => L.T("الأداء والألعاب", "Performance & Gaming"),
        "files" => L.T("الملفات والنسخ الاحتياطي", "Files & Backup"),
        "network" => L.T("الشبكة", "Network"),
        "security" => L.T("الأمان والخصوصية", "Security & Privacy"),
        "system" => L.T("النظام والتعريفات", "System & Drivers"),
        "software" => L.T("البرامج", "Software"),
        "utilities" => L.T("أدوات مساعدة", "Utilities"),
        _ => key
    };

    private static Dictionary<string, string> CuDefaultShortcuts()
    {
        var sections = CuShortcutSections();
        var map = new Dictionary<string, string>();
        for (int i = 0; i < sections.Count; i++)
            map[sections[i]] = i < 9 ? $"Ctrl+{i + 1}"
                : i == 9 ? "Ctrl+0" : "Ctrl+-";
        return map;
    }

    /// <summary>Current shortcut map (defaults merged with saved edits).
    /// The parent's key handler can match CuTryParseShortcut against
    /// Keyboard.Modifiers and the pressed key, then ShowSection(section).</summary>
    private static Dictionary<string, string> CuLoadSectionShortcuts()
    {
        var map = CuDefaultShortcuts();
        try
        {
            string path = Path.Combine(
                CuSettingsDir, "section-shortcuts.json");
            if (!File.Exists(path)) return map;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            foreach (var property in doc.RootElement.EnumerateObject())
                if (map.ContainsKey(property.Name)
                    && property.Value.GetString() is string combo
                    && CuTryParseShortcut(combo, out _, out _))
                    map[property.Name] = CuNormalizeShortcut(combo);
        }
        catch { /* fall back to defaults on a broken file */ }
        return map;
    }

    private static string CuNormalizeShortcut(string combo) =>
        string.Join("+", combo.Split('+',
                StringSplitOptions.RemoveEmptyEntries
                | StringSplitOptions.TrimEntries)
            .Select(part => part.Length == 1
                ? part.ToUpperInvariant()
                : char.ToUpperInvariant(part[0])
                    + part[1..].ToLowerInvariant()
                      .Replace("ctrl", "Ctrl")));

    private static bool CuTryParseShortcut(string combo,
        out ModifierKeys modifiers, out Key key)
    {
        modifiers = ModifierKeys.None;
        key = Key.None;
        string[] parts = combo.Split('+',
            StringSplitOptions.RemoveEmptyEntries
            | StringSplitOptions.TrimEntries);
        if (parts.Length < 2) return false;
        for (int i = 0; i < parts.Length - 1; i++)
        {
            switch (parts[i].ToLowerInvariant())
            {
                case "ctrl": case "control":
                    modifiers |= ModifierKeys.Control; break;
                case "alt": modifiers |= ModifierKeys.Alt; break;
                case "shift": modifiers |= ModifierKeys.Shift; break;
                case "win": case "windows":
                    modifiers |= ModifierKeys.Windows; break;
                default: return false;
            }
        }
        if (modifiers == ModifierKeys.None) return false;
        string last = parts[^1];
        if (last == "-") { key = Key.OemMinus; return true; }
        if (last.Length == 1 && char.IsDigit(last[0]))
        {
            key = Key.D0 + (last[0] - '0');
            return true;
        }
        if (last.Length == 1 && char.IsLetter(last[0]))
        {
            key = Key.A + (char.ToUpperInvariant(last[0]) - 'A');
            return true;
        }
        return Enum.TryParse(last, ignoreCase: true, out key)
            && key is >= Key.F1 and <= Key.F12;
    }

    // ---- color helpers ----
    private static (double H, double S, double L) CuRgbToHsl(
        int r, int g, int b)
    {
        double rd = r / 255.0, gd = g / 255.0, bd = b / 255.0;
        double max = Math.Max(rd, Math.Max(gd, bd));
        double min = Math.Min(rd, Math.Min(gd, bd));
        double lightness = (max + min) / 2;
        if (Math.Abs(max - min) < 1e-9) return (0, 0, lightness * 100);
        double delta = max - min;
        double saturation = lightness > 0.5
            ? delta / (2 - max - min) : delta / (max + min);
        double hue;
        if (max == rd) hue = (gd - bd) / delta + (gd < bd ? 6 : 0);
        else if (max == gd) hue = (bd - rd) / delta + 2;
        else hue = (rd - gd) / delta + 4;
        return (hue * 60, saturation * 100, lightness * 100);
    }

    private static string CuWindowTitle(IntPtr hwnd)
    {
        int length = CuGetWindowTextLength(hwnd);
        if (length <= 0) return L.T("(نافذة بدون عنوان)", "(untitled window)");
        var sb = new StringBuilder(length + 1);
        CuGetWindowText(hwnd, sb, sb.Capacity);
        return sb.Length > 0 ? sb.ToString()
            : L.T("(نافذة بدون عنوان)", "(untitled window)");
    }

    private static string CuWindowClass(IntPtr hwnd)
    {
        var sb = new StringBuilder(256);
        CuGetClassName(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    private static bool CuSetWindowTopmost(IntPtr hwnd, bool topmost) =>
        CuSetWindowPos(hwnd, new IntPtr(topmost ? -1 : -2),
            0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010); // NOSIZE|NOMOVE|NOACTIVATE

    // ---- display modes ----
    private sealed record CuDisplayMode(
        int Width, int Height, int Frequency, int BitsPerPixel);

    private static CuDisplayMode? CuCurrentDisplayMode()
    {
        var dm = CuNewDevMode();
        if (!CuEnumDisplaySettings(null, -1, ref dm)) return null;
        return new CuDisplayMode(dm.PelsWidth, dm.PelsHeight,
            dm.DisplayFrequency, dm.BitsPerPel);
    }

    private static List<CuDisplayMode> CuListDisplayModes()
    {
        var modes = new HashSet<CuDisplayMode>();
        for (int i = 0; i < 512; i++)
        {
            var dm = CuNewDevMode();
            if (!CuEnumDisplaySettings(null, i, ref dm)) break;
            if (dm.BitsPerPel != 32 || dm.PelsWidth < 640
                || dm.DisplayFrequency < 24)
                continue;
            modes.Add(new CuDisplayMode(dm.PelsWidth, dm.PelsHeight,
                dm.DisplayFrequency, dm.BitsPerPel));
        }
        return modes
            .OrderByDescending(m => m.Width)
            .ThenByDescending(m => m.Height)
            .ThenByDescending(m => m.Frequency)
            .Take(120).ToList();
    }

    private static int CuChangeDisplayMode(CuDisplayMode mode,
        bool testOnly, bool persist = false)
    {
        var dm = CuNewDevMode();
        if (!CuEnumDisplaySettings(null, -1, ref dm)) return -2;
        dm.PelsWidth = mode.Width;
        dm.PelsHeight = mode.Height;
        dm.DisplayFrequency = mode.Frequency;
        dm.BitsPerPel = mode.BitsPerPixel;
        dm.Fields = 0x00080000 | 0x00100000 | 0x00400000 | 0x00040000;
        // DM_PELSWIDTH | DM_PELSHEIGHT | DM_DISPLAYFREQUENCY | DM_BITSPERPEL
        uint flags = testOnly ? 0x00000002u   // CDS_TEST
            : persist ? 0x00000001u           // CDS_UPDATEREGISTRY
            : 0u;                             // temporary, reverts on restart
        return CuChangeDisplaySettings(ref dm, flags);
    }

    private bool CuConfirmKeepDisplayMode(CuDisplayMode mode)
    {
        bool keep = false;
        int secondsLeft = 15;
        var text = new TextBlock
        {
            Foreground = MediaBrushes.White,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12)
        };
        var keepButton = new Button
        {
            Content = L.T("الاحتفاظ بالوضع", "Keep this mode"),
            IsDefault = true, MinWidth = 150, Margin = new Thickness(0, 0, 8, 0)
        };
        var revertButton = new Button
        {
            Content = L.T("الرجوع فورًا", "Revert now"),
            IsCancel = true, MinWidth = 120
        };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        buttons.Children.Add(keepButton);
        buttons.Children.Add(revertButton);
        var stack = new StackPanel { Margin = new Thickness(16), MinWidth = 380 };
        stack.Children.Add(text);
        stack.Children.Add(buttons);
        var dialog = new Window
        {
            Title = L.T("تأكيد وضع الشاشة", "Confirm display mode"),
            Content = stack,
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            Topmost = true,
            Background = new SolidColorBrush(MediaColor.FromRgb(0x18, 0x18, 0x2A)),
            FlowDirection = FlowDirection
        };
        void Refresh() => text.Text = L.T(
            $"الشاشة دلوقتي {mode.Width}x{mode.Height} @ {mode.Frequency}Hz. " +
            $"لو الصورة تمام دوس «الاحتفاظ». الرجوع التلقائي بعد {secondsLeft} ثانية.",
            $"Display is now {mode.Width}x{mode.Height} @ {mode.Frequency}Hz. " +
            $"If it looks right, click Keep. Auto-revert in {secondsLeft}s.");
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            secondsLeft--;
            if (secondsLeft <= 0) dialog.DialogResult = false;
            else Refresh();
        };
        keepButton.Click += (_, _) => { keep = true; dialog.DialogResult = true; };
        dialog.Loaded += (_, _) => { Refresh(); timer.Start(); };
        dialog.Closed += (_, _) => timer.Stop();
        dialog.ShowDialog();
        return keep;
    }

    // ---- CPU workload ----
    private static (long Ops, long Checksum) CuCpuWorkload(TimeSpan duration)
    {
        long ops = 0;
        ulong state = 0x9E3779B97F4A7C15UL;
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < duration)
        {
            // One block = 1M xorshift/multiply iterations.
            for (int i = 0; i < 1_000_000; i++)
            {
                state ^= state << 13;
                state ^= state >> 7;
                state ^= state << 17;
                state *= 0x2545F4914F6CDD1DUL;
            }
            ops += 1_000_000;
        }
        return (ops, (long)state);
    }

    // ---- official-path discovery for WSL / Git ----
    private static string? CuFindWsl()
    {
        string path = Path.Combine(Environment.SystemDirectory, "wsl.exe");
        return File.Exists(path) ? path : null;
    }

    private static string? CuFindGit()
    {
        // Official Git for Windows installer locations only (admin-writable
        // Program Files). No PATH search, no user-writable folders.
        string[] roots =
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
        };
        foreach (string root in roots)
        {
            if (string.IsNullOrEmpty(root)) continue;
            foreach (string relative in new[]
                     { @"Git\cmd\git.exe", @"Git\bin\git.exe" })
            {
                string candidate = Path.Combine(root, relative);
                if (File.Exists(candidate)) return candidate;
            }
        }
        return null;
    }

    // ---- GIF capture + writer (256-color 3-3-2 palette, LZW) ----
    private static (byte[] Indices, int Width, int Height) CuCaptureQuantized(
        Rectangle bounds, int maxWidth)
    {
        using var shot = new Bitmap(bounds.Width, bounds.Height,
            System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(shot))
            graphics.CopyFromScreen(bounds.X, bounds.Y, 0, 0, bounds.Size);
        int outW = Math.Min(maxWidth, bounds.Width);
        int outH = Math.Max(1,
            (int)Math.Round(bounds.Height * (double)outW / bounds.Width));
        using var scaled = new Bitmap(outW, outH, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(scaled))
        {
            graphics.InterpolationMode =
                System.Drawing.Drawing2D.InterpolationMode.Bilinear;
            graphics.DrawImage(shot, 0, 0, outW, outH);
        }
        var indices = new byte[outW * outH];
        var data = scaled.LockBits(
            new Rectangle(0, 0, outW, outH),
            ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            var row = new byte[Math.Abs(data.Stride)];
            for (int y = 0; y < outH; y++)
            {
                Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, row.Length);
                for (int x = 0; x < outW; x++)
                {
                    int b = row[x * 4], g = row[x * 4 + 1], r = row[x * 4 + 2];
                    indices[y * outW + x] =
                        (byte)(((r >> 5) << 5) | ((g >> 5) << 2) | (b >> 6));
                }
            }
        }
        finally { scaled.UnlockBits(data); }
        return (indices, outW, outH);
    }

    private static void CuWriteAnimatedGif(Stream stream,
        List<byte[]> frames, int width, int height, int delayCs)
    {
        void WriteBytes(params byte[] bytes) => stream.Write(bytes, 0, bytes.Length);
        void WriteShort(int value) =>
            WriteBytes((byte)(value & 0xFF), (byte)((value >> 8) & 0xFF));
        WriteBytes(Encoding.ASCII.GetBytes("GIF89a"));
        WriteShort(width);
        WriteShort(height);
        WriteBytes(0xF7, 0, 0); // 256-color global palette follows
        for (int i = 0; i < 256; i++)
            WriteBytes(
                (byte)(((i >> 5) & 7) * 255 / 7),
                (byte)(((i >> 2) & 7) * 255 / 7),
                (byte)((i & 3) * 255 / 3));
        // NETSCAPE2.0 looping extension (loop forever).
        WriteBytes(0x21, 0xFF, 11);
        WriteBytes(Encoding.ASCII.GetBytes("NETSCAPE2.0"));
        WriteBytes(3, 1, 0, 0, 0);
        foreach (byte[] frame in frames)
        {
            WriteBytes(0x21, 0xF9, 4, 0); // graphic control extension
            WriteShort(delayCs);
            WriteBytes(0, 0);
            WriteBytes(0x2C); // image descriptor
            WriteShort(0); WriteShort(0); WriteShort(width); WriteShort(height);
            WriteBytes(0);
            WriteBytes(8); // LZW minimum code size
            CuWriteLzw(stream, frame);
            WriteBytes(0); // block terminator
        }
        WriteBytes(0x3B); // trailer
    }

    private static void CuWriteLzw(Stream stream, byte[] indices)
    {
        const int clearCode = 256, endCode = 257;
        var dictionary = new Dictionary<int, int>();
        int nextCode = 258, codeSize = 9;
        int bitBuffer = 0, bitCount = 0;
        var block = new List<byte>(255);
        void FlushBlock()
        {
            if (block.Count == 0) return;
            stream.WriteByte((byte)block.Count);
            stream.Write(block.ToArray(), 0, block.Count);
            block.Clear();
        }
        void Emit(int code)
        {
            bitBuffer |= code << bitCount;
            bitCount += codeSize;
            while (bitCount >= 8)
            {
                block.Add((byte)(bitBuffer & 0xFF));
                bitBuffer >>= 8;
                bitCount -= 8;
                if (block.Count == 255) FlushBlock();
            }
        }
        Emit(clearCode);
        int prefix = indices[0];
        for (int i = 1; i < indices.Length; i++)
        {
            int pixel = indices[i];
            int key = (prefix << 8) | pixel;
            if (dictionary.TryGetValue(key, out int existing))
            {
                prefix = existing;
                continue;
            }
            Emit(prefix);
            if (nextCode < 4096)
            {
                dictionary[key] = nextCode++;
                if (nextCode > (1 << codeSize) && codeSize < 12)
                    codeSize++;
            }
            else
            {
                Emit(clearCode);
                dictionary.Clear();
                nextCode = 258;
                codeSize = 9;
            }
            prefix = pixel;
        }
        Emit(prefix);
        Emit(endCode);
        if (bitCount > 0) block.Add((byte)(bitBuffer & 0xFF));
        FlushBlock();
    }

    // ---- native interop (Cu-prefixed to avoid partial-class clashes) ----
    [StructLayout(LayoutKind.Sequential)]
    private struct CuPoint { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct CuLastInputInfo { public uint CbSize; public uint DwTime; }

    [DllImport("user32.dll", EntryPoint = "GetCursorPos")]
    private static extern bool CuGetCursorPos(out CuPoint point);

    [DllImport("user32.dll", EntryPoint = "GetDC")]
    private static extern IntPtr CuGetDC(IntPtr hwnd);

    [DllImport("user32.dll", EntryPoint = "ReleaseDC")]
    private static extern int CuReleaseDC(IntPtr hwnd, IntPtr dc);

    [DllImport("gdi32.dll", EntryPoint = "GetPixel")]
    private static extern uint CuGetPixel(IntPtr dc, int x, int y);

    [DllImport("user32.dll", EntryPoint = "GetForegroundWindow")]
    private static extern IntPtr CuGetForegroundWindow();

    [DllImport("user32.dll", EntryPoint = "IsWindow")]
    private static extern bool CuIsWindow(IntPtr hwnd);

    [DllImport("user32.dll", EntryPoint = "SetWindowPos")]
    private static extern bool CuSetWindowPos(IntPtr hwnd, IntPtr insertAfter,
        int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetWindowTextLengthW",
        CharSet = CharSet.Unicode)]
    private static extern int CuGetWindowTextLength(IntPtr hwnd);

    [DllImport("user32.dll", EntryPoint = "GetWindowTextW",
        CharSet = CharSet.Unicode)]
    private static extern int CuGetWindowText(IntPtr hwnd,
        StringBuilder text, int maxCount);

    [DllImport("user32.dll", EntryPoint = "GetClassNameW",
        CharSet = CharSet.Unicode)]
    private static extern int CuGetClassName(IntPtr hwnd,
        StringBuilder className, int maxCount);

    [DllImport("user32.dll", EntryPoint = "GetWindowThreadProcessId")]
    private static extern uint CuGetWindowThreadProcessId(
        IntPtr hwnd, out uint processId);

    [DllImport("user32.dll", EntryPoint = "GetLastInputInfo")]
    private static extern bool CuGetLastInputInfo(ref CuLastInputInfo info);

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW",
        CharSet = CharSet.Unicode)]
    private static extern bool CuSystemParametersInfo(uint action, uint param,
        string value, uint flags);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct CuDevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
        public short SpecVersion;
        public short DriverVersion;
        public short Size;
        public short DriverExtra;
        public int Fields;
        public int PositionX;
        public int PositionY;
        public int DisplayOrientation;
        public int DisplayFixedOutput;
        public short Color;
        public short Duplex;
        public short YResolution;
        public short TTOption;
        public short Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string FormName;
        public short LogPixels;
        public int BitsPerPel;
        public int PelsWidth;
        public int PelsHeight;
        public int DisplayFlags;
        public int DisplayFrequency;
        public int ICMMethod;
        public int ICMIntent;
        public int MediaType;
        public int DitherType;
        public int Reserved1;
        public int Reserved2;
        public int PanningWidth;
        public int PanningHeight;
    }

    private static CuDevMode CuNewDevMode() => new()
    {
        DeviceName = "",
        FormName = "",
        Size = (short)Marshal.SizeOf<CuDevMode>()
    };

    [DllImport("user32.dll", EntryPoint = "EnumDisplaySettingsW",
        CharSet = CharSet.Unicode)]
    private static extern bool CuEnumDisplaySettings(string? deviceName,
        int modeNum, ref CuDevMode devMode);

    [DllImport("user32.dll", EntryPoint = "ChangeDisplaySettingsW",
        CharSet = CharSet.Unicode)]
    private static extern int CuChangeDisplaySettings(
        ref CuDevMode devMode, uint flags);
}
