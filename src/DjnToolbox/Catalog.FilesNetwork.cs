using System.IO;
using System.IO.Compression;
using System.Management;
using System.Windows.Media.Imaging;
using DjnToolbox.Services;

namespace DjnToolbox;

public partial class MainWindow
{
    private List<ToolItem> FileToolsList() => new()
    {
        Tool("🗂️ تنظيم مجلد حسب النوع", "🗂️ Organize folder by type",
            "صور وفيديو ومستندات في مجلدات فرعية، بمعاينة الأول",
            "Images, videos, documents into subfolders, preview first",
            async () =>
            {
                string? folder = PickFolder("اختار المجلد اللي عاوز تنظمه", "Pick the folder to organize");
                if (folder == null) return null;
                var plan = await Task.Run(() => FileTools.OrganizePlan(folder));
                int total = plan.Values.Sum(l => l.Count);
                if (total == 0) return L.T("المجلد فاضي.", "Folder is empty.");
                string summary = Lines(plan.Select(p => $"{p.Key}: {p.Value.Count}"));
                if (!Confirm($"هيتنقل {total} ملف:\n{summary}\n\nنكمل؟",
                             $"Move {total} files?\n{summary}"))
                    return L.Cancelled;
                int moved = await Task.Run(() => FileTools.ExecuteOrganize(folder, plan));
                return L.T($"✅ اتنظم {moved} ملف. للتراجع: أداة التراجع عن آخر تنظيم.",
                           $"✅ Organized {moved} files. To undo: the undo last organize tool.");
            }),

        Tool("🐘 أكبر 50 ملف في مجلد", "🐘 Largest 50 files",
            "اعرف إيه واكل المساحة", "Find what eats your space",
            async () =>
            {
                string? folder = PickFolder("اختار المجلد", "Pick a folder");
                if (folder == null) return null;
                Log(L.Working);
                var files = await Task.Run(() => FileTools.LargestFiles(folder, 50));
                return Lines(files.Select(f => $"{SystemInfo.FormatBytes(f.Length),12}   {f.FullName}"));
            }),

        Tool("📊 أكبر المجلدات الفرعية", "📊 Largest subfolders",
            "تحليل حجم كل مجلد فرعي", "Size of each subfolder",
            async () =>
            {
                string? folder = PickFolder("اختار المجلد", "Pick a folder");
                if (folder == null) return null;
                Log(L.Working);
                return await Task.Run(() =>
                {
                    var sizes = Directory.EnumerateDirectories(folder)
                        .Select(d => (Path: d, Size: CleanupTools.FolderSize(d)))
                        .OrderByDescending(x => x.Size)
                        .Take(30);
                    return Lines(sizes.Select(x => $"{SystemInfo.FormatBytes(x.Size),12}   {x.Path}"));
                });
            }),

        Tool("👯 البحث عن ملفات مكررة", "👯 Find duplicate files",
            "تقرير بالبصمة — مفيش حذف تلقائي", "Hash-based report — no automatic deletion",
            async () =>
            {
                string? folder = PickFolder("اختار المجلد", "Pick a folder");
                if (folder == null) return null;
                Log(L.Working);
                var groups = await Task.Run(() => FileTools.FindDuplicates(folder));
                if (groups.Count == 0)
                    return L.T("مفيش ملفات مكررة 🎉", "No duplicates found 🎉");
                var lines = new List<string>();
                long wasted = 0;
                foreach (var group in groups)
                {
                    wasted += group[0].Length * (group.Count - 1);
                    lines.Add($"--- {SystemInfo.FormatBytes(group[0].Length)} x{group.Count} ---");
                    lines.AddRange(group.Select(f => "    " + f.FullName));
                }
                lines.Add("");
                lines.Add(L.T($"مساحة مهدرة تقريباً: {SystemInfo.FormatBytes(wasted)}",
                              $"Approximately wasted: {SystemInfo.FormatBytes(wasted)}"));
                return Lines(lines);
            }),

        Tool("💾 نسخة احتياطية مضغوطة ZIP", "💾 Backup folder to ZIP",
            "ضغط مجلد كامل في ملف واحد", "Compress a whole folder into one file",
            async () =>
            {
                string? folder = PickFolder("المجلد اللي عاوز تنسخه", "Folder to back up");
                if (folder == null) return null;
                string? dest = PickFolder("مكان حفظ النسخة", "Where to save the backup");
                if (dest == null) return null;
                Log(L.Working);
                string zip = await Task.Run(() => FileTools.BackupFolderToZip(folder, dest));
                return L.T($"✅ تمت النسخة: {zip} ({SystemInfo.FormatBytes(new FileInfo(zip).Length)})",
                           $"✅ Backup done: {zip} ({SystemInfo.FormatBytes(new FileInfo(zip).Length)})");
            }),

        Tool("📦 فك ضغط ملف ZIP", "📦 Extract ZIP file",
            "استخراج أرشيف لمجلد تختاره", "Extract an archive to a folder you pick",
            async () =>
            {
                string? zip = PickFile("اختار ملف ZIP", "Pick a ZIP file", "ZIP archives|*.zip");
                if (zip == null) return null;
                string? dest = PickFolder("مكان الاستخراج", "Extraction folder");
                if (dest == null) return null;
                Log(L.Working);
                await Task.Run(() => FileTools.ExtractZipManaged(zip, dest));
                return L.T($"✅ اتفك الضغط في {dest}", $"✅ Extracted to {dest}");
            }),

        Tool("📂 مجلدات فاضية", "📂 Empty folders",
            "تقرير مع خيار حذفها", "Report with optional deletion",
            async () =>
            {
                string? folder = PickFolder("اختار المجلد", "Pick a folder");
                if (folder == null) return null;
                var empty = await Task.Run(() => FileTools.EmptyFolders(folder));
                if (empty.Count == 0) return L.T("مفيش مجلدات فاضية 🎉", "No empty folders 🎉");
                SetOutput(Lines(empty));
                if (!Confirm($"حذف {empty.Count} مجلد فاضي؟", $"Delete {empty.Count} empty folders?"))
                    return null;
                await Task.Run(() =>
                {
                    foreach (string dir in empty)
                        try { Directory.Delete(dir); } catch { /* not empty anymore */ }
                });
                return L.T("✅ اتحذفت المجلدات الفاضية.", "✅ Empty folders deleted.");
            }),

        Tool("🔎 بحث سريع عن ملف بالاسم", "🔎 Quick file search by name",
            "جزء من الاسم يكفي", "Part of the name is enough",
            async () =>
            {
                string? folder = PickFolder("مكان البحث", "Where to search");
                if (folder == null) return null;
                string? term = AskText("اكتب جزء من اسم الملف:", "Type part of the file name:");
                if (string.IsNullOrWhiteSpace(term)) return null;
                Log(L.Working);
                var found = await Task.Run(() => FileTools.SearchByName(folder, term));
                return found.Count == 0
                    ? L.T($"ملقيناش حاجة باسم '{term}'", $"Nothing found matching '{term}'")
                    : Lines(found);
            }),

        Tool("✏️ إعادة تسمية جماعية", "✏️ Batch rename",
            "ترقيم ملفات مجلد ببادئة واحدة", "Number files in a folder with one prefix",
            async () =>
            {
                string? folder = PickFolder("اختار المجلد", "Pick a folder");
                if (folder == null) return null;
                string? prefix = AskText("البادئة (مثال: photo):", "Prefix (e.g. photo):", "file");
                if (string.IsNullOrWhiteSpace(prefix)) return null;
                var renamePlan = await Task.Run(
                    () => FileTools.BatchRenamePlan(folder, prefix));
                if (renamePlan.Count == 0)
                    return L.T("مفيش ملفات تتسمى.", "No files to rename.");
                string preview = Lines(renamePlan.Take(15).Select(m =>
                    $"{Path.GetFileName(m.From)}  ←  {Path.GetFileName(m.To)}"));
                if (renamePlan.Count > 15)
                    preview += L.T($"\n... و{renamePlan.Count - 15} ملف كمان",
                                   $"\n... and {renamePlan.Count - 15} more");
                if (!Confirm($"إعادة تسمية {renamePlan.Count} ملف؟\n\n{preview}",
                             $"Rename {renamePlan.Count} files?\n\n{preview}"))
                    return L.Cancelled;
                int renamed = await Task.Run(() => FileTools.BatchRename(folder, prefix));
                return L.T($"✅ اتسمى {renamed} ملف. للتراجع: أداة التراجع عن آخر تنظيم.",
                           $"✅ Renamed {renamed} files. To undo: the undo last organize tool.");
            }),

        Tool("↩️ التراجع عن آخر تنظيم أو تسمية", "↩️ Undo last organize or rename",
            "يرجع الملفات لأماكنها وأسمائها قبل آخر عملية",
            "Put files back where they were before the last operation",
            async () =>
            {
                if (!Confirm("التراجع عن آخر تنظيم أو إعادة تسمية؟",
                             "Undo the last organize or batch rename?"))
                    return L.Cancelled;
                var (restored, skipped) = await Task.Run(FileTools.UndoLastMoves);
                if (restored == 0 && skipped == 0)
                    return L.T("مفيش عملية سابقة للتراجع عنها.",
                               "Nothing to undo.");
                return L.T($"✅ رجع {restored} ملف" +
                               (skipped > 0 ? $"، واتخطى {skipped} (اتنقل أو اتحذف بعدها)." : "."),
                           $"✅ Restored {restored} file(s)" +
                               (skipped > 0 ? $", skipped {skipped} (moved or deleted since)." : "."));
            }),

        Tool("🔑 بصمة ملف SHA-256", "🔑 File SHA-256 hash",
            "التحقق من سلامة أي ملف ونسخ البصمة", "Verify any file's integrity, copy the hash",
            async () =>
            {
                string? file = PickFile("اختار الملف", "Pick a file");
                if (file == null) return null;
                string hash = await Task.Run(() => FileTools.Sha256File(file));
                System.Windows.Clipboard.SetText(hash);
                return $"SHA-256\n{hash}\n\n{L.T("(اتنسخت في الحافظة)", "(copied to clipboard)")}\n{file}";
            }),

        Tool("🖼️ تصغير وضغط صورة", "🖼️ Resize & compress image",
            "نسخة أصغر بصيغة JPG", "Smaller JPG copy",
            async () =>
            {
                string? file = PickFile("اختار الصورة", "Pick an image",
                    "Images|*.jpg;*.jpeg;*.png;*.bmp;*.webp");
                if (file == null) return null;
                string? widthText = AskText("العرض الجديد بالبكسل:", "New width in pixels:", "1280");
                if (!int.TryParse(widthText, out int width) || width < 16 || width > 20000)
                    return L.T("⚠️ عرض غير صالح.", "⚠️ Invalid width.");
                string dest = Path.Combine(Path.GetDirectoryName(file)!,
                    Path.GetFileNameWithoutExtension(file) + $"-{width}px.jpg");
                await Task.Run(() =>
                {
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.UriSource = new Uri(file);
                    bitmap.DecodePixelWidth = width;
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.EndInit();
                    bitmap.Freeze();
                    var encoder = new JpegBitmapEncoder { QualityLevel = 85 };
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var stream = File.Create(dest);
                    encoder.Save(stream);
                });
                return L.T($"✅ اتحفظت: {dest} ({SystemInfo.FormatBytes(new FileInfo(dest).Length)})",
                           $"✅ Saved: {dest} ({SystemInfo.FormatBytes(new FileInfo(dest).Length)})");
            }),

        Tool("🧨 حذف آمن لملف", "🧨 Secure-delete a file",
            "كتابة عشوائية فوقه مرة واحدة وبعدين حذفه",
            "Overwrites the file once with random data, then deletes it",
            async () =>
            {
                string? file = PickFile("اختار الملف للحذف الآمن", "Pick the file to secure-delete");
                if (file == null) return null;
                if (!Confirm($"حذف آمن؟\n{file}\n\nهنكتب بيانات عشوائية فوق الملف مرة واحدة وبعدين نحذفه. على أقراص SSD، أو لو فيه نسخ ظل (Shadow Copies) أو نسخة سحابية (OneDrive وغيره)، ممكن تفضل نسخ بره سيطرتنا.",
                             $"Secure-delete?\n{file}\n\nThe file is overwritten once with random data, then deleted. On SSDs, or with shadow copies or a cloud copy (OneDrive and similar), other copies may still exist outside our control."))
                    return L.Cancelled;
                await Task.Run(() => FileTools.SecureDelete(file));
                return L.T("✅ اتكتب فوقه واتحذف.", "✅ Overwritten and deleted.");
            })
    };

    private List<ToolItem> NetworkToolsList() => new()
    {
        Tool("🌐 معلومات الشبكة وIP", "🌐 Network & IP info",
            "الكروت والعناوين والبوابة وDNS", "Adapters, addresses, gateway, DNS",
            async () =>
            {
                var lines = await Task.Run(() => NetworkTools.AdapterInfo());
                try { lines.Add($"Public IP: {await NetworkTools.PublicIpAsync()}"); }
                catch { lines.Add(L.T("IP العام: تعذر جلبه (مفيش نت؟)", "Public IP: unavailable (offline?)")); }
                return Lines(lines);
            }),

        Tool("🏓 اختبار Ping", "🏓 Ping test",
            "سرعة الاستجابة لخوادم معروفة", "Response time to known servers",
            async () =>
            {
                Log(L.Working);
                var results = new List<string>();
                foreach (string host in new[] { "8.8.8.8", "1.1.1.1", "google.com" })
                    results.Add(await NetworkTools.PingSummaryAsync(host));
                return Lines(results);
            }),

        Tool("🎯 Ping لعنوان تختاره", "🎯 Ping a custom host",
            "أي موقع أو IP", "Any site or IP",
            async () =>
            {
                string? host = AskText("الموقع أو الـIP:", "Host or IP:", "google.com");
                if (host == null) return null;
                if (!NetworkTools.IsValidHost(host))
                    return L.T("⚠️ عنوان غير صالح.", "⚠️ Invalid host.");
                return await NetworkTools.PingSummaryAsync(host);
            }),

        Tool("🛤️ تتبع المسار Traceroute", "🛤️ Traceroute",
            "الطريق اللي البيانات بتمشيه", "The path your data takes",
            async () =>
            {
                string? host = AskText("الموقع أو الـIP:", "Host or IP:", "8.8.8.8");
                if (host == null) return null;
                if (!NetworkTools.IsValidHost(host))
                    return L.T("⚠️ عنوان غير صالح.", "⚠️ Invalid host.");
                Log(L.Working);
                return await InternalTools.TracerouteAsync(host);
            }),

        Tool("🚀 اختبار سرعة التحميل", "🚀 Download speed test",
            "قياس فعلي بتنزيل 10 ميجا", "Real measurement with a 10 MB download",
            async () =>
            {
                Log(L.Working);
                string speed = await NetworkTools.DownloadSpeedAsync();
                return L.T($"سرعة التحميل: {speed}", $"Download speed: {speed}");
            }),

        Tool("🔌 المنافذ المفتوحة", "🔌 Listening ports",
            "منافذ TCP اللي بتستمع لاتصالات", "TCP ports listening for connections",
            () => Heavy(() => Lines(NetworkTools.ListeningPorts()))),

        Tool("📶 حالة الواي فاي", "📶 Wi-Fi status",
            "الشبكة الحالية وقوة الإشارة", "Current network and signal strength",
            async () => await ProcessRunner.RunCaptureAsync("netsh.exe",
                new[] { "wlan", "show", "interfaces" })),

        Tool("📡 الشبكات المحفوظة", "📡 Saved Wi-Fi networks",
            "أسماء الشبكات بس — من غير كلمات سر", "Network names only — no passwords shown",
            async () => await ProcessRunner.RunCaptureAsync("netsh.exe",
                new[] { "wlan", "show", "profiles" })),

        Tool("🧭 تغيير DNS", "🧭 Change DNS",
            "Google أو Cloudflare أو تلقائي (مسؤول)", "Google, Cloudflare or automatic (admin)",
            async () =>
            {
                if (!RequireAdmin()) return null;
                string? choice = AskText(
                    "اكتب رقم: 1 = Google (8.8.8.8) | 2 = Cloudflare (1.1.1.1) | 0 = تلقائي",
                    "Type: 1 = Google (8.8.8.8) | 2 = Cloudflare (1.1.1.1) | 0 = automatic", "2");
                string[]? dns = choice switch
                {
                    "1" => new[] { "8.8.8.8", "8.8.4.4" },
                    "2" => new[] { "1.1.1.1", "1.0.0.1" },
                    "0" => null,
                    _ => Array.Empty<string>()
                };
                if (dns != null && dns.Length == 0)
                    return L.T("⚠️ اختيار غير صالح.", "⚠️ Invalid choice.");
                return await Task.Run(() => SetDnsForAdapters(dns));
            }),

        Tool("🔍 فحص منفذ", "🔍 Check a port",
            "هل منفذ معين مفتوح على خادم؟", "Is a port open on a server?",
            async () =>
            {
                string? input = AskText("الصيغة host:port (مثال google.com:443):",
                    "Format host:port (e.g. google.com:443):", "google.com:443");
                if (input == null) return null;
                var parts = input.Split(':');
                if (parts.Length != 2 || !NetworkTools.IsValidHost(parts[0])
                    || !int.TryParse(parts[1], out int port) || port < 1 || port > 65535)
                    return L.T("⚠️ صيغة غير صالحة.", "⚠️ Invalid format.");
                bool open = await NetworkTools.CheckPortAsync(parts[0], port);
                return open
                    ? L.T($"✅ المنفذ {port} مفتوح على {parts[0]}", $"✅ Port {port} is open on {parts[0]}")
                    : L.T($"❌ المنفذ {port} مقفول أو مفيش رد من {parts[0]}", $"❌ Port {port} closed or no reply from {parts[0]}");
            }),

        Tool("🩺 إعادة ضبط الشبكة", "🩺 Reset network stack",
            "Winsock وIP من الصفر — يحتاج إعادة تشغيل (مسؤول)",
            "Winsock and IP reset — needs restart (admin)",
            async () =>
            {
                if (!RequireAdmin()) return null;
                if (!Confirm("إعادة ضبط الشبكة بالكامل؟ هتحتاج تعيد تشغيل الجهاز بعدها.",
                             "Fully reset the network stack? A restart is needed afterwards."))
                    return L.Cancelled;
                string a = await ProcessRunner.RunCaptureAsync("netsh.exe", new[] { "winsock", "reset" });
                string b = await ProcessRunner.RunCaptureAsync("netsh.exe", new[] { "int", "ip", "reset" });
                InternalTools.FlushDns();
                return a + "\n" + b + "\n" + L.T("⚠️ أعد تشغيل الجهاز لتفعيل الضبط.",
                                                  "⚠️ Restart the PC to apply the reset.");
            }),

        Tool("📝 ملف Hosts", "📝 Hosts file",
            "فتحه للتحرير كمسؤول", "Open it for editing as admin",
            () =>
            {
                string hosts = Path.Combine(Environment.SystemDirectory, "drivers", "etc", "hosts");
                ProcessRunner.Launch("notepad.exe", new[] { hosts }, elevated: true);
                return Task.FromResult<string?>(null);
            })
    };

    private static string SetDnsForAdapters(string[]? dns)
    {
        int changed = 0;
        using var searcher = new ManagementObjectSearcher(
            "SELECT * FROM Win32_NetworkAdapterConfiguration WHERE IPEnabled = TRUE");
        foreach (ManagementObject adapter in searcher.Get())
        {
            using var inParams = adapter.GetMethodParameters("SetDNSServerSearchOrder");
            inParams["DNSServerSearchOrder"] = dns;
            using var outParams = adapter.InvokeMethod("SetDNSServerSearchOrder", inParams, null);
            if (Convert.ToUInt32(outParams["ReturnValue"]) == 0) changed++;
        }
        return dns == null
            ? L.T($"✅ DNS رجع تلقائي على {changed} كارت.", $"✅ DNS reset to automatic on {changed} adapter(s).")
            : L.T($"✅ اتضبط DNS على {string.Join(", ", dns)} في {changed} كارت.",
                  $"✅ DNS set to {string.Join(", ", dns)} on {changed} adapter(s).");
    }
}
