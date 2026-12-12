using System.IO;
using System.Management;
using DjnToolbox.Services;
using Microsoft.Win32;

namespace DjnToolbox;

/// <summary>
/// v2.5: self-update, real startup manager, fix-it center, and debloat
/// with restore. (Global tool search and favorites live in MainWindow.)
/// </summary>
public partial class MainWindow
{
    // ---------------- Smart v2.5: self-update + fix-it center ----------------
    private List<ToolItem> SmartV25Tools() => new()
    {
        Tool("⬆️ تحديث دجن نفسه", "⬆️ Update Djn itself",
            "فحص وتنزيل أحدث إصدار من GitHub تلقائياً",
            "Check and install the latest release from GitHub",
            () => RunSelfUpdateAsync()),

        Tool("🩹 إصلاح تحديثات ويندوز المعلقة", "🩹 Fix stuck Windows Update",
            "إعادة ضبط خدمات ومجلدات التحديث (مسؤول)",
            "Reset update services and folders (admin)",
            async () =>
            {
                if (!SystemInfo.IsAdministrator()) return L.NeedAdmin;
                if (!Confirm("إعادة ضبط مكونات تحديث ويندوز؟", "Reset Windows Update components?"))
                    return L.Cancelled;
                Log(L.Working);
                foreach (string svc in new[] { "wuauserv", "bits", "cryptsvc" })
                    await ProcessRunner.RunCaptureAsync("net.exe", new[] { "stop", svc, "/y" });
                string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                foreach (string folder in new[] { "SoftwareDistribution", @"System32\catroot2" })
                {
                    string path = Path.Combine(windows, folder);
                    string backup = path + ".djn-old";
                    try
                    {
                        if (Directory.Exists(backup)) Directory.Delete(backup, recursive: true);
                        if (Directory.Exists(path)) Directory.Move(path, backup);
                    }
                    catch { /* locked files: services restart will recreate what it can */ }
                }
                foreach (string svc in new[] { "cryptsvc", "bits", "wuauserv" })
                    await ProcessRunner.RunCaptureAsync("net.exe", new[] { "start", svc });
                return L.T("✅ اتعادت ضبط التحديثات. افتح إعدادات التحديث وجرّب تاني.",
                           "✅ Windows Update reset. Open update settings and try again.");
            }),

        Tool("🛍️ إصلاح متجر مايكروسوفت", "🛍️ Fix Microsoft Store",
            "مسح كاش المتجر وإعادة فتحه", "Clear the Store cache and reopen it",
            async () =>
            {
                Log(L.Working);
                await ProcessRunner.RunCaptureAsync("wsreset.exe", Array.Empty<string>(),
                    timeoutSeconds: 180);
                return L.T("✅ اتمسح كاش المتجر. لو لسه فيه مشكلة، شغّل إصلاح تحديثات ويندوز.",
                           "✅ Store cache cleared. If it still fails, run the Windows Update fix.");
            }),

        Tool("🔊 إصلاح الصوت", "🔊 Fix audio",
            "إعادة تشغيل خدمات الصوت وفتح الإعدادات",
            "Restart audio services and open settings",
            async () =>
            {
                if (!SystemInfo.IsAdministrator()) return L.NeedAdmin;
                Log(L.Working);
                foreach (string svc in new[] { "Audiosrv", "AudioEndpointBuilder" })
                {
                    await ProcessRunner.RunCaptureAsync("net.exe", new[] { "stop", svc, "/y" });
                    await ProcessRunner.RunCaptureAsync("net.exe", new[] { "start", svc });
                }
                ProcessRunner.Launch("ms-settings:sound");
                return L.T("✅ اتعادت تشغيل خدمات الصوت. اختار جهاز الإخراج الصح من الإعدادات.",
                           "✅ Audio services restarted. Pick the right output device in settings.");
            }),

        Tool("📶 إصلاح البلوتوث", "📶 Fix Bluetooth",
            "إعادة تشغيل خدمة البلوتوث وفتح الإعدادات",
            "Restart the Bluetooth service and open settings",
            async () =>
            {
                if (!SystemInfo.IsAdministrator()) return L.NeedAdmin;
                Log(L.Working);
                await ProcessRunner.RunCaptureAsync("net.exe", new[] { "stop", "bthserv", "/y" });
                await ProcessRunner.RunCaptureAsync("net.exe", new[] { "start", "bthserv" });
                ProcessRunner.Launch("ms-settings:bluetooth");
                return L.T("✅ اتعادت تشغيل البلوتوث. جرّب الاقتران تاني.",
                           "✅ Bluetooth restarted. Try pairing again.");
            }),

        Tool("🖨️ إصلاح الطابعة", "🖨️ Fix printer",
            "تفريغ قائمة الطباعة المعلقة وإعادة تشغيل الخدمة (مسؤول)",
            "Clear stuck print jobs and restart the spooler (admin)",
            async () =>
            {
                if (!SystemInfo.IsAdministrator()) return L.NeedAdmin;
                if (!Confirm("حذف كل مهام الطباعة المعلقة؟", "Delete all stuck print jobs?"))
                    return L.Cancelled;
                Log(L.Working);
                await ProcessRunner.RunCaptureAsync("net.exe", new[] { "stop", "spooler", "/y" });
                string spool = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                    @"System32\spool\PRINTERS");
                int cleared = 0;
                if (Directory.Exists(spool))
                    foreach (string file in Directory.EnumerateFiles(spool))
                    {
                        try { File.Delete(file); cleared++; } catch { /* in use */ }
                    }
                await ProcessRunner.RunCaptureAsync("net.exe", new[] { "start", "spooler" });
                return L.T($"✅ اتمسح {cleared} ملف طباعة معلق واتعادت تشغيل الخدمة.",
                           $"✅ Cleared {cleared} stuck print files and restarted the spooler.");
            }),

        Tool("🔎 إصلاح بحث ويندوز", "🔎 Fix Windows Search",
            "إعادة تشغيل خدمة الفهرسة والبحث (مسؤول)",
            "Restart the indexing/search service (admin)",
            async () =>
            {
                if (!SystemInfo.IsAdministrator()) return L.NeedAdmin;
                Log(L.Working);
                await ProcessRunner.RunCaptureAsync("net.exe", new[] { "stop", "WSearch", "/y" });
                await ProcessRunner.RunCaptureAsync("net.exe", new[] { "start", "WSearch" });
                return L.T("✅ اتعادت تشغيل البحث. الفهرسة هتاخد وقتها في الخلفية.",
                           "✅ Search restarted. Indexing will rebuild in the background.");
            })
    };

    // ---------------- Performance v2.5: real startup manager ----------------
    private sealed record StartupEntry(string Name, string Command, RegistryHive Hive, string KeyPath);

    private static List<StartupEntry> StartupEntries(bool disabled)
    {
        var result = new List<StartupEntry>();
        string runKey = disabled
            ? @"Software\Djn\StartupDisabled"
            : @"Software\Microsoft\Windows\CurrentVersion\Run";
        var hives = disabled
            ? new[] { RegistryHive.CurrentUser }
            : new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine };
        foreach (var hive in hives)
        {
            string path = hive == RegistryHive.LocalMachine && !disabled
                ? @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run"
                : runKey;
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
                using var key = baseKey.OpenSubKey(path);
                if (key == null) continue;
                foreach (string name in key.GetValueNames())
                {
                    if (disabled && name.StartsWith("HKLM::"))
                        result.Add(new StartupEntry(name[6..],
                            key.GetValue(name)?.ToString() ?? "",
                            RegistryHive.LocalMachine, path));
                    else
                        result.Add(new StartupEntry(name,
                            key.GetValue(name)?.ToString() ?? "", hive, path));
                }
            }
            catch { /* hive unavailable */ }
        }
        return result;
    }

    private List<ToolItem> PerformanceV25Tools() => new()
    {
        Tool("🚀 تعطيل برامج بدء التشغيل", "🚀 Disable startup apps",
            "اختار اللي يتعطل من إقلاع الويندوز — قابل للاسترجاع",
            "Pick what stops launching with Windows — reversible",
            () =>
            {
                var entries = StartupEntries(disabled: false);
                if (entries.Count == 0)
                    return Task.FromResult<string?>(L.T(
                        "مفيش برامج بدء تشغيل مسجلة.", "No startup apps registered."));
                int[] chosen = PickManyFromList(
                    "اختار البرامج اللي تتعطل عند الإقلاع:",
                    "Pick apps to disable at startup:",
                    entries.Select(e => $"{e.Name}  —  {e.Command}").ToList());
                if (chosen.Length == 0) return Task.FromResult<string?>(null);
                var lines = new List<string>();
                foreach (int index in chosen)
                {
                    var entry = entries[index];
                    try
                    {
                        using var baseKey = RegistryKey.OpenBaseKey(entry.Hive, RegistryView.Registry64);
                        using var run = baseKey.OpenSubKey(entry.KeyPath, writable: true);
                        using var userKey = RegistryKey.OpenBaseKey(
                            RegistryHive.CurrentUser, RegistryView.Registry64);
                        using var backup = userKey.CreateSubKey(@"Software\Djn\StartupDisabled");
                        if (run == null || backup == null) continue;
                        string backupName = entry.Hive == RegistryHive.LocalMachine
                            ? "HKLM::" + entry.Name : entry.Name;
                        backup.SetValue(backupName, entry.Command);
                        run.DeleteValue(entry.Name, throwOnMissingValue: false);
                        lines.Add($"⏸️ {entry.Name}");
                    }
                    catch (Exception ex)
                    {
                        lines.Add($"⚠️ {entry.Name}: {ex.Message}");
                    }
                }
                lines.Add(L.T("استرجع أي واحد من أداة إعادة التفعيل.",
                              "Restore any of them with the re-enable tool."));
                return Task.FromResult<string?>(Lines(lines));
            }),

        Tool("▶️ إعادة تفعيل برامج بدء التشغيل", "▶️ Re-enable startup apps",
            "استرجاع اللي عطّلته قبل كده", "Restore what you disabled earlier",
            () =>
            {
                var entries = StartupEntries(disabled: true);
                if (entries.Count == 0)
                    return Task.FromResult<string?>(L.T(
                        "مفيش برامج معطلة من دجن.", "Nothing disabled by Djn."));
                int[] chosen = PickManyFromList(
                    "اختار البرامج اللي ترجع تشتغل عند الإقلاع:",
                    "Pick apps to re-enable at startup:",
                    entries.Select(e => $"{e.Name}  —  {e.Command}").ToList());
                if (chosen.Length == 0) return Task.FromResult<string?>(null);
                var lines = new List<string>();
                foreach (int index in chosen)
                {
                    var entry = entries[index];
                    try
                    {
                        using var baseKey = RegistryKey.OpenBaseKey(entry.Hive, RegistryView.Registry64);
                        string runPath = entry.Hive == RegistryHive.LocalMachine
                            ? @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run"
                            : @"Software\Microsoft\Windows\CurrentVersion\Run";
                        using var run = baseKey.CreateSubKey(runPath);
                        using var userKey = RegistryKey.OpenBaseKey(
                            RegistryHive.CurrentUser, RegistryView.Registry64);
                        using var backup = userKey.OpenSubKey(
                            @"Software\Djn\StartupDisabled", writable: true);
                        if (run == null || backup == null) continue;
                        run.SetValue(entry.Name, entry.Command);
                        string backupName = entry.Hive == RegistryHive.LocalMachine
                            ? "HKLM::" + entry.Name : entry.Name;
                        backup.DeleteValue(backupName, throwOnMissingValue: false);
                        lines.Add($"▶️ {entry.Name}");
                    }
                    catch (Exception ex)
                    {
                        lines.Add($"⚠️ {entry.Name}: {ex.Message}");
                    }
                }
                return Task.FromResult<string?>(Lines(lines));
            })
    };

    // ---------------- Cleanup v2.5: debloat with restore ----------------
    private static readonly (string Name, string Package)[] BloatApps =
    {
        ("Candy Crush Saga", "king.com.CandyCrushSaga"),
        ("Candy Crush Friends", "king.com.CandyCrushFriends"),
        ("Spotify (preinstalled stub)", "SpotifyAB.SpotifyMusic"),
        ("TikTok (stub)", "BytedancePte.Ltd.TikTok"),
        ("Clipchamp", "Clipchamp.Clipchamp"),
        ("Microsoft Solitaire Collection", "Microsoft.MicrosoftSolitaireCollection"),
        ("Xbox Console Companion", "Microsoft.XboxApp"),
        ("Xbox Game Bar Plugin", "Microsoft.XboxGameOverlay"),
        ("Microsoft People", "Microsoft.People"),
        ("Windows Maps", "Microsoft.WindowsMaps"),
        ("Microsoft News", "Microsoft.BingNews"),
        ("Microsoft Weather", "Microsoft.BingWeather"),
        ("Microsoft To Do", "Microsoft.Todos"),
        ("Microsoft Sticky Notes", "Microsoft.MicrosoftStickyNotes"),
        ("Skype (preinstalled)", "Microsoft.SkypeApp"),
        ("Disney+ (stub)", "Disney.37853FC22B2CE"),
        ("Amazon Prime Video (stub)", "AmazonVideo.PrimeVideo"),
        ("Microsoft Clipchamp", "Microsoft.Clipchamp"),
        ("Windows Camera", "Microsoft.WindowsCamera"),
        ("Microsoft Photos (legacy)", "Microsoft.Windows.Photos"),
        ("Cortana", "Microsoft.549981C3F5F10"),
        ("Microsoft Teams Chat (consumer)", "MicrosoftTeams"),
        ("Widgets / Web Experience", "MicrosoftWindows.Client.WebExperience"),
        ("Microsoft Family", "MicrosoftCorporationII.MicrosoftFamily"),
        ("Microsoft Quick Assist", "MicrosoftCorporationII.QuickAssist"),
        ("Get Help", "Microsoft.GetHelp"),
        ("Get Started / Tips", "Microsoft.Getstarted"),
        ("Feedback Hub", "Microsoft.WindowsFeedbackHub"),
        ("Windows Alarms & Clock", "Microsoft.WindowsAlarms"),
        ("Windows Sound Recorder", "Microsoft.WindowsSoundRecorder"),
        ("Microsoft Paint 3D", "Microsoft.MSPaint"),
        ("3D Viewer", "Microsoft.Microsoft3DViewer"),
        ("Mixed Reality Portal", "Microsoft.MixedReality.Portal"),
        ("Your Phone", "Microsoft.YourPhone"),
        ("Microsoft Whiteboard", "Microsoft.Whiteboard"),
        ("Power Automate", "Microsoft.PowerAutomateDesktop"),
        ("Microsoft Journal", "Microsoft.MicrosoftJournal"),
        ("Dev Home", "Microsoft.Windows.DevHome"),
        ("Outlook (new, preinstalled)", "Microsoft.OutlookForWindows")
    };

    private async Task<List<(string Name, string Package)>> InstalledBloatAsync()
    {
        string script = "Get-AppxPackage | Select-Object -ExpandProperty Name";
        string output = await ProcessRunner.RunCaptureAsync("powershell.exe",
            new[] { "-NoProfile", "-Command", script }, timeoutSeconds: 120);
        var installed = output.Split('\n')
            .Select(s => s.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return BloatApps.Where(b => installed.Contains(b.Package)).ToList();
    }

    private List<ToolItem> CleanupV25Tools() => new()
    {
        Tool("🧽 إزالة برامج ويندوز الزائدة", "🧽 Remove Windows bloatware",
            "برامج مثبتة مسبقاً ملهاش لازمة — مع نقطة استعادة واسترجاع",
            "Preinstalled junk apps — with restore point and undo",
            async () =>
            {
                Log(L.T("جاري فحص البرامج الزائدة...", "Scanning for bloatware..."));
                var found = await InstalledBloatAsync();
                if (found.Count == 0)
                    return L.T("✅ مفيش برامج زائدة معروفة على جهازك. نضيف!",
                               "✅ No known bloatware on this PC. Clean!");
                int[] chosen = PickManyFromList(
                    $"لقينا {found.Count} برنامج زائد. اختار اللي يتشال:",
                    $"Found {found.Count} bloat apps. Pick what to remove:",
                    found.Select(b => b.Name).ToList());
                if (chosen.Length == 0) return null;
                if (!Confirm($"إزالة {chosen.Length} برنامج؟ هنعمل نقطة استعادة الأول لو أمكن، والاسترجاع متاح من أداة الاسترجاع.",
                             $"Remove {chosen.Length} app(s)? A restore point is created first when possible, and undo is available."))
                    return L.Cancelled;
                if (SystemInfo.IsAdministrator())
                {
                    try
                    {
                        using var restoreClass = new ManagementClass(
                            new ManagementScope(@"root\default"),
                            new ManagementPath("SystemRestore"), null);
                        using var inParams = restoreClass.GetMethodParameters("CreateRestorePoint");
                        inParams["Description"] = $"Djn debloat {DateTime.Now:yyyy-MM-dd HH:mm}";
                        inParams["RestorePointType"] = 12;
                        inParams["EventType"] = 100;
                        restoreClass.InvokeMethod("CreateRestorePoint", inParams, null);
                    }
                    catch { /* System Protection may be off */ }
                }
                var lines = new List<string>();
                int removeStep = 0;
                foreach (int index in chosen)
                {
                    var app = found[index];
                    ReportProgress(100 * removeStep / chosen.Length,
                        L.T($"إزالة {app.Name} ({removeStep + 1}/{chosen.Length})",
                            $"Removing {app.Name} ({removeStep + 1}/{chosen.Length})"));
                    removeStep++;
                    Log(L.T($"جاري إزالة {app.Name}...", $"Removing {app.Name}..."));
                    // Package names come only from the internal allow-list above.
                    string script = $"Get-AppxPackage -Name '{app.Package}' | Remove-AppxPackage";
                    await ProcessRunner.RunCaptureAsync("powershell.exe",
                        new[] { "-NoProfile", "-Command", script }, timeoutSeconds: 300);
                    lines.Add($"🗑️ {app.Name}");
                }
                lines.Add(L.T("للاسترجاع: أداة استرجاع البرامج الزائدة.",
                              "To undo: use the restore bloatware tool."));
                return Lines(lines);
            }),

        Tool("♻️ استرجاع البرامج الزائدة", "♻️ Restore removed bloatware",
            "إعادة تسجيل كل البرامج المدمجة في الويندوز",
            "Re-register all built-in Windows apps",
            async () =>
            {
                if (!Confirm("استرجاع كل برامج ويندوز المدمجة؟", "Restore all built-in Windows apps?"))
                    return L.Cancelled;
                Log(L.Working);
                string script = "Get-AppxPackage -AllUsers | ForEach-Object { " +
                    "Add-AppxPackage -DisableDevelopmentMode -Register " +
                    "\"$($_.InstallLocation)\\AppXManifest.xml\" -ErrorAction SilentlyContinue }";
                await ProcessRunner.RunCaptureAsync("powershell.exe",
                    new[] { "-NoProfile", "-Command", script }, timeoutSeconds: 900);
                return L.T("✅ اتعادت تسجيل البرامج المدمجة. أعد تشغيل الجهاز لو حاجة لسه مش ظاهرة.",
                           "✅ Built-in apps re-registered. Restart if anything is still missing.");
            })
    };
}
