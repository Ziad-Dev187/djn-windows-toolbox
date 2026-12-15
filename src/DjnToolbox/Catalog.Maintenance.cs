using System.IO;
using System.Management;
using DjnToolbox.Services;
using Microsoft.Win32;

namespace DjnToolbox;

/// <summary>
/// with restore. (Global tool search and favorites live in MainWindow.)
/// </summary>
public partial class MainWindow
{
        private List<ToolItem> SmartMaintenanceTools() => new()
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

    private List<ToolItem> PerformanceMaintenanceTools() => new()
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

        // Caution = the app can hold your own data (notes, tasks, photos...).
        // Removing it deletes that data too, and undo only brings the app
        // back, not the data, so caution apps start unchecked.
        private static readonly (string Name, string Package, bool Caution)[] BloatApps =
    {
        ("Candy Crush Saga", "king.com.CandyCrushSaga", false),
        ("Candy Crush Friends", "king.com.CandyCrushFriends", false),
        ("Spotify (preinstalled stub)", "SpotifyAB.SpotifyMusic", false),
        ("TikTok (stub)", "BytedancePte.Ltd.TikTok", false),
        ("Clipchamp", "Clipchamp.Clipchamp", false),
        ("Microsoft Solitaire Collection", "Microsoft.MicrosoftSolitaireCollection", false),
        ("Xbox Console Companion", "Microsoft.XboxApp", false),
        ("Xbox Game Bar Plugin", "Microsoft.XboxGameOverlay", false),
        ("Microsoft People", "Microsoft.People", false),
        ("Windows Maps", "Microsoft.WindowsMaps", true),
        ("Microsoft News", "Microsoft.BingNews", false),
        ("Microsoft Weather", "Microsoft.BingWeather", true),
        ("Microsoft To Do", "Microsoft.Todos", true),
        ("Microsoft Sticky Notes", "Microsoft.MicrosoftStickyNotes", true),
        ("Skype (preinstalled)", "Microsoft.SkypeApp", false),
        ("Disney+ (stub)", "Disney.37853FC22B2CE", false),
        ("Amazon Prime Video (stub)", "AmazonVideo.PrimeVideo", false),
        ("Microsoft Clipchamp", "Microsoft.Clipchamp", false),
        ("Windows Camera", "Microsoft.WindowsCamera", true),
        ("Microsoft Photos", "Microsoft.Windows.Photos", true),
        ("Cortana", "Microsoft.549981C3F5F10", false),
        ("Microsoft Teams Chat (consumer)", "MicrosoftTeams", false),
        ("Widgets / Web Experience", "MicrosoftWindows.Client.WebExperience", true),
        ("Microsoft Family", "MicrosoftCorporationII.MicrosoftFamily", false),
        ("Microsoft Quick Assist", "MicrosoftCorporationII.QuickAssist", true),
        ("Get Help", "Microsoft.GetHelp", false),
        ("Get Started / Tips", "Microsoft.Getstarted", false),
        ("Feedback Hub", "Microsoft.WindowsFeedbackHub", false),
        ("Windows Alarms & Clock", "Microsoft.WindowsAlarms", true),
        ("Windows Sound Recorder", "Microsoft.WindowsSoundRecorder", false),
        ("Microsoft Paint 3D", "Microsoft.MSPaint", false),
        ("3D Viewer", "Microsoft.Microsoft3DViewer", false),
        ("Mixed Reality Portal", "Microsoft.MixedReality.Portal", false),
        ("Your Phone", "Microsoft.YourPhone", false),
        ("Microsoft Whiteboard", "Microsoft.Whiteboard", false),
        ("Power Automate", "Microsoft.PowerAutomateDesktop", false),
        ("Microsoft Journal", "Microsoft.MicrosoftJournal", false),
        ("Dev Home", "Microsoft.Windows.DevHome", false),
        ("Outlook (new, preinstalled)", "Microsoft.OutlookForWindows", false)
    };

    private async Task<List<(string Name, string Package, bool Caution)>> InstalledBloatAsync()
    {
        string script = "Get-AppxPackage | Select-Object -ExpandProperty Name";
        string output = await ProcessRunner.RunCaptureAsync("powershell.exe",
            new[] { "-NoProfile", "-Command", script }, timeoutSeconds: 120);
        var installed = output.Split('\n')
            .Select(s => s.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return BloatApps.Where(b => installed.Contains(b.Package)).ToList();
    }

    private List<ToolItem> CleanupMaintenanceTools() => new()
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
                    $"لقينا {found.Count} برنامج زائد. اللي عليه ⚠️ ممكن يكون فيه بياناتك (ملاحظات، مهام، صور) ومش متعلم عليه — اختاره بنفسك لو متأكد:",
                    $"Found {found.Count} bloat apps. Items marked ⚠️ can hold your data (notes, tasks, photos) and start unchecked — pick them yourself only if you are sure:",
                    found.Select(b => b.Caution ? "⚠️ " + b.Name : b.Name).ToList(),
                    preselected: found.Select((b, i) => (b, i))
                        .Where(x => !x.b.Caution).Select(x => x.i).ToList());
                if (chosen.Length == 0) return null;
                bool cautionChosen = chosen.Any(i => found[i].Caution);
                if (!Confirm($"إزالة {chosen.Length} برنامج؟ هنحاول نعمل نقطة استعادة الأول." +
                                 (cautionChosen ? "\n⚠️ اخترت برامج فيها بياناتك: إزالتها بتحذف البيانات دي، والاسترجاع بيرجع البرنامج بس مش البيانات." : ""),
                             $"Remove {chosen.Length} app(s)? We will try to create a restore point first." +
                                 (cautionChosen ? "\n⚠️ You picked apps that hold your data: removing them deletes that data, and undo restores the app only, not the data." : "")))
                    return L.Cancelled;
                var lines = new List<string>();
                if (!SystemInfo.IsAdministrator())
                    lines.Add(L.T("ℹ️ نقطة الاستعادة متعملتش: الأداة مش شغالة كمسؤول.",
                                  "ℹ️ No restore point: Djn is not running as administrator."));
                else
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
                        using var outParams = restoreClass.InvokeMethod(
                            "CreateRestorePoint", inParams, null);
                        uint restoreResult = Convert.ToUInt32(outParams["ReturnValue"]);
                        lines.Add(restoreResult == 0
                            ? L.T("✅ اتعملت نقطة استعادة.", "✅ Restore point created.")
                            : L.T($"⚠️ نقطة الاستعادة متعملتش (كود {restoreResult}). الويندوز بيرفض أكتر من نقطة تلقائية في اليوم، أو حماية النظام مقفولة.",
                                  $"⚠️ Restore point was not created (code {restoreResult}). Windows allows one automatic point per day, or System Protection is off."));
                    }
                    catch (Exception ex)
                    {
                        lines.Add(L.T($"⚠️ نقطة الاستعادة متعملتش: {ex.Message}",
                                      $"⚠️ Restore point was not created: {ex.Message}"));
                    }
                }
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
                lines.Add(L.T("للاسترجاع: أداة استرجاع البرامج الزائدة (بيرجع البرامج، مش بياناتها).",
                              "To undo: use the restore bloatware tool (apps come back, their data does not)."));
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
