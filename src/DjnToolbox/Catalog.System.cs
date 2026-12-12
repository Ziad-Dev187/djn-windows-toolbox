using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using DjnToolbox.Services;
using Microsoft.Win32;

namespace DjnToolbox;

public partial class MainWindow
{
    // ---------------- Security & Privacy ----------------
    private List<ToolItem> SecurityTools() => new()
    {
        Tool("🛡️ حالة Windows Defender", "🛡️ Windows Defender status",
            "الحماية والتحديثات وآخر فحص", "Protection, signatures, last scan",
            () => Heavy(() => WmiTools.DefenderStatus())),

        Tool("🔎 فحص سريع ضد الفيروسات", "🔎 Quick antivirus scan",
            "فحص Defender السريع", "Defender quick scan",
            async () =>
            {
                string? mpCmd = InternalTools.FindMpCmdRun();
                if (mpCmd == null)
                    return L.T("⚠️ محرك Defender مش موجود على الجهاز (مقفول أو محذوف من نسخة الويندوز). شوف أداة حالة Defender للتفاصيل وبرامج الحماية البديلة.",
                               "⚠️ Defender engine not found on this PC (disabled or removed). See the Defender status tool for details and alternative antivirus.");
                Log(L.Working);
                return await ProcessRunner.RunCaptureAsync(mpCmd,
                    new[] { "-Scan", "-ScanType", "1" }, timeoutSeconds: 1800);
            }),

        Tool("🦠 تحديث تعريفات الحماية", "🦠 Update protection signatures",
            "أحدث تعريفات Defender", "Latest Defender signatures",
            async () =>
            {
                string? mpCmd = InternalTools.FindMpCmdRun();
                if (mpCmd == null)
                    return L.T("⚠️ محرك Defender مش موجود على الجهاز (مقفول أو محذوف من نسخة الويندوز). شوف أداة حالة Defender للتفاصيل وبرامج الحماية البديلة.",
                               "⚠️ Defender engine not found on this PC (disabled or removed). See the Defender status tool for details and alternative antivirus.");
                Log(L.Working);
                return await ProcessRunner.RunCaptureAsync(mpCmd,
                    new[] { "-SignatureUpdate" }, timeoutSeconds: 600);
            }),

        Tool("🧱 حالة جدار الحماية", "🧱 Firewall status",
            "كل ملفات تعريف الجدار", "All firewall profiles",
            () => Heavy(() => InternalTools.FirewallStatus())),

        Tool("🔐 وضع الأمان العام", "🔐 Overall security posture",
            "UAC والتحكم عن بعد ومعرّف الإعلانات", "UAC, Remote Desktop, advertising ID",
            () => Heavy(() => RegistryTools.SecurityPosture())),

        Tool("📢 معرّف الإعلانات: إيقاف/تشغيل", "📢 Advertising ID off/on",
            "خصوصية: منع تتبع الإعلانات", "Privacy: stop ad tracking ID",
            () =>
            {
                bool disable = Confirm("إيقاف معرّف الإعلانات؟ (لا = تشغيله)",
                    "Turn off the advertising ID? (No = turn on)");
                RegistryTools.SetAdvertisingId(!disable);
                return Task.FromResult<string?>(disable
                    ? L.T("✅ معرّف الإعلانات مقفول.", "✅ Advertising ID off.")
                    : L.T("✅ معرّف الإعلانات شغال.", "✅ Advertising ID on."));
            }),

        Tool("🔑 TPM وSecure Boot", "🔑 TPM & Secure Boot",
            "جاهزية الجهاز للأمان الحديث", "Modern security readiness",
            () => Heavy(() =>
            {
                var lines = new List<string>();
                try
                {
                    using var searcher = new ManagementObjectSearcher(
                        @"root\CIMV2\Security\MicrosoftTpm",
                        "SELECT IsEnabled_InitialValue, SpecVersion FROM Win32_Tpm");
                    var tpm = searcher.Get().Cast<ManagementObject>().FirstOrDefault();
                    lines.Add(tpm == null
                        ? "TPM: not found ⚠️"
                        : $"TPM: enabled={tpm["IsEnabled_InitialValue"]}, version={tpm["SpecVersion"]}");
                }
                catch { lines.Add("TPM: unavailable"); }
                object? secureBoot = RegistryTools.Get(RegistryHive.LocalMachine,
                    @"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled");
                lines.Add($"Secure Boot: {(Convert.ToInt32(secureBoot ?? 0) == 1 ? "ON ✅" : "OFF / legacy")}");
                return Lines(lines);
            })),

        Tool("💽 تشفير الأقراص BitLocker", "💽 BitLocker encryption",
            "هل أقراصك مشفرة؟", "Are your drives encrypted?",
            () => Heavy(() =>
            {
                try
                {
                    using var searcher = new ManagementObjectSearcher(
                        @"root\CIMV2\Security\MicrosoftVolumeEncryption",
                        "SELECT DriveLetter, ProtectionStatus FROM Win32_EncryptableVolume");
                    var lines = searcher.Get().Cast<ManagementObject>()
                        .Select(o => $"{o["DriveLetter"]}: {(Convert.ToInt32(o["ProtectionStatus"]) == 1 ? "protected ✅" : "not protected")}")
                        .ToList();
                    return lines.Count > 0 ? Lines(lines)
                        : L.T("مفيش معلومات BitLocker (نسخة ويندوز منزلية؟).",
                              "No BitLocker info (Windows Home edition?).");
                }
                catch
                {
                    return L.T("مفيش معلومات BitLocker (نسخة ويندوز منزلية؟).",
                               "No BitLocker info (Windows Home edition?).");
                }
            })),

        Tool("👥 حسابات المستخدمين", "👥 User accounts",
            "الحسابات المحلية على الجهاز", "Local accounts on this PC",
            () => Heavy(() => Lines(WmiTools.LocalUsers()))),

        Tool("🖥️ إيقاف التحكم عن بعد RDP", "🖥️ Disable Remote Desktop",
            "قفل باب دخول شائع للمهاجمين (مسؤول)", "Close a common attacker entry point (admin)",
            () =>
            {
                if (!RequireAdmin()) return Task.FromResult<string?>(null);
                if (!Confirm("إيقاف Remote Desktop نهائياً؟", "Disable Remote Desktop?"))
                    return Task.FromResult<string?>(L.Cancelled);
                RegistryTools.Set(RegistryHive.LocalMachine,
                    @"SYSTEM\CurrentControlSet\Control\Terminal Server",
                    "fDenyTSConnections", 1, RegistryValueKind.DWord);
                return Task.FromResult<string?>(L.T("✅ التحكم عن بعد مقفول.", "✅ Remote Desktop disabled."));
            }),

        Tool("⚙️ إعدادات UAC", "⚙️ UAC settings",
            "مستوى طلبات صلاحية المسؤول", "Admin prompt level",
            () => { ProcessRunner.Launch("UserAccountControlSettings.exe"); return Task.FromResult<string?>(null); })
    };

    // ---------------- System & Drivers ----------------
    private List<ToolItem> SystemTools() => new()
    {
        Tool("⚠️ أجهزة فيها مشاكل تعريف", "⚠️ Devices with driver problems",
            "أجهزة بأكواد خطأ في إدارة الأجهزة", "Devices with error codes in Device Manager",
            () => Heavy(() =>
            {
                var problems = WmiTools.ProblemDevices();
                return problems.Count == 0
                    ? L.T("مفيش مشاكل تعريفات 🎉", "No driver problems 🎉")
                    : Lines(problems);
            })),

        Tool("🧩 قائمة التعريفات", "🧩 Driver list",
            "كل تعريفات الجهاز وإصداراتها", "All device drivers and versions",
            () => Heavy(() => Lines(InternalTools.SignedDrivers()))),

        Tool("🎛️ إدارة الأجهزة", "🎛️ Device Manager",
            "الأجهزة والتعريفات", "Devices and drivers",
            () => { ProcessRunner.Launch("devmgmt.msc"); return Task.FromResult<string?>(null); }),

        Tool("💽 صحة الأقراص", "💽 Disk health",
            "نوع وحجم وحالة كل قرص", "Type, size and status of each disk",
            () => Heavy(() => Lines(WmiTools.PhysicalDisks()))),

        Tool("💽 إدارة الأقراص", "💽 Disk Management",
            "الأقسام والتهيئة", "Partitions and formatting",
            () => { ProcessRunner.Launch("diskmgmt.msc"); return Task.FromResult<string?>(null); }),

        Tool("🩺 إصلاح ملفات النظام SFC", "🩺 Repair system files (SFC)",
            "فحص وإصلاح ملفات الويندوز (مسؤول)", "Scan and repair Windows files (admin)",
            () =>
            {
                if (!Confirm("هيتفتح موجه أوامر كمسؤول ويشغل SFC (10-20 دقيقة). نكمل؟",
                             "An elevated console will run SFC (10-20 minutes). Continue?"))
                    return Task.FromResult<string?>(L.Cancelled);
                ProcessRunner.LaunchElevatedConsole("sfc.exe", new[] { "/scannow" });
                return Task.FromResult<string?>(L.T("بدأ SFC في نافذة منفصلة.", "SFC started in a separate window."));
            }),

        Tool("🧱 إصلاح صورة الويندوز DISM", "🧱 Repair Windows image (DISM)",
            "إصلاح أعمق لمكونات النظام (مسؤول، يحتاج نت)",
            "Deeper component repair (admin, needs internet)",
            () =>
            {
                if (!Confirm("تشغيل DISM RestoreHealth كمسؤول؟ ممكن يطول.",
                             "Run DISM RestoreHealth as admin? It may take a while."))
                    return Task.FromResult<string?>(L.Cancelled);
                ProcessRunner.LaunchElevatedConsole("dism.exe",
                    new[] { "/Online", "/Cleanup-Image", "/RestoreHealth" });
                return Task.FromResult<string?>(L.T("بدأ DISM في نافذة منفصلة.", "DISM started in a separate window."));
            }),

        Tool("🔍 فحص القرص CHKDSK", "🔍 Check disk (CHKDSK scan)",
            "فحص أخطاء قرص النظام من غير إيقاف (مسؤول)",
            "Scan system drive for errors without downtime (admin)",
            async () =>
            {
                if (!RequireAdmin()) return null;
                string drive = (Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\").TrimEnd('\\');
                Log(L.Working);
                return await ProcessRunner.RunCaptureAsync("chkdsk.exe",
                    new[] { drive, "/scan" }, timeoutSeconds: 1800);
            }),

        Tool("🔋 تقرير البطارية", "🔋 Battery report",
            "صحة بطارية اللابتوب بالتفصيل", "Detailed laptop battery health",
            async () =>
            {
                string path = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "battery-report.html");
                await ProcessRunner.RunCaptureAsync("powercfg.exe",
                    new[] { "/batteryreport", "/output", path });
                if (!File.Exists(path))
                    return L.T("⚠️ تعذر عمل التقرير (جهاز مكتبي؟)", "⚠️ Could not create report (desktop PC?)");
                ProcessRunner.Launch("explorer.exe", new[] { path });
                return L.T($"✅ التقرير على سطح المكتب: {path}", $"✅ Report on Desktop: {path}");
            }),

        Tool("🔑 حالة تفعيل الويندوز", "🔑 Windows activation status",
            "معلومات الترخيص", "License information",
            async () => await ProcessRunner.RunCaptureAsync("cscript.exe",
                new[] { "//Nologo", Path.Combine(Environment.SystemDirectory, "slmgr.vbs"), "/dli" })),

        Tool("🪟 تحديثات الويندوز المثبتة", "🪟 Installed Windows updates",
            "آخر التحديثات على الجهاز", "Recent updates on this PC",
            () => Heavy(() => Lines(WmiTools.InstalledHotfixes()))),

        Tool("🔄 إعدادات تحديث الويندوز", "🔄 Windows Update settings",
            "فحص وتثبيت التحديثات", "Check and install updates",
            () => { ProcessRunner.Launch("ms-settings:windowsupdate"); return Task.FromResult<string?>(null); }),

        Tool("📋 سجل الأحداث", "📋 Event Viewer",
            "أخطاء النظام والتطبيقات", "System and application errors",
            () => { ProcessRunner.Launch("eventvwr.msc"); return Task.FromResult<string?>(null); }),

        Tool("⚙️ الخدمات", "⚙️ Services",
            "خدمات الويندوز وحالتها", "Windows services and their state",
            () => { ProcessRunner.Launch("services.msc"); return Task.FromResult<string?>(null); }),

        Tool("🧾 ملخص الخدمات", "🧾 Services summary",
            "كام خدمة شغالة وكام واقفة", "How many services run / are stopped",
            () => Heavy(() => Lines(WmiTools.ServicesSummary()))),

        Tool("⏰ المهام المجدولة", "⏰ Scheduled tasks",
            "مهام بتشتغل تلقائياً في الخلفية", "Tasks that run automatically",
            () => Heavy(() =>
            {
                var names = InternalTools.ScheduledTaskNames();
                return names.Count == 0
                    ? L.T("مفيش مهام خارجية مجدولة.", "No third-party scheduled tasks.")
                    : Lines(names);
            })),

        Tool("🛡️ نقاط الاستعادة الموجودة", "🛡️ Existing restore points",
            "نقاط الرجوع المتاحة", "Available rollback points",
            () => Heavy(() =>
            {
                var points = WmiTools.RestorePoints();
                return points.Count == 0
                    ? L.T("مفيش نقاط استعادة. اعمل واحدة من لوحة المعلومات.",
                          "No restore points. Create one from the Dashboard.")
                    : Lines(points);
            })),

        Tool("🎮 تقرير DirectX", "🎮 DirectX report",
            "معلومات كاملة عن الشاشة والصوت والألعاب", "Full display, sound and gaming info",
            async () =>
            {
                string path = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "dxdiag.txt");
                await ProcessRunner.RunCaptureAsync("dxdiag.exe", new[] { "/t", path }, timeoutSeconds: 300);
                ProcessRunner.Launch("notepad.exe", new[] { path });
                return L.T($"✅ التقرير على سطح المكتب: {path}", $"✅ Report on Desktop: {path}");
            })
    };

    // ---------------- Software ----------------
    private List<ToolItem> SoftwareTools() => new()
    {
        Tool("📦 البرامج المثبتة", "📦 Installed programs",
            "كل البرامج على الجهاز", "Everything installed on this PC",
            () => Heavy(() =>
            {
                var apps = RegistryTools.InstalledPrograms();
                return $"{L.T("برامج مثبتة", "Installed programs")}: {apps.Count}\n\n" +
                       Lines(apps.Select(a => "• " + a));
            })),

        Tool("⬆️ تحديثات البرامج المتاحة", "⬆️ Available app updates",
            "فحص winget لكل البرامج", "winget check for all apps",
            async () =>
            {
                Log(L.Working);
                return await ProcessRunner.RunCaptureAsync("winget.exe",
                    new[] { "upgrade", "--accept-source-agreements" }, timeoutSeconds: 600);
            }),

        Tool("🚀 تحديث كل البرامج", "🚀 Update all apps",
            "تحديث جماعي بـ winget", "Bulk update via winget",
            async () =>
            {
                if (!Confirm("تحديث كل البرامج لآخر إصدار؟ ممكن ياخد وقت ويحتاج إعادة تشغيل بعض البرامج.",
                             "Update all apps to the latest versions? It may take a while."))
                    return L.Cancelled;
                Log(L.Working);
                return await ProcessRunner.RunCaptureAsync("winget.exe",
                    new[] { "upgrade", "--all", "--accept-source-agreements", "--accept-package-agreements" },
                    timeoutSeconds: 3600);
            }),

        Tool("🛒 تثبيت برامج مشهورة", "🛒 Install popular apps",
            "مكتبة 357 برنامج ولعبة حقيقية: ألعاب ومحاكيات وتطوير وتصميم وأمان وذكاء اصطناعي — ابحث واختار كذا واحد مرة واحدة",
            "A library of 357 real apps & games: gaming, emulators, development, design, security and AI — search and pick several at once",
            async () =>
            {
                var apps = new (string Name, string Id, string? OfficialUrl)[]
                {
                    // Browsers
                    ("🌐 Google Chrome", "Google.Chrome", "https://dl.google.com/chrome/install/latest/chrome_installer.exe"),
                    ("🌐 Mozilla Firefox", "Mozilla.Firefox", "https://download.mozilla.org/?product=firefox-latest-ssl&os=win64&lang=en-US"),
                    ("🌐 Brave", "Brave.Brave", "https://referrals.brave.com/latest/BraveBrowserSetup.exe"),
                    ("🌐 Opera", "Opera.Opera", null),
                    // Media & design
                    ("🎬 VLC", "VideoLAN.VLC", null),
                    ("🎵 Spotify", "Spotify.Spotify", null),
                    ("🎥 OBS Studio", "OBSProject.OBSStudio", null),
                    ("🎙️ Audacity", "Audacity.Audacity", null),
                    ("🎞️ HandBrake", "HandBrake.HandBrake", null),
                    ("🎨 GIMP", "GIMP.GIMP", null),
                    ("🧊 Blender", "BlenderFoundation.Blender", null),
                    ("✏️ Figma", "Figma.Figma", null),
                    // Development
                    ("💻 VS Code", "Microsoft.VisualStudioCode", "https://code.visualstudio.com/sha/download?build=stable&os=win32-x64-user"),
                    ("🐙 Git", "Git.Git", null),
                    ("🐙 GitHub Desktop", "GitHub.GitHubDesktop", null),
                    ("🟢 Node.js LTS", "OpenJS.NodeJS.LTS", null),
                    ("🐍 Python 3.12", "Python.Python.3.12", null),
                    ("🐳 Docker Desktop", "Docker.DockerDesktop", null),
                    ("📮 Postman", "Postman.Postman", null),
                    ("⌨️ Windows Terminal", "Microsoft.WindowsTerminal", null),
                    ("⚡ PowerShell", "Microsoft.PowerShell", null),
                    // Utilities
                    ("🗜️ 7-Zip", "7zip.7zip", null),
                    ("🗜️ WinRAR", "RARLab.WinRAR", null),
                    ("🔎 Everything", "voidtools.Everything", null),
                    ("📝 Notepad++", "Notepad++.Notepad++", null),
                    ("🧰 Microsoft PowerToys", "Microsoft.PowerToys", null),
                    ("📸 ShareX", "ShareX.ShareX", null),
                    ("🔐 Bitwarden", "Bitwarden.Bitwarden", null),
                    ("🔑 KeePassXC", "KeePassXCTeam.KeePassXC", null),
                    ("🛡️ Malwarebytes", "Malwarebytes.Malwarebytes", null),
                    ("⬇️ qBittorrent", "qBittorrent.qBittorrent", null),
                    ("📁 WinSCP", "WinSCP.WinSCP", null),
                    ("📁 FileZilla", "TimKosse.FileZilla.Client", null),
                    ("🖥️ PuTTY", "PuTTY.PuTTY", null),
                    // Communication
                    ("✈️ Telegram", "Telegram.TelegramDesktop", "https://telegram.org/dl/desktop/win64"),
                    ("💬 WhatsApp", "WhatsApp.WhatsApp", null),
                    ("🎧 Discord", "Discord.Discord", "https://discord.com/api/downloads/distributions/app/installers/latest?channel=stable&platform=win&arch=x64"),
                    ("📹 Zoom", "Zoom.Zoom", "https://zoom.us/client/latest/ZoomInstallerFull.exe"),
                    ("💼 Slack", "SlackTechnologies.Slack", null),
                    // Office & notes
                    ("📄 LibreOffice", "TheDocumentFoundation.LibreOffice", null),
                    ("📕 Adobe Acrobat Reader", "Adobe.Acrobat.Reader.64-bit", null),
                    ("🗒️ Notion", "Notion.Notion", null),
                    ("🪨 Obsidian", "Obsidian.Obsidian", null),
                    // Gaming & cloud
                    ("🎮 Steam", "Valve.Steam", "https://cdn.akamai.steamstatic.com/client/installer/SteamSetup.exe"),
                    ("🎮 Epic Games Launcher", "EpicGames.EpicGamesLauncher", null),
                    ("☁️ Google Drive", "Google.GoogleDrive", null),
                    ("☁️ Dropbox", "Dropbox.Dropbox", null),
                    ("🌐 Opera GX", "Opera.OperaGX", null),
                    ("🌐 Vivaldi", "Vivaldi.Vivaldi", null),
                    ("🧅 Tor Browser", "TorProject.TorBrowser", null),
                    ("🌐 Waterfox", "Waterfox.Waterfox", null),
                    ("🌐 LibreWolf", "LibreWolf.LibreWolf", null),
                    ("🌐 Arc", "TheBrowserCompany.Arc", null),
                    ("🌐 Floorp", "Ablaze.Floorp", null),
                    ("🌐 Yandex Browser", "Yandex.Browser", null),
                    ("🎬 MPC-HC", "clsid2.mpc-hc", null),
                    ("🎬 PotPlayer", "Daum.PotPlayer", null),
                    ("🎵 foobar2000", "PeterPawlowski.foobar2000", null),
                    ("🍎 iTunes", "Apple.iTunes", null),
                    ("📺 Plex", "Plex.Plex", null),
                    ("📺 Kodi", "XBMCFoundation.Kodi", null),
                    ("📺 Stremio", "Stremio.Stremio", null),
                    ("🎞️ Shotcut", "Meltytech.Shotcut", null),
                    ("🎞️ Kdenlive", "KDE.Kdenlive", null),
                    ("✂️ CapCut", "ByteDance.CapCut", null),
                    ("🎨 Krita", "KDE.Krita", null),
                    ("🎨 Inkscape", "Inkscape.Inkscape", null),
                    ("🎨 Paint.NET", "dotPDN.PaintDotNet", null),
                    ("📸 Greenshot", "Greenshot.Greenshot", null),
                    ("📸 Lightshot", "Skillbrains.Lightshot", null),
                    ("🎨 Canva", "Canva.Canva", null),
                    ("💻 Visual Studio 2022 Community", "Microsoft.VisualStudio.2022.Community", null),
                    ("🤖 Cursor", "Anysphere.Cursor", null),
                    ("🐍 Python 3.13", "Python.Python.3.13", null),
                    ("☕ Microsoft OpenJDK 21", "Microsoft.OpenJDK.21", null),
                    ("🐹 Go", "GoLang.Go", null),
                    ("🦀 Rust (rustup)", "Rustlang.Rustup", null),
                    ("📮 Insomnia", "Insomnia.Insomnia", null),
                    ("🗄️ DBeaver", "DBeaver.DBeaver.Community", null),
                    ("🐬 MySQL", "Oracle.MySQL", null),
                    ("🐘 PostgreSQL 16", "PostgreSQL.PostgreSQL.16", null),
                    ("🍃 MongoDB Server", "MongoDB.Server", null),
                    ("🐘 XAMPP", "ApacheFriends.Xampp.8.2", null),
                    ("🦁 Laragon", "LeNgocKhoa.Laragon", null),
                    ("🖥️ Termius", "Termius.Termius", null),
                    ("🖥️ MobaXterm", "Mobatek.MobaXterm", null),
                    ("📝 Sublime Text", "SublimeHQ.SublimeText.4", null),
                    ("☕ IntelliJ IDEA Community", "JetBrains.IntelliJIDEA.Community", null),
                    ("🐍 PyCharm Community", "JetBrains.PyCharm.Community", null),
                    ("🤖 Android Studio", "Google.AndroidStudio", null),
                    ("🎮 Unity Hub", "Unity.UnityHub", null),
                    ("🎮 Godot Engine", "GodotEngine.GodotEngine", null),
                    ("🦈 Wireshark", "WiresharkFoundation.Wireshark", null),
                    ("📦 VirtualBox", "Oracle.VirtualBox", null),
                    ("🔧 CMake", "Kitware.CMake", null),
                    ("📦 Yarn", "Yarn.Yarn", null),
                    ("⚡ Bun", "Oven-sh.Bun", null),
                    ("🦕 Deno", "DenoLand.Deno", null),
                    ("🐘 PHP", "PHP.PHP.8.3", null),
                    ("💎 Ruby", "RubyInstallerTeam.RubyWithDevKit.3.3", null),
                    ("🔑 1Password", "AgileBits.1Password", null),
                    ("⬇️ Internet Download Manager", "Tonec.InternetDownloadManager", null),
                    ("⬇️ Free Download Manager", "SoftDeluxe.FreeDownloadManager", null),
                    ("⬇️ JDownloader", "AppWork.JDownloader", null),
                    ("💾 Rufus", "Rufus.Rufus", null),
                    ("💾 balenaEtcher", "Balena.Etcher", null),
                    ("💾 Ventoy", "Ventoy.Ventoy", null),
                    ("💽 CrystalDiskInfo", "CrystalDewWorld.CrystalDiskInfo", null),
                    ("💽 CrystalDiskMark", "CrystalDewWorld.CrystalDiskMark", null),
                    ("🌡️ HWMonitor", "CPUID.HWMonitor", null),
                    ("🧠 CPU-Z", "CPUID.CPU-Z", null),
                    ("🎮 GPU-Z", "TechPowerUp.GPU-Z", null),
                    ("🌡️ HWiNFO", "REALiX.HWiNFO", null),
                    ("🧹 CCleaner", "Piriform.CCleaner", null),
                    ("🗑️ Revo Uninstaller", "RevoUninstaller.RevoUninstaller", null),
                    ("🗑️ Geek Uninstaller", "GeekUninstaller.GeekUninstaller", null),
                    ("🗑️ Bulk Crap Uninstaller", "Klocman.BulkCrapUninstaller", null),
                    ("🌲 TreeSize Free", "JAMSoftware.TreeSize.Free", null),
                    ("🌲 WinDirStat", "WinDirStat.WinDirStat", null),
                    ("🌲 WizTree", "AntibodySoftware.WizTree", null),
                    ("⌨️ AutoHotkey", "AutoHotkey.AutoHotkey", null),
                    ("🔊 EarTrumpet", "File-New-Project.EarTrumpet", null),
                    ("🔆 Twinkle Tray", "xanderfrangos.twinkletray", null),
                    ("🔎 Flow Launcher", "Flow-Launcher.Flow-Launcher", null),
                    ("📋 Ditto Clipboard", "Ditto.Ditto", null),
                    ("🌙 f.lux", "flux.flux", null),
                    ("🌧️ Rainmeter", "Rainmeter.Rainmeter", null),
                    ("🪟 TranslucentTB", "CharlesMilette.TranslucentTB", null),
                    ("🪟 StartAllBack", "StartIsBack.StartAllBack", null),
                    ("🖱️ Logitech G HUB", "Logitech.GHUB", null),
                    ("🔒 Proton VPN", "Proton.ProtonVPN", null),
                    ("🔒 NordVPN", "NordSecurity.NordVPN", null),
                    ("🔒 ExpressVPN", "ExpressVPN.ExpressVPN", null),
                    ("🔒 WireGuard", "WireGuard.WireGuard", null),
                    ("🔒 OpenVPN Connect", "OpenVPNTechnologies.OpenVPNConnect", null),
                    ("🔒 Tailscale", "Tailscale.Tailscale", null),
                    ("🖥️ TeamViewer", "TeamViewer.TeamViewer", null),
                    ("🎮 Parsec", "Parsec.Parsec", null),
                    ("☀️ Sunshine", "LizardByte.Sunshine", null),
                    ("🌙 Moonlight", "MoonlightGameStreamingProject.Moonlight", null),
                    ("💼 Microsoft Teams", "Microsoft.Teams", null),
                    ("🔐 Signal", "OpenWhisperSystems.Signal", null),
                    ("💬 Element", "Element.Element", null),
                    ("📧 Thunderbird", "Mozilla.Thunderbird", null),
                    ("📧 Outlook", "Microsoft.Outlook", null),
                    ("🗒️ Evernote", "Evernote.Evernote", null),
                    ("🗒️ Joplin", "Joplin.Joplin", null),
                    ("🃏 Anki", "Anki.Anki", null),
                    ("📕 Foxit PDF Reader", "Foxit.FoxitReader", null),
                    ("📕 SumatraPDF", "SumatraPDF.SumatraPDF", null),
                    ("📚 Calibre", "calibre.calibre", null),
                    ("📚 Kindle", "Amazon.Kindle", null),
                    ("🔖 Zotero", "DigitalScholar.Zotero", null),
                    ("📝 MarkText", "MarkText.MarkText", null),
                    ("🎮 GOG Galaxy", "GOG.Galaxy", null),
                    ("🎮 EA App", "ElectronicArts.EADesktop", null),
                    ("🎮 Ubisoft Connect", "Ubisoft.Connect", null),
                    ("🎮 Battle.net", "Blizzard.BattleNet", null),
                    ("⛏️ Minecraft Launcher", "Mojang.MinecraftLauncher", null),
                    ("🎮 Roblox", "Roblox.Roblox", null),
                    ("🔥 MSI Afterburner", "Guru3D.Afterburner", null),
                    ("🎮 Playnite", "Playnite.Playnite", null),
                    ("🎮 Heroic Games Launcher", "HeroicGamesLauncher.HeroicGamesLauncher", null),
                    ("☁️ OneDrive", "Microsoft.OneDrive", null),
                    ("☁️ pCloud Drive", "pCloudAG.pCloudDrive", null),
                    ("🔄 Syncthing", "Syncthing.Syncthing", null),
                    ("💾 Duplicati", "Duplicati.Duplicati", null),
                    ("🤖 ChatGPT", "OpenAI.ChatGPT", null),
                    ("🤖 Claude", "Anthropic.Claude", null),
                    ("🦙 Ollama", "Ollama.Ollama", null),
                    ("🤖 LM Studio", "ElementLabs.LMStudio", null),
                    ("🤖 Jan", "Jan.Jan", null),
                    ("⬇️ yt-dlp", "yt-dlp.yt-dlp", null),
                    ("🎞️ FFmpeg", "Gyan.FFmpeg", null),
                    ("⬇️ 4K Video Downloader", "OpenMedia.4KVideoDownloader", null),
                    ("📞 Viber", "Rakuten.Viber", null),
                    ("🎮 Dolphin Emulator", "DolphinEmulator.Dolphin", null),
                    ("🎮 PCSX2", "PCSX2Team.PCSX2", null),
                    ("🎮 RetroArch", "Libretro.RetroArch", null),
                    ("🎮 Cemu", "Cemu.Cemu", null),
                    ("🎮 DuckStation", "Stenzek.DuckStation", null),
                    ("🎮 ScummVM", "ScummVM.ScummVM", null),
                    ("🎮 DOSBox", "DOSBox.DOSBox", null),
                    ("🎮 Warframe", "DigitalExtremes.Warframe", null),
                    ("🎮 Zwift", "Zwift.Zwift", null),
                    ("🎧 Mumble", "Mumble.Mumble", null),
                    ("💬 Guilded", "Guilded.Guilded", null),
                    ("💻 JetBrains Rider", "JetBrains.Rider", null),
                    ("💻 WebStorm", "JetBrains.WebStorm", null),
                    ("💻 PhpStorm", "JetBrains.PhpStorm", null),
                    ("💻 GoLand", "JetBrains.GoLand", null),
                    ("💻 CLion", "JetBrains.CLion", null),
                    ("💻 DataGrip", "JetBrains.DataGrip", null),
                    ("💻 Eclipse IDE", "EclipseFoundation.Eclipse.Java", null),
                    ("💻 Apache NetBeans", "Apache.NetBeans", null),
                    ("🔌 Arduino IDE", "ArduinoSA.IDE.stable", null),
                    ("🐙 GitKraken", "Axosoft.GitKraken", null),
                    ("🐙 Sourcetree", "Atlassian.Sourcetree", null),
                    ("🐙 TortoiseGit", "TortoiseGit.TortoiseGit", null),
                    ("🐢 TortoiseSVN", "TortoiseSVN.TortoiseSVN", null),
                    ("🔀 WinMerge", "WinMerge.WinMerge", null),
                    ("🔀 Beyond Compare", "ScooterSoftware.BeyondCompare.4", null),
                    ("🔀 Meld", "Meld.Meld", null),
                    ("🗄️ DB Browser for SQLite", "DBBrowserForSQLite.DBBrowserForSQLite", null),
                    ("🗄️ HeidiSQL", "HeidiSQL.HeidiSQL", null),
                    ("🗄️ TablePlus", "TablePlus.TablePlus", null),
                    ("🍃 MongoDB Compass", "MongoDB.Compass.Full", null),
                    ("🐘 pgAdmin", "PostgreSQL.pgAdmin", null),
                    ("🐬 MySQL Workbench", "Oracle.MySQLWorkbench", null),
                    ("☸️ kubectl", "Kubernetes.kubectl", null),
                    ("☸️ Helm", "Helm.Helm", null),
                    ("🏗️ Terraform", "Hashicorp.Terraform", null),
                    ("📦 Vagrant", "Hashicorp.Vagrant", null),
                    ("☁️ AWS CLI", "Amazon.AWSCLI", null),
                    ("☁️ Azure CLI", "Microsoft.AzureCLI", null),
                    ("☁️ Google Cloud SDK", "Google.CloudSDK", null),
                    ("🌐 cloudflared", "Cloudflare.cloudflared", null),
                    ("📤 LocalSend", "LocalSend.LocalSend", null),
                    ("🔒 Cloudflare WARP", "Cloudflare.Warp", null),
                    ("⌨️ Tabby Terminal", "Eugeny.Tabby", null),
                    ("⌨️ Hyper Terminal", "Vercel.Hyper", null),
                    ("⌨️ Alacritty", "Alacritty.Alacritty", null),
                    ("⌨️ WezTerm", "wez.wezterm", null),
                    ("⌨️ ConEmu", "Maximus5.ConEmu", null),
                    ("🖥️ mRemoteNG", "mRemoteNG.mRemoteNG", null),
                    ("🟣 .NET SDK 8", "Microsoft.DotNet.SDK.8", null),
                    ("☕ Eclipse Temurin JDK 21", "EclipseAdoptium.Temurin.21.JDK", null),
                    ("🦀 Scala", "Scala.Scala", null),
                    ("💧 Elixir", "Elixir.Elixir", null),
                    ("🐦 Swift Toolchain", "Swift.Toolchain", null),
                    ("🔢 Julia", "Julialang.Julia", null),
                    ("📊 R", "RProject.R", null),
                    ("🧮 GNU Octave", "GNU.Octave", null),
                    ("🐍 Anaconda", "Anaconda.Anaconda3", null),
                    ("🐍 Miniconda", "Anaconda.Miniconda3", null),
                    ("🐍 Spyder", "Spyder.Spyder", null),
                    ("📊 RStudio", "Posit.RStudio", null),
                    ("📝 Vim", "vim.vim", null),
                    ("📝 Neovim", "Neovim.Neovim", null),
                    ("📝 GNU Emacs", "GNU.Emacs", null),
                    ("📝 Helix Editor", "Helix.Helix", null),
                    ("⚡ Zed Editor", "ZedIndustries.Zed", null),
                    ("📝 Lapce", "Lapce.Lapce", null),
                    ("🎞️ MKVToolNix", "MoritzBunkus.MKVToolNix", null),
                    ("ℹ️ MediaInfo", "MediaArea.MediaInfo", null),
                    ("🏷️ ExifTool", "OliverBetz.ExifTool", null),
                    ("🖼️ ImageMagick", "ImageMagick.ImageMagick", null),
                    ("📷 darktable", "darktable.darktable", null),
                    ("📷 RawTherapee", "RawTherapee.RawTherapee", null),
                    ("🖼️ XnView MP", "XnSoft.XnViewMP", null),
                    ("🖼️ IrfanView", "IrfanSkiljan.IrfanView", null),
                    ("🖼️ FastStone Image Viewer", "FastStone.Viewer", null),
                    ("🖼️ JPEGView", "sylikc.JPEGView", null),
                    ("🖼️ digiKam", "KDE.digiKam", null),
                    ("🎵 AIMP", "AIMP.AIMP", null),
                    ("🎵 Winamp", "Winamp.Winamp", null),
                    ("🎵 Clementine", "Clementine.Clementine", null),
                    ("🎵 Spotube", "KRTirtho.Spotube", null),
                    ("🎵 Deezer", "Deezer.Deezer", null),
                    ("🎵 YouTube Music", "th-ch.YouTubeMusic", null),
                    ("🏷️ Mp3tag", "FlorianHeidenreich.Mp3tag", null),
                    ("🏷️ MusicBrainz Picard", "MusicBrainz.Picard", null),
                    ("🎛️ REAPER", "Cockos.REAPER", null),
                    ("🎹 Cakewalk", "BandLab.Cakewalk", null),
                    ("🎹 LMMS", "LMMS.LMMS", null),
                    ("🎼 MuseScore", "Musescore.Musescore", null),
                    ("🎸 Guitar Pro", "ArobasMusic.GuitarPro.8", null),
                    ("📹 Streamlabs", "Streamlabs.Streamlabs", null),
                    ("📹 Loom", "Loom.Loom", null),
                    ("🎞️ Camtasia", "TechSmith.Camtasia", null),
                    ("🎞️ Filmora", "Wondershare.Filmora", null),
                    ("🎨 Adobe Creative Cloud", "Adobe.CreativeCloud", null),
                    ("📄 Microsoft 365 Office", "Microsoft.Office", null),
                    ("📄 ONLYOFFICE", "ONLYOFFICE.DesktopEditors", null),
                    ("📄 WPS Office", "Kingsoft.WPSOffice", null),
                    ("📕 PDFsam Basic", "PDFsam.PDFsam", null),
                    ("🗒️ Logseq", "Logseq.Logseq", null),
                    ("🗒️ Standard Notes", "StandardNotes.StandardNotes", null),
                    ("🗒️ Simplenote", "Automattic.Simplenote", null),
                    ("🌐 Maxthon", "Maxthon.Maxthon", null),
                    ("🌐 Slimjet", "FlashPeak.Slimjet", null),
                    ("🌐 Pale Moon", "MoonchildProductions.PaleMoon", null),
                    ("🌐 Mullvad Browser", "MullvadVPN.MullvadBrowser", null),
                    ("🦆 DuckDuckGo Browser", "DuckDuckGo.DesktopBrowser", null),
                    ("🌐 Rambox", "Rambox.Rambox", null),
                    ("💬 Franz", "StefanMalzner.Franz", null),
                    ("🛡️ Bitdefender", "Bitdefender.Bitdefender", null),
                    ("🔥 simplewall", "Henry++.simplewall", null),
                    ("🔥 Portmaster", "Safing.Portmaster", null),
                    ("🦈 Nmap", "Insecure.Nmap", null),
                    ("🕷️ Burp Suite Community", "PortSwigger.BurpSuite.Community", null),
                    ("🔑 KeePass", "DominikReichl.KeePass", null),
                    ("🔑 Dashlane", "Dashlane.Dashlane", null),
                    ("🔑 LastPass", "LastPass.LastPass", null),
                    ("🔑 NordPass", "NordSecurity.NordPass", null),
                    ("🔑 Proton Pass", "Proton.ProtonPass", null),
                    ("🔒 VeraCrypt", "IDRIX.VeraCrypt", null),
                    ("🔒 Cryptomator", "Cryptomator.Cryptomator", null),
                    ("🧹 BleachBit", "BleachBit.BleachBit", null),
                    ("🗑️ Eraser", "Eraser.Eraser", null),
                    ("🚀 Autoruns", "Microsoft.Sysinternals.Autoruns", null),
                    ("📊 Process Explorer", "Microsoft.Sysinternals.ProcessExplorer", null),
                    ("📊 Process Monitor", "Microsoft.Sysinternals.ProcessMonitor", null),
                    ("🌐 TCPView", "Microsoft.Sysinternals.TCPView", null),
                    ("🧠 RAMMap", "Microsoft.Sysinternals.RAMMap", null),
                    ("💙 BlueScreenView", "NirSoft.BlueScreenView", null),
                    ("🔌 USBDeview", "NirSoft.USBDeview", null),
                    ("🌐 Advanced IP Scanner", "Famatech.AdvancedIPScanner", null),
                    ("🌐 Angry IP Scanner", "angryziber.AngryIPScanner", null),
                    ("🌐 SoftPerfect Network Scanner", "SoftPerfect.NetworkScanner", null),
                    ("🔎 Listary", "Bopsoft.Listary", null),
                    ("📋 CopyQ", "hluk.CopyQ", null),
                    ("🎞️ ScreenToGif", "NickeManarin.ScreenToGif", null),
                    ("📁 Total Commander", "Ghisler.TotalCommander", null),
                    ("📁 Files", "FilesCommunity.Files", null),
                    ("📁 OneCommander", "MilosParipovic.OneCommander", null),
                    ("🗜️ Bandizip", "Bandisoft.Bandizip", null),
                    ("🗜️ NanaZip", "M2Team.NanaZip", null),
                    ("💾 restic", "restic.restic", null),
                    ("⬇️ Motrix", "agalwood.Motrix", null),
                    ("⬇️ Persepolis Download Manager", "PersepolisDownloadManager.Persepolis", null),
                    ("⬇️ Transmission", "Transmission.Transmission", null),
                    ("⬇️ Deluge", "DelugeTeam.Deluge", null),
                    ("⬇️ FrostWire", "FrostWire.FrostWire", null),
                    ("⬇️ BiglyBT", "BiglySoftware.BiglyBT", null),
                    ("⬇️ Tixati", "Tixati.Tixati", null),
                    ("💬 WeChat", "Tencent.WeChat", null),
                    ("💬 QQ", "Tencent.QQ", null),
                    ("💬 KakaoTalk", "Kakao.KakaoTalk", null),
                    ("🔐 Session", "Session.Session", null),
                    ("🔐 Threema", "Threema.Threema", null),
                    ("💬 Rocket.Chat", "RocketChat.RocketChat", null),
                    ("💬 Zulip", "Zulip.Zulip", null),
                    ("📹 Webex", "Cisco.Webex", null),
                    ("📹 Jitsi Meet", "Jitsi.Meet", null),
                    ("🧊 FreeCAD", "FreeCAD.FreeCAD", null),
                    ("🧊 OpenSCAD", "OpenSCAD.OpenSCAD", null),
                    ("🏠 SketchUp", "Trimble.SketchUp", null),
                    ("🖨️ Ultimaker Cura", "Ultimaker.Cura", null),
                    ("🖨️ PrusaSlicer", "Prusa3D.PrusaSlicer", null),
                    ("🎬 Cinema 4D", "Maxon.Cinema4D", null),
                    ("🗿 ZBrush", "Maxon.ZBrush", null),
                    ("🌌 Stellarium", "Stellarium.Stellarium", null),
                    ("🌍 Celestia", "Celestia.Celestia", null),
                    ("🗺️ QGIS", "OSGeo.QGIS", null),
                    ("🌍 Google Earth Pro", "Google.EarthPro", null),
                    ("🗺️ Marble", "KDE.Marble", null),
                    ("📐 GeoGebra Classic", "GeoGebra.Classic", null),
                    ("🧮 SpeedCrunch", "SpeedCrunch.SpeedCrunch", null),
                    ("₿ Wasabi Wallet", "zkSNACKs.WasabiWallet", null),
                    ("🍓 Raspberry Pi Imager", "RaspberryPiFoundation.RaspberryPiImager", null),
                    ("⌚ Garmin Express", "Garmin.Express", null),
                    ("🖱️ Corsair iCUE", "Corsair.iCUE", null),
                    ("⌨️ SteelSeries GG", "SteelSeries.GG", null),
                    ("🎧 Voicemeeter", "VB-Audio.Voicemeeter", null),
                    ("🖥️ DisplayFusion", "BinaryFortress.DisplayFusion", null),
                    ("📅 Thunderbird Calendar Alternative: Morgen", "Morgen.Morgen", null)
                };
                string wingetPath = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Microsoft", "WindowsApps", "winget.exe");
                bool hasWinget = File.Exists(wingetPath);
                int[] chosen = PickCategorizedApps(apps.Select(a => a.Name).ToList());
                if (chosen.Length == 0) return null;
                string names = string.Join(", ", chosen.Select(i => apps[i].Name));
                if (!Confirm($"تثبيت {chosen.Length} برنامج من مصادرهم الرسمية؟\n{names}",
                             $"Install {chosen.Length} app(s) from their official sources?\n{names}"))
                    return L.Cancelled;
                var results = new List<string>();
                int installStep = 0;
                foreach (int index in chosen)
                {
                    var app = apps[index];
                    ReportProgress(100 * installStep / chosen.Length,
                        L.T($"تثبيت {app.Name} ({installStep + 1}/{chosen.Length})",
                            $"Installing {app.Name} ({installStep + 1}/{chosen.Length})"));
                    installStep++;
                    Log(L.T($"جاري تثبيت {app.Name}...", $"Installing {app.Name}..."));
                    bool installed = false;
                    string lastOutput = "";
                    if (hasWinget)
                    {
                        // Full args first; older winget builds reject some flags
                        // ("invalid format"), so retry with minimal args.
                        foreach (string[] args in new[]
                        {
                            new[] { "install", "--id", app.Id, "-e", "--silent",
                                    "--accept-source-agreements", "--accept-package-agreements" },
                            new[] { "install", "--id", app.Id, "-e" }
                        })
                        {
                            try
                            {
                                lastOutput = await ProcessRunner.RunCaptureAsync(
                                    "winget.exe", args, timeoutSeconds: 1800);
                            }
                            catch (Exception ex) { lastOutput = ex.Message; }
                            installed = lastOutput.Contains("Successfully installed", StringComparison.OrdinalIgnoreCase)
                                        || lastOutput.Contains("already installed", StringComparison.OrdinalIgnoreCase)
                                        || lastOutput.Contains("تم التثبيت بنجاح");
                            if (installed) break;
                        }
                    }
                    if (!installed && app.OfficialUrl != null)
                    {
                        // Self-reliant fallback: download the official installer
                        // directly and launch it — no winget needed.
                        try
                        {
                            string downloads = Path.Combine(
                                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                                "Downloads");
                            Directory.CreateDirectory(downloads);
                            string fileName = string.Concat(app.Name.Where(
                                c => char.IsLetterOrDigit(c) || c == ' ')).Trim()
                                .Replace(" ", "") + "Setup.exe";
                            string dest = Path.Combine(downloads, fileName);
                            Log(L.T($"تنزيل {app.Name} من الموقع الرسمي...",
                                    $"Downloading {app.Name} from the official site..."));
                            using var http = new System.Net.Http.HttpClient();
                            http.Timeout = TimeSpan.FromMinutes(30);
                            byte[] bytes = await http.GetByteArrayAsync(app.OfficialUrl);
                            await File.WriteAllBytesAsync(dest, bytes);
                            ProcessRunner.LaunchInstaller(dest);
                            results.Add(L.T(
                                $"✅ {app.Name}: اتنزّل من الموقع الرسمي وفتح المثبّت — كمّل التثبيت من النافذة.",
                                $"✅ {app.Name}: downloaded from the official site and launched the installer — finish in its window."));
                            continue;
                        }
                        catch (Exception ex)
                        {
                            lastOutput += "\n" + ex.Message;
                        }
                    }
                    results.Add(installed
                        ? $"✅ {app.Name}"
                        : L.T($"⚠️ {app.Name} متثبتش. السبب:\n{lastOutput}",
                              $"⚠️ {app.Name} did not install. Reason:\n{lastOutput}"));
                }
                if (!hasWinget)
                    results.Add(L.T(
                        "ℹ️ winget مش موجود على جهازك، فاستخدمنا التنزيل الرسمي المباشر. لتثبيت winget: ثبّت App Installer من متجر مايكروسوفت.",
                        "ℹ️ winget is missing on this PC, so direct official downloads were used. To get winget, install App Installer from the Microsoft Store."));
                return Lines(results);
            }),

        Tool("🗑️ إلغاء تثبيت برامج", "🗑️ Uninstall apps",
            "إعدادات التطبيقات", "Apps settings",
            () => { ProcessRunner.Launch("ms-settings:appsfeatures"); return Task.FromResult<string?>(null); })
    };

    // ---------------- Utilities ----------------
    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);
    private const uint EsContinuous = 0x80000000;
    private const uint EsSystemRequired = 0x00000001;
    private const uint EsDisplayRequired = 0x00000002;
    private bool _keepAwake;

    private List<ToolItem> UtilityTools() => new()
    {
        Tool("🔐 مولّد كلمات سر قوية", "🔐 Strong password generator",
            "كلمة سر عشوائية آمنة ونسخها", "Secure random password, copied for you",
            () =>
            {
                string? lengthText = AskText("الطول (8-128):", "Length (8-128):", "20");
                if (!int.TryParse(lengthText, out int length) || length < 8 || length > 128)
                    return Task.FromResult<string?>(L.T("⚠️ طول غير صالح.", "⚠️ Invalid length."));
                const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789!@#$%^&*()-_=+";
                string password = string.Create(length, chars, (span, alphabet) =>
                {
                    Span<byte> random = stackalloc byte[128];
                    RandomNumberGenerator.Fill(random);
                    for (int i = 0; i < span.Length; i++)
                        span[i] = alphabet[random[i] % alphabet.Length];
                });
                System.Windows.Clipboard.SetText(password);
                return Task.FromResult<string?>(
                    $"{password}\n\n{L.T("(اتنسخت في الحافظة — احفظها في مدير كلمات سر)", "(copied to clipboard — save it in a password manager)")}");
            }),

        Tool("🔤 Base64: تشفير/فك", "🔤 Base64 encode/decode",
            "تحويل نص من وإلى Base64", "Convert text to and from Base64",
            () =>
            {
                string? input = AskText("النص:", "Text:");
                if (string.IsNullOrEmpty(input)) return Task.FromResult<string?>(null);
                try
                {
                    string decoded = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(input));
                    return Task.FromResult<string?>(
                        $"{L.T("فك التشفير", "Decoded")}:\n{decoded}\n\n" +
                        $"{L.T("تشفير النص نفسه", "Encoding of your text")}:\n{Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(input))}");
                }
                catch
                {
                    return Task.FromResult<string?>(
                        $"{L.T("تشفير Base64", "Base64")}:\n{Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(input))}");
                }
            }),

        Tool("🔑 بصمة نص SHA-256", "🔑 Text SHA-256 hash",
            "بصمة أي نص", "Hash of any text",
            () =>
            {
                string? input = AskText("النص:", "Text:");
                if (input == null) return Task.FromResult<string?>(null);
                string hash = FileTools.Sha256Text(input);
                System.Windows.Clipboard.SetText(hash);
                return Task.FromResult<string?>($"SHA-256\n{hash}\n\n{L.T("(اتنسخت)", "(copied)")}");
            }),

        Tool("☕ إبقاء الجهاز صاحياً", "☕ Keep PC awake",
            "منع النوم وإطفاء الشاشة مؤقتاً", "Temporarily prevent sleep and screen-off",
            () =>
            {
                _keepAwake = !_keepAwake;
                SetThreadExecutionState(_keepAwake
                    ? EsContinuous | EsSystemRequired | EsDisplayRequired
                    : EsContinuous);
                return Task.FromResult<string?>(_keepAwake
                    ? L.T("☕ الجهاز هيفضل صاحي لحد ما تقفل الأداة أو تدوس تاني.",
                          "☕ PC will stay awake until you close the app or toggle this off.")
                    : L.T("✅ رجع وضع النوم الطبيعي.", "✅ Normal sleep behavior restored."));
            }),

        Tool("📸 لقطة شاشة", "📸 Screenshot",
            "أداة قص الشاشة", "Snipping tool",
            () => { ProcessRunner.Launch("ms-screenclip:"); return Task.FromResult<string?>(null); }),

        Tool("🧮 الآلة الحاسبة", "🧮 Calculator",
            "حاسبة الويندوز", "Windows calculator",
            () => { ProcessRunner.Launch("calc.exe"); return Task.FromResult<string?>(null); }),

        Tool("📋 مسح الحافظة", "📋 Clear clipboard",
            "مسح أي حاجة منسوخة (كلمات سر مثلاً)", "Wipe copied content (e.g. passwords)",
            () =>
            {
                System.Windows.Clipboard.Clear();
                return Task.FromResult<string?>(L.T("✅ اتمسحت الحافظة.", "✅ Clipboard cleared."));
            }),

        Tool("⏰ مؤقت إطفاء الجهاز", "⏰ Shutdown timer",
            "إطفاء بعد مدة أو إلغاء المؤقت", "Shut down after a delay, or cancel",
            async () =>
            {
                string? mins = AskText("الإطفاء بعد كام دقيقة؟ (0 للإلغاء)",
                    "Shut down in how many minutes? (0 to cancel)", "60");
                if (!int.TryParse(mins, out int minutes) || minutes < 0 || minutes > 10080)
                    return L.T("⚠️ رقم غير صالح.", "⚠️ Invalid number.");
                if (minutes == 0)
                {
                    await ProcessRunner.RunCaptureAsync("shutdown.exe", new[] { "/a" });
                    return L.T("✅ اتلغى مؤقت الإطفاء.", "✅ Shutdown timer cancelled.");
                }
                if (!Confirm($"الجهاز هيطفي بعد {minutes} دقيقة. متأكد؟",
                             $"The PC will shut down in {minutes} minutes. Sure?"))
                    return L.Cancelled;
                await ProcessRunner.RunCaptureAsync("shutdown.exe",
                    new[] { "/s", "/t", (minutes * 60).ToString() });
                return L.T($"⏰ الإطفاء بعد {minutes} دقيقة. للإلغاء شغل الأداة دي واكتب 0.",
                           $"⏰ Shutdown in {minutes} minutes. Run this tool with 0 to cancel.");
            }),

        Tool("📏 محوّل وحدات", "📏 Unit converter",
            "كيلومتر/ميل، كيلو/رطل، مئوي/فهرنهايت", "km/mi, kg/lb, Celsius/Fahrenheit",
            () =>
            {
                string? input = AskText(
                    "الصيغة: رقم وحدة (مثال: 10 km أو 70 kg أو 30 c)",
                    "Format: number unit (e.g. 10 km, 70 kg, 30 c)", "10 km");
                if (input == null) return Task.FromResult<string?>(null);
                var parts = input.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length != 2 || !double.TryParse(parts[0],
                        System.Globalization.NumberStyles.Any,
                        System.Globalization.CultureInfo.InvariantCulture, out double value))
                    return Task.FromResult<string?>(L.T("⚠️ صيغة غير صالحة.", "⚠️ Invalid format."));
                string result = parts[1].ToLowerInvariant() switch
                {
                    "km" => $"{value} km = {value * 0.621371:N2} mi",
                    "mi" => $"{value} mi = {value * 1.60934:N2} km",
                    "kg" => $"{value} kg = {value * 2.20462:N2} lb",
                    "lb" => $"{value} lb = {value * 0.453592:N2} kg",
                    "c" => $"{value} °C = {value * 9 / 5 + 32:N1} °F",
                    "f" => $"{value} °F = {(value - 32) * 5 / 9:N1} °C",
                    "mb" => $"{value} MB = {value / 1024:N3} GB",
                    "gb" => $"{value} GB = {value * 1024:N0} MB",
                    _ => L.T("⚠️ وحدة غير معروفة (km, mi, kg, lb, c, f, mb, gb)",
                             "⚠️ Unknown unit (km, mi, kg, lb, c, f, mb, gb)")
                };
                return Task.FromResult<string?>(result);
            }),

        Tool("📝 إحصائيات نص", "📝 Text statistics",
            "حروف وكلمات وأسطر", "Characters, words and lines",
            () =>
            {
                string? input = AskText("النص:", "Text:");
                if (input == null) return Task.FromResult<string?>(null);
                int words = input.Split(new[] { ' ', '\n', '\r', '\t' },
                    StringSplitOptions.RemoveEmptyEntries).Length;
                int linesCount = input.Split('\n').Length;
                return Task.FromResult<string?>(
                    $"{L.T("حروف", "Characters")}: {input.Length}\n" +
                    $"{L.T("كلمات", "Words")}: {words}\n" +
                    $"{L.T("أسطر", "Lines")}: {linesCount}");
            })
    };
}
