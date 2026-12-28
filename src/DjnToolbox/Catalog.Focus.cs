using System.Windows;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using DjnToolbox.Services;
using Microsoft.Win32;

namespace DjnToolbox;

/// quick alarms and notes.</summary>
public partial class MainWindow
{
    private List<ToolItem> FocusAndHealthTools() => new()
    {
        Tool("🎯 وضع التركيز", "🎯 Focus mode",
            "كتم الإشعارات وإخفاء أيقونات سطح المكتب بضغطة، واسترجاع بضغطة",
            "Mute notifications and hide desktop icons; toggle back anytime",
            async () =>
            {
                const string toastKey =
                    @"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings";
                const string explorerKey =
                    @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
                using var toast = Registry.CurrentUser.CreateSubKey(toastKey);
                using var explorer = Registry.CurrentUser.CreateSubKey(explorerKey);
                bool focusOn = Convert.ToInt32(toast.GetValue("ToastEnabled", 1)) == 0;
                if (focusOn)
                {
                    toast.SetValue("ToastEnabled", 1, RegistryValueKind.DWord);
                    explorer.SetValue("HideIcons", 0, RegistryValueKind.DWord);
                }
                else
                {
                    toast.SetValue("ToastEnabled", 0, RegistryValueKind.DWord);
                    explorer.SetValue("HideIcons", 1, RegistryValueKind.DWord);
                }
                await RefreshDesktopAsync();
                return focusOn
                    ? L.T("✅ وضع التركيز اتقفل: الإشعارات والأيقونات رجعوا.",
                          "✅ Focus mode off: notifications and icons are back.")
                    : L.T("🎯 وضع التركيز شغال: الإشعارات مكتومة وأيقونات سطح المكتب مخفية. دوس تاني للإلغاء.",
                          "🎯 Focus mode on: notifications muted, desktop icons hidden. Tap again to undo.");
            }),

        Tool("🩺 تقرير صحة شامل بتوصيات", "🩺 Full health report",
            "درجة صحة الجهاز وايه يتصلح الأول بالترتيب",
            "Device health score and what to fix first, in order",
            async () =>
            {
                Log(L.Working);
                return await Task.Run(() =>
                {
                    var lines = new List<string>();
                    var tips = new List<string>();
                    int score = 100;

                    var sys = new DriveInfo(
                        Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\");
                    double freePct = 100.0 * sys.AvailableFreeSpace / sys.TotalSize;
                    lines.Add(L.T($"💾 قرص النظام: فاضي {freePct:N0}%",
                                  $"💾 System drive: {freePct:N0}% free"));
                    if (freePct < 10) { score -= 25; tips.Add(L.T(
                        "القرص شبه مليان: شغّل الصيانة الشاملة وامسح الملفات القديمة الكبيرة.",
                        "Disk nearly full: run full maintenance and clear old large files.")); }
                    else if (freePct < 20) { score -= 10; tips.Add(L.T(
                        "مساحة القرص بتقل: راجع أكبر الملفات والبرامج.",
                        "Disk space getting low: review largest files and apps.")); }

                    var (ramUsedPct, _, _) = SystemInfo.RamUsage();
                    lines.Add(L.T($"🧠 الرام: مستخدم {ramUsedPct:N0}%",
                                  $"🧠 RAM: {ramUsedPct:N0}% used"));
                    if (ramUsedPct > 85) { score -= 15; tips.Add(L.T(
                        "الرام مضغوطة: اقفل البرامج اللي مش محتاجها وراجع بدء التشغيل.",
                        "RAM under pressure: close unneeded apps and review startup.")); }

                    long tempBytes = 0;
                    try
                    {
                        tempBytes = Directory.EnumerateFiles(Path.GetTempPath(), "*",
                            SearchOption.AllDirectories)
                            .Take(5000).Sum(f => { try { return new FileInfo(f).Length; }
                                                   catch { return 0L; } });
                    }
                    catch { }
                    lines.Add(L.T($"🧹 ملفات مؤقتة: {SystemInfo.FormatBytes(tempBytes)}",
                                  $"🧹 Temp files: {SystemInfo.FormatBytes(tempBytes)}"));
                    if (tempBytes > 2L * 1024 * 1024 * 1024) { score -= 10; tips.Add(L.T(
                        "ملفات مؤقتة كتير: الصيانة الشاملة هتنضفها.",
                        "Lots of temp files: full maintenance will clear them.")); }

                    var uptime = TimeSpan.FromMilliseconds(Environment.TickCount64);
                    lines.Add(L.T($"⏱️ شغال من: {uptime.Days} يوم و{uptime.Hours} ساعة",
                                  $"⏱️ Uptime: {uptime.Days}d {uptime.Hours}h"));
                    if (uptime.TotalDays > 7) { score -= 5; tips.Add(L.T(
                        "الجهاز شغال من أكتر من أسبوع: إعادة تشغيل هتريحه.",
                        "Running over a week: a restart will help.")); }

                    string pending = InternalTools.PendingReboot();
                    bool needsReboot = pending.Contains("⚠️");
                    if (needsReboot) { score -= 5; tips.Add(L.T(
                        "فيه إعادة تشغيل معلقة من تحديثات أو تثبيتات.",
                        "A reboot is pending from updates or installs.")); }

                    var battery = InternalTools.BatterySnapshot();
                    if (battery?.Health is double health)
                    {
                        lines.Add(L.T($"🔋 صحة البطارية: {health:N0}%",
                                      $"🔋 Battery health: {health:N0}%"));
                        if (health < 70) { score -= 10; tips.Add(L.T(
                            "صحة البطارية ضعيفة: فكر في تغييرها لو الشحن بيخلص بسرعة.",
                            "Battery health is weak: consider replacing it if charge drains fast.")); }
                    }

                    score = Math.Max(0, score);
                    var report = new List<string>
                    {
                        L.T($"🩺 درجة صحة الجهاز: {score}/100",
                            $"🩺 Device health score: {score}/100"),
                        ""
                    };
                    report.AddRange(lines);
                    report.Add("");
                    report.Add(tips.Count == 0
                        ? L.T("✅ مفيش مشاكل واضحة. جهازك في حالة كويسة 🎉",
                              "✅ No clear problems. Your device is in good shape 🎉")
                        : L.T("📌 التوصيات بالترتيب:", "📌 Recommendations, in order:"));
                    for (int i = 0; i < tips.Count; i++)
                        report.Add($"{i + 1}. {tips[i]}");
                    return string.Join("\n", report);
                });
            }),
    };

    private List<ToolItem> UtilitiesFocusTools() => new()
    {
        Tool("⏰ منبه سريع", "⏰ Quick alarm",
            "تنبيه بعد عدد دقائق تختاره",
            "Get reminded after the minutes you choose",
            () =>
            {
                string? minutesText = AskText(
                    "بعد كام دقيقة؟", "In how many minutes?", "25");
                if (minutesText == null) return Task.FromResult<string?>(null);
                if (!int.TryParse(minutesText.Trim(), out int minutes)
                    || minutes < 1 || minutes > 24 * 60)
                    return Task.FromResult<string?>(L.T(
                        "⚠️ اكتب رقم دقائق صحيح من 1 لـ1440.",
                        "⚠️ Enter a valid number of minutes, 1 to 1440."));
                string? message = AskText(
                    "رسالة المنبه (اختياري)", "Alarm message (optional)", "");
                if (message == null) return Task.FromResult<string?>(null);
                string text = string.IsNullOrWhiteSpace(message)
                    ? L.T("⏰ المنبه رن!", "⏰ Alarm!") : message;
                _ = Task.Run(async () =>
                {
                    await Task.Delay(TimeSpan.FromMinutes(minutes));
                    Dispatcher.Invoke(() =>
                    {
                        try { Console.Beep(880, 400); } catch { }
                        Log(text);
                        MessageBox.Show(text, "Djn ⏰",
                            MessageBoxButton.OK, MessageBoxImage.Information);
                    });
                });
                return Task.FromResult<string?>(L.T(
                    $"✅ المنبه هيضرب بعد {minutes} دقيقة. خلي الأداة مفتوحة.",
                    $"✅ Alarm set for {minutes} minutes. Keep Djn open."));
            }),

        Tool("📝 ملاحظة سريعة", "📝 Quick note",
            "حفظ ملاحظة بالتاريخ في ملف على سطح المكتب",
            "Save a timestamped note to a file on the desktop",
            async () =>
            {
                string? note = AskText("اكتب ملاحظتك", "Write your note", "");
                if (string.IsNullOrWhiteSpace(note)) return null;
                string path = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                    "Djn-notes.txt");
                await File.AppendAllTextAsync(path,
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm}] {note.Trim()}\n");
                return L.T($"✅ اتحفظت في {path}", $"✅ Saved to {path}");
            }),

        Tool("📖 عرض ملاحظاتي", "📖 View my notes",
            "قراءة ملف الملاحظات السريعة",
            "Read the quick-notes file",
            async () =>
            {
                string path = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                    "Djn-notes.txt");
                if (!File.Exists(path))
                    return L.T("لسه مفيش ملاحظات. استخدم «ملاحظة سريعة» الأول.",
                               "No notes yet. Use Quick note first.");
                string text = await File.ReadAllTextAsync(path);
                return string.IsNullOrWhiteSpace(text)
                    ? L.T("ملف الملاحظات فاضي.", "The notes file is empty.")
                    : text;
            }),
    };

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags,
        IntPtr item1, IntPtr item2);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg,
        IntPtr wParam, string lParam, uint flags, uint timeout,
        out IntPtr result);

    private static async Task RefreshDesktopAsync()
    {
        await Task.Run(() =>
        {
            try
            {
                // SHCNE_ASSOCCHANGED + WM_SETTINGCHANGE ask Explorer to
                // repaint desktop icons without restarting it.
                SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
                SendMessageTimeout(new IntPtr(0xffff), 0x001A, IntPtr.Zero,
                    "ShellState", 0x0002, 1000, out _);
            }
            catch { }
        });
        await Task.Delay(50);
    }
}
