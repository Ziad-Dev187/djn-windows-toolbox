using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using DjnToolbox.Services;
using Microsoft.Win32;

namespace DjnToolbox;

public partial class MainWindow
{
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
            "مكتبة 1000 برنامج ولعبة حقيقية: ألعاب ومحاكيات وتطوير وتصميم وأمان وذكاء اصطناعي — ابحث واختار كذا واحد مرة واحدة",
            "A library of 1000 real apps & games: gaming, emulators, development, design, security and AI — search and pick several at once",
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
                    ("📅 Thunderbird Calendar Alternative: Morgen", "Morgen.Morgen", null),
                    // Library expansion to 1000 (verified against winget-pkgs)
                    ("📦 Vrew", "VoyagerX.Vrew", null),
                    ("📦 qi", "qilang.qi", null),
                    ("📦 mtracer", "mtracer.mtracer", null),
                    ("📦 Res XResource Manager", "dotnet.ResXResourceManager", null),
                    ("📦 Hardware Visualizer", "shm11C3.HardwareVisualizer", null),
                    ("📦 pdf Filler", "airSlate.pdfFiller", null),
                    ("📦 Browser Wrangler", "DamianH.BrowserWrangler", null),
                    ("📦 Avro", "OmicronLab.Avro", null),
                    ("📦 HEICStudio", "SCSoftware.HEICStudio", null),
                    ("📦 kioku", "misorafa.kioku", null),
                    ("📦 Pretty Mark", "Eagle1.PrettyMark", null),
                    ("📦 Uploader", "WarcraftLogs.Uploader", null),
                    ("📦 Schema Smith", "SchemaSmith.SchemaSmith", null),
                    ("📦 Battery Notifier", "Sandip124.BatteryNotifier", null),
                    ("📦 New Releases CLI", "NewReleases.NewReleasesCLI", null),
                    ("📦 Vortex", "NexusMods.Vortex", null),
                    ("📦 ghq", "x-motemen.ghq", null),
                    ("📦 Porthole", "celloza.Porthole", null),
                    ("📦 Is Ime On", "Hinaser.IsImeOn", null),
                    ("📦 Squad Center", "jmanuelcorral.SquadCenter", null),
                    ("📦 Wake While", "AbdallahElbatal.WakeWhile", null),
                    ("📦 Pretty Re Mark", "DerellLicht.PrettyReMark", null),
                    ("📦 Polyv Director", "Polyv.PolyvDirector", null),
                    ("📦 Hopsan", "LinkopingUniversity.Hopsan", null),
                    ("📦 CLI", "Sirstrap.CLI", null),
                    ("📦 Eyes And Ears", "FediMust.EyesAndEars", null),
                    ("📦 Worktree Manager", "guoyongchang.WorktreeManager", null),
                    ("📦 Az Pin", "KimDim.AzPin", null),
                    ("📦 Newzen Launcher", "NewzenMC.NewzenLauncher", null),
                    ("📦 Hubble", "BenHolmes.Hubble", null),
                    ("📦 suside", "zeankundev.suside", null),
                    ("📦 Eclipse", "EclipseFoundation.Eclipse", null),
                    ("📦 Cmd Pal Capacities", "VectorRilke.CmdPal-Capacities", null),
                    ("📦 Two Nav Land", "CompeGPS.TwoNavLand", null),
                    ("📦 Dogu", "Otakora.Dogu", null),
                    ("📦 Santui", "sonyarianto.Santui", null),
                    ("📦 Encore", "lilcham1.Encore", null),
                    ("📦 Desktop App", "RescueTime.DesktopApp", null),
                    ("📦 NRootx64", "Andrea.NRootx64", null),
                    ("📦 Input Typerfor Command Palette", "CoreyHayward.InputTyperforCommandPalette", null),
                    ("📦 Taskmgr Player", "svr2kos2.TaskmgrPlayer", null),
                    ("📦 Jam Taba", "elieserdejesus.JamTaba", null),
                    ("📦 Free Video Editor", "AhmedRagab.FreeVideoEditor", null),
                    ("📦 HOSMeeting", "Eumenes.HOSMeeting", null),
                    ("📦 Const API", "llxisdsh.ConstAPI", null),
                    ("📦 Syntro Send", "SyntroSend.SyntroSend", null),
                    ("📦 Impactor", "CLARATION.Impactor", null),
                    ("📦 Astragal", "Cyberneura.Astragal", null),
                    ("📦 mpv CI", "mpv-player.mpv-CI", null),
                    ("📦 Pix Pin", "PixPin.PixPin", null),
                    ("📦 Qt Mesh Editor", "FernandoTonon.QtMeshEditor", null),
                    ("📦 Quinjet", "Pulkitxm.Quinjet", null),
                    ("📦 config file validator", "Boeing.config-file-validator", null),
                    ("📦 Magic Box", "CodeMiracle.MagicBox", null),
                    ("📦 Desktop App", "Filemail.DesktopApp", null),
                    ("📦 Biostar Agent", "timeware.BiostarAgent", null),
                    ("📦 Promptly Hash", "Draconequus.PromptlyHash", null),
                    ("📦 i VCam", "e2eSoft.iVCam", null),
                    ("📦 unifocl", "KinichiAnjuMakino.unifocl", null),
                    ("📦 One Xray", "YuanDevLLC.OneXray", null),
                    ("📦 poi", "poooi.poi", null),
                    ("📦 Net Time", "MarkGriffiths.NetTime", null),
                    ("📦 Ad Guard", "AdGuard.AdGuard", null),
                    ("📦 mods", "panjie.mods", null),
                    ("📦 myna", "jpalaniselvam.myna", null),
                    ("📦 Worldof Workflows PE", "WorldofWorkflows.WorldofWorkflowsPE", null),
                    ("📦 Botim", "Algento.Botim", null),
                    ("📦 hjonkcli", "suletta.hjonkcli", null),
                    ("📦 kontext", "orbatschow.kontext", null),
                    ("📦 Remote Helper App", "EvgenyCherpak.RemoteHelperApp", null),
                    ("📦 Strata Manager", "hongfaqiu.StrataManager", null),
                    ("📦 Zenith Filer", "sulkyjp.ZenithFiler", null),
                    ("📦 BYOB", "Berkeley.BYOB", null),
                    ("📦 Token Dashboard", "Arylmera.TokenDashboard", null),
                    ("📦 Arctype", "Arctype.Arctype", null),
                    ("📦 Sharp Shell", "dwmkerr.SharpShell", null),
                    ("📦 Build Iso", "BuildIso.BuildIso", null),
                    ("📦 User", "UniversalDsc.User", null),
                    ("📦 Karuzip", "Karuzip.Karuzip", null),
                    ("📦 fs2020 livery manager", "DavidWheatley.fs2020-livery-manager", null),
                    ("📦 Color Control", "Maassoft.ColorControl", null),
                    ("📦 VPin Commander", "JeromeHerrman.VPinCommander", null),
                    ("📦 MPLABXC16CCompiler", "Microchip.MPLABXC16CCompiler", null),
                    ("📦 Bubble", "RedCactus.Bubble", null),
                    ("📦 Hite Pai6", "HiteVision.HitePai6", null),
                    ("📦 prime95", "mersenne.prime95", null),
                    ("📦 GARbro", "morkt.GARbro", null),
                    ("📦 Dual Universe", "Novaquark.DualUniverse", null),
                    ("📦 Filegram Desktop", "Filegram.FilegramDesktop", null),
                    ("📦 Githical", "Essenciary.Githical", null),
                    ("📦 Callai", "YuniqueUnic.Callai", null),
                    ("📦 Messenger X", "jimicze.MessengerX", null),
                    ("📦 e IDSigner2", "VandenBroele.eIDSigner2", null),
                    ("📦 Key Tree", "JJong177.KeyTree", null),
                    ("📦 Universalx86Tuning Utility", "JamesCJ60.Universalx86TuningUtility", null),
                    ("📦 Cumulus MX", "CumulusMX.CumulusMX", null),
                    ("📦 NOWTVPlayer", "NOWTV.NOWTVPlayer", null),
                    ("📦 Ax", "Webrandt.Ax", null),
                    ("📦 Gnoll Hack", "Hyvanmielenpelitry.GnollHack", null),
                    ("📦 k10s", "dumkin.k10s", null),
                    ("📦 CASecure Browser", "CAI.CASecureBrowser", null),
                    ("📦 Incipit", "caelyreth.Incipit", null),
                    ("📦 YTDownload", "JoeyG.YTDownload", null),
                    ("📦 Simply Fortran", "Approximatrix.SimplyFortran", null),
                    ("📦 Maze Launcher", "wanou067.MazeLauncher", null),
                    ("📦 Insta Rec", "Sora-bluesky.InstaRec", null),
                    ("📦 Git Hub Stars AI Tools", "xingranya.GitHub-Stars-AI-Tools", null),
                    ("📦 Multi MC", "MultiMC.MultiMC", null),
                    ("📦 CF", "WowUp.CF", null),
                    ("📦 Inspect", "InspectDevTools.Inspect", null),
                    ("📦 Linkr UI", "SantaCruzSoftware.LinkrUI", null),
                    ("📦 Aonsoku", "VictorAlves.Aonsoku", null),
                    ("📦 Data Maskit", "xiaYuTian11.DataMaskit", null),
                    ("📦 Cofre De Senhas", "dcCarreto.CofreDeSenhas", null),
                    ("📦 GTKSharpfor Dot Net", "Mono.GTKSharpforDotNet", null),
                    ("📦 electerm", "electerm.electerm", null),
                    ("📦 RAMKeeper", "ashishpatel26.RAMKeeper", null),
                    ("📦 Shortcut Forge", "kipergrof.ShortcutForge", null),
                    ("📦 All In One Messenger Hub", "Trinavo.AllInOneMessengerHub", null),
                    ("📦 Print Bridge", "BrightKitchen.PrintBridge", null),
                    ("📦 Music Player", "Tenpi.MusicPlayer", null),
                    ("📦 Forgevena", "RohitKumarNaidu.Forgevena", null),
                    ("📦 Primecount", "Primecount.Primecount", null),
                    ("📦 Ping ID", "PingIdentity.PingID", null),
                    ("📦 Ren Py SDK", "RenPy.RenPySDK", null),
                    ("📦 Quick Switch", "JoyHak.QuickSwitch", null),
                    ("📦 Capto", "Elwina.Capto", null),
                    ("📦 Qualica", "QualicaGmbH.Qualica", null),
                    ("📦 Focus Mode", "ChenYuan.FocusMode", null),
                    ("📦 Veeam Agent", "Veeam.VeeamAgent", null),
                    ("📦 Altus", "AmanHarwara.Altus", null),
                    ("📦 WSA Next", "wesmar.WSA-Next", null),
                    ("📦 3DNew Era AI", "LeandroFerreira.3DNewEraAI", null),
                    ("📦 Forkgram", "Forkgram.Forkgram", null),
                    ("📦 FCEUX", "FCEUX.FCEUX", null),
                    ("📦 CLI", "Dashlane.CLI", null),
                    ("📦 kochmorse", "hmatuschek.kochmorse", null),
                    ("📦 Jpegoptim", "TimoKokkonen.Jpegoptim", null),
                    ("📦 Creator Companion", "VRChat.CreatorCompanion", null),
                    ("📦 Get My IP", "Timthreetwelve.GetMyIP", null),
                    ("📦 dotcheck", "flyflippy.dotcheck", null),
                    ("📦 Paradox Launcher", "ParadoxInteractive.ParadoxLauncher", null),
                    ("📦 Api Post", "Apipost.ApiPost", null),
                    ("📦 Risen3D", "DRDTeam.Risen3D", null),
                    ("📦 ao", "klaussinani.ao", null),
                    ("📦 Download Manager", "Soniczac7.DownloadManager", null),
                    ("📦 Weatherbot", "ManticoreSoftware.Weatherbot", null),
                    ("📦 Mcl Launcher", "Objz.MclLauncher", null),
                    ("📦 unigo", "SnowdreamTech.unigo", null),
                    ("📦 One Plan For Project", "OnePlan.OnePlanForProject", null),
                    ("📦 autotitle", "mydehq.autotitle", null),
                    ("📦 Movie Cat", "ABCx3.MovieCat", null),
                    ("📦 stackless", "stackless.stackless", null),
                    ("📦 Black Berry Backup Extractor", "ReincubateLtd.BlackBerryBackupExtractor", null),
                    ("📦 SSHCopy ID", "axeprpr.SSHCopyID", null),
                    ("📦 IJe", "IJe.IJe", null),
                    ("📦 QSpectrum Analyzer", "MichalKrenek.QSpectrumAnalyzer", null),
                    ("📦 Basilisk", "BasiliskQuest.Basilisk", null),
                    ("📦 Diodos", "Devi766.Diodos", null),
                    ("📦 Nighthawk", "TarakSharma.Nighthawk", null),
                    ("📦 Emilia", "Kajitsy.Emilia", null),
                    ("📦 Chickenwing", "Chyckenwing.Chickenwing", null),
                    ("📦 Movavi360Video Editor", "Movavi.Movavi360VideoEditor", null),
                    ("📦 e Machine Shop", "eMachineShop.eMachineShop", null),
                    ("📦 Lua Tools", "LuaTools.LuaTools", null),
                    ("📦 Deltempo", "Beso1227.Deltempo", null),
                    ("📦 Argus", "Ray-lea.Argus", null),
                    ("📦 Polyphone", "DavyTriponney.Polyphone", null),
                    ("📦 Quick Clipboard", "MoSheng.QuickClipboard", null),
                    ("📦 Transit", "TransitAISoftware.Transit", null),
                    ("📦 Resurrector", "Yanother.Resurrector", null),
                    ("📦 Droid Cam", "dev47apps.DroidCam", null),
                    ("📦 SAKLite", "BNotK.SAKLite", null),
                    ("📦 Atlaya View", "Morfyuum.AtlayaView", null),
                    ("📦 Mark Go", "quietseek.MarkGo", null),
                    ("📦 OSArmor", "NoVirusThanks.OSArmor", null),
                    ("📦 CLI", "Fastly.CLI", null),
                    ("📦 Open Logi", "AprilNEA.OpenLogi", null),
                    ("📦 flyctl", "Fly-io.flyctl", null),
                    ("📦 ytt", "Carvel.ytt", null),
                    ("📦 Macronaut", "Macronaut.Macronaut", null),
                    ("📦 Open Ua Explorer", "sanny32.OpenUaExplorer", null),
                    ("📦 agent lsp", "BlackwellSystems.agent-lsp", null),
                    ("📦 Kazumi", "Predidit.Kazumi", null),
                    ("📦 Bluebook", "JohnnyTech.Bluebook", null),
                    ("📦 Mini Bar", "AceisX.MiniBar", null),
                    ("📦 Win Nc", "Dunes.WinNc", null),
                    ("📦 Glass Cannon", "ChristianAviBulan.GlassCannon", null),
                    ("📦 Driver Easy", "Easeware.DriverEasy", null),
                    ("📦 Farside", "dandandujie.Farside", null),
                    ("📦 Defang", "DefangLabs.Defang", null),
                    ("📦 Mailwing", "Mailwing.Mailwing", null),
                    ("📦 Git Pin", "zhangtony239.GitPin", null),
                    ("📦 jreleaser", "JReleaser.jreleaser", null),
                    ("📦 Mendeley Reference Manager", "Elsevier.MendeleyReferenceManager", null),
                    ("📦 upcloud cli", "UpCloud.upcloud-cli", null),
                    ("📦 Relative", "SparksCommunications.Relative", null),
                    ("📦 Omap Revit Plugin", "ovital.OmapRevitPlugin", null),
                    ("📦 Hoppscotch", "hoppscotch.Hoppscotch", null),
                    ("📦 Turbo VNC", "VirtualGL.TurboVNC", null),
                    ("📦 Uni Rhy", "Coooolfan.UniRhy", null),
                    ("📦 Baemin Order", "WoowaBrothersCorp.BaeminOrder", null),
                    ("📦 Atlantis Word Processor", "AWP.AtlantisWordProcessor", null),
                    ("📦 dbxignore", "kiloscheffer.dbxignore", null),
                    ("📦 YAPA2", "YetAnotherPomodoroApp.YAPA2", null),
                    ("📦 Cosmos DBExplorer", "SachaBruttin.CosmosDBExplorer", null),
                    ("📦 labctl", "RodolphoBrock.labctl", null),
                    ("📦 Snow App", "MayDay.SnowApp", null),
                    ("📦 Flex Whiteboard", "Pathway.FlexWhiteboard", null),
                    ("📦 mytools osint", "Azizbek16l.mytools-osint", null),
                    ("📦 Spelunky Classic", "Mossmouth.SpelunkyClassic", null),
                    ("📦 yyz Tools", "yyzTools.yyzTools", null),
                    ("📦 Kitemaker", "Kitemaker.Kitemaker", null),
                    ("📦 XWindows", "tomrsae.XWindows", null),
                    ("📦 Power user", "Power-user.Power-user", null),
                    ("📦 Micronode", "Noderr.Micronode", null),
                    ("📦 die cli", "leandrofariasldf.die-cli", null),
                    ("📦 HIKARI FIELD CLIENT", "HIKARI-FIELD.HIKARI-FIELD-CLIENT", null),
                    ("📦 Perry", "PerryTS.Perry", null),
                    ("📦 I2PEasy Install Bundle", "i2p.I2PEasyInstallBundle", null),
                    ("📦 Outline Manager", "Jigsaw.OutlineManager", null),
                    ("📦 Oculus", "Meta.Oculus", null),
                    ("📦 dbc", "TomasBruckner.dbc", null),
                    ("📦 QPrompt", "Cuperino.QPrompt", null),
                    ("📦 Neverball", "Neverball.Neverball", null),
                    ("📦 SM64Star Display", "aglab2.SM64StarDisplay", null),
                    ("📦 justray", "luynrs.justray", null),
                    ("📦 Quick Explorer", "biondi53.QuickExplorer", null),
                    ("📦 Suwayomi Server", "Suwayomi.Suwayomi-Server", null),
                    ("📦 Wave Subs", "JiesiMa.WaveSubs", null),
                    ("📦 Programmers Notepad", "SimonSteele.ProgrammersNotepad", null),
                    ("📦 Dyad", "Dyad.Dyad", null),
                    ("📦 gn text", "sappho192.gn-text", null),
                    ("📦 Prometheus", "Mouseww.Prometheus", null),
                    ("📦 DBT", "DuxburySystems.DBT", null),
                    ("📦 Terragrunt", "Gruntwork.Terragrunt", null),
                    ("📦 Payhere Seller", "payhereinc.PayhereSeller", null),
                    ("📦 libusb win32", "mcuee.libusb-win32", null),
                    ("📦 Kubri", "Kubri.Kubri", null),
                    ("📦 OCCT", "OCBase.OCCT", null),
                    ("📦 NTLite", "Nlitesoft.NTLite", null),
                    ("📦 Servant Voice", "ServantVoice.ServantVoice", null),
                    ("📦 Kinship", "Andekan.Kinship", null),
                    ("📦 Octopus", "BESTRUI.Octopus", null),
                    ("📦 8051Disassembler", "SpiceLogic.8051Disassembler", null),
                    ("📦 MDBAdmin", "MarcielDegasperi.MDBAdmin", null),
                    ("📦 Heta Compiler", "HetaProject.HetaCompiler", null),
                    ("📦 Vita3K", "Vita3K.Vita3K", null),
                    ("📦 MPC BE", "MPC-BE.MPC-BE", null),
                    ("📦 Steam Gauge", "Aureliolo.SteamGauge", null),
                    ("📦 Softspoken", "RiverEdgeVentures.Softspoken", null),
                    ("📦 uxplay", "leapbtw.uxplay", null),
                    ("📦 Go Type", "P1NK0.GoType", null),
                    ("📦 kekulen i2p chat", "wipedlifepotato.kekulen-i2p-chat", null),
                    ("📦 Wifi Mouse Server", "VividDesigns.WifiMouseServer", null),
                    ("📦 Daou Messenger", "DaouTech.DaouMessenger", null),
                    ("📦 Bforartists", "Bforartists.Bforartists", null),
                    ("📦 DCSWorld Open Beta", "EagleDynamics.DCSWorldOpenBeta", null),
                    ("📦 oh my dot", "PatrickMatthiesen.oh-my-dot", null),
                    ("📦 youtube dl gui", "StefanLobbenmeier.youtube-dl-gui", null),
                    ("📦 Soul Stack", "SoulsGuild.SoulStack", null),
                    ("📦 ngraph gtk", "htrb.ngraph-gtk", null),
                    ("📦 x IMU3GUI", "xioTechnologies.x-IMU3GUI", null),
                    ("📦 Haima Cloud", "HaimaCloud.HaimaCloud", null),
                    ("📦 Fast Gestures", "ZhaoKeli.FastGestures", null),
                    ("📦 Brokkr Flash", "Gabriel2392.BrokkrFlash", null),
                    ("📦 Open Work", "DifferentAI.OpenWork", null),
                    ("📦 sad", "ms-jpq.sad", null),
                    ("📦 Port Killfor Command Palette", "JasonTiw.PortKillforCommandPalette", null),
                    ("📦 Quality Scaler Go", "Ling0727.QualityScalerGo", null),
                    ("📦 Autrix", "TAPATCH.Autrix", null),
                    ("📦 Notepad Lite", "LBSong.NotepadLite", null),
                    ("📦 libsrt", "Haivision.libsrt", null),
                    ("📦 HMPraxis", "RbDevOps.HMPraxis", null),
                    ("📦 Webots", "Cyberbotics.Webots", null),
                    ("📦 Open Deck", "nekename.OpenDeck", null),
                    ("📦 mnemo", "lemueldls.mnemo", null),
                    ("📦 Pin Point", "AB0WV.PinPoint", null),
                    ("📦 BKStudy Desk", "xeroz369.BKStudyDesk", null),
                    ("📦 Winpinator", "LukaszSwiszcz.Winpinator", null),
                    ("📦 SPlayer", "imsyy.SPlayer", null),
                    ("📦 Cortex Code", "Snowflake.CortexCode", null),
                    ("📦 tetr", "osk.tetr", null),
                    ("📦 fresh editor", "sinelaw.fresh-editor", null),
                    ("📦 Podcast Soundboard", "AlexanderPaterson.PodcastSoundboard", null),
                    ("📦 Spectronaut", "Biognosys.Spectronaut", null),
                    ("📦 Universal ADBDriver", "ClockworkMod.UniversalADBDriver", null),
                    ("📦 Insta Share", "BenQ.InstaShare", null),
                    ("📦 Certimate", "usual2970.Certimate", null),
                    ("📦 Ya ND", "NDBlist.YaND", null),
                    ("📦 AO3Fetch", "legowerewolf.AO3Fetch", null),
                    ("📦 rumdl", "rvben.rumdl", null),
                    ("📦 Tabulens", "Tabulens.Tabulens", null),
                    ("📦 Live Split", "LiveSplit.LiveSplit", null),
                    ("📦 Snap4Arduino", "BernatRomagosa.Snap4Arduino", null),
                    ("📦 Scrib Desktop", "BeeswaxPat.ScribDesktop", null),
                    ("📦 Kite", "NGLSL.Kite", null),
                    ("📦 Quark", "NishkalKashyap.Quark", null),
                    ("📦 SIV", "RayHinchliffe.SIV", null),
                    ("📦 ALCOM", "anatawa12.ALCOM", null),
                    ("📦 GPUpad", "houmain.GPUpad", null),
                    ("📦 Reg Alyzer", "SaferNetworking.RegAlyzer", null),
                    ("📦 Rubberduck", "Rubberduck.Rubberduck", null),
                    ("📦 Alias GUI", "Gary-zy.AliasGUI", null),
                    ("📦 svtplay dl", "spaam.svtplay-dl", null),
                    ("📦 easy WSL", "RedCodeLabs.easyWSL", null),
                    ("📦 lockbox", "noguia.lockbox", null),
                    ("📦 chough", "hyperpuncher.chough", null),
                    ("📦 EVKey", "lamquangminh.EVKey", null),
                    ("📦 Sniptool", "Sniptool.Sniptool", null),
                    ("📦 NETwork Manager", "BornToBeRoot.NETworkManager", null),
                    ("📦 Fx Sound", "FxSound.FxSound", null),
                    ("📦 com", "atagon.com", null),
                    ("📦 Folder Size Explorer", "Bazwise.FolderSizeExplorer", null),
                    ("📦 Install Mate", "Tarma.InstallMate", null),
                    ("📦 Portlight", "Tudiapps.Portlight", null),
                    ("📦 Windows Autoclicker", "TMHSDigital.WindowsAutoclicker", null),
                    ("📦 Langdock", "Langdock.Langdock", null),
                    ("📦 Win Weather", "carlgustavh.WinWeather", null),
                    ("📦 Qian Ji", "LiTang.QianJi", null),
                    ("📦 cs script", "oleg-shilo.cs-script", null),
                    ("📦 Neuron", "NeuronWorkspace.Neuron", null),
                    ("📦 Limoni Voice", "Thebanri.LimoniVoice", null),
                    ("📦 dlss swapper", "beeradmoore.dlss-swapper", null),
                    ("📦 Crypto Vault", "tarunharitas.CryptoVault", null),
                    ("📦 Bg Stats Companion", "mvpoftheleague.BgStatsCompanion", null),
                    ("📦 Git Switch Branch", "VadimKholodilo.GitSwitchBranch", null),
                    ("📦 Local", "Flywheel.Local", null),
                    ("📦 Net Optimizer", "WebMinds.NetOptimizer", null),
                    ("📦 Omp Manager", "marlocarlo.OmpManager", null),
                    ("📦 Bespoke Synth", "BespokeSynth.BespokeSynth", null),
                    ("📦 MDXNotes", "maqibin.MDXNotes", null),
                    ("📦 Win Get Scout", "Harder.WinGetScout", null),
                    ("📦 Zeno", "aletheics.Zeno", null),
                    ("📦 AINEPaint", "StudioAINE.AINEPaint", null),
                    ("📦 Graphics Driver", "DisplayLink.GraphicsDriver", null),
                    ("📦 Dev Finder", "StormShynn.DevFinder", null),
                    ("📦 Ceiling", "tsouth89.Ceiling", null),
                    ("📦 X1Control Panel", "Swiftpoint.X1ControlPanel", null),
                    ("📦 Plex HTPC", "Plex.PlexHTPC", null),
                    ("📦 GDMan", "gdman.GDMan", null),
                    ("📦 Blocks", "DelphiBlocks.Blocks", null),
                    ("📦 Http Watch", "Neumetrix.HttpWatch", null),
                    ("📦 Oberon Remote", "SamsidParty.OberonRemote", null),
                    ("📦 Parq Forge", "humbinal.ParqForge", null),
                    ("📦 Servi Sign", "NHI.ServiSign", null),
                    ("📦 zcode switch", "pjpv.zcode-switch", null),
                    ("📦 Teconmoon Wii VCInjector", "piratesephiroth.TeconmoonWiiVCInjector", null),
                    ("📦 Wiremux", "Wiremux.Wiremux", null),
                    ("📦 Hamster Base", "HamsterBase.HamsterBase", null),
                    ("📦 Henkan", "kaanreal.Henkan", null),
                    ("📦 NSClient", "Mickem.NSClient", null),
                    ("📦 Aplexica", "Aplexica.Aplexica", null),
                    ("📦 Any TXTSearcher", "AnyTXT.AnyTXTSearcher", null),
                    ("📦 Rubick", "Rubick.Rubick", null),
                    ("📦 DRGXPCalculator", "gandeladri.DRGXPCalculator", null),
                    ("📦 Nokia SPMIDIPlayer", "Andrelouis.NokiaSPMIDIPlayer", null),
                    ("📦 Arma3Sync", "SonsofExiled.Arma3Sync", null),
                    ("📦 Clipboard Fusion", "BinaryFortress.ClipboardFusion", null),
                    ("📦 Bloret Launcher", "Bloret.BloretLauncher", null),
                    ("📦 MOOGH", "MOOGH.MOOGH", null),
                    ("📦 Netron", "LutzRoeder.Netron", null),
                    ("📦 tldv", "tldx.tldv", null),
                    ("📦 q Flipper", "FlipperDevicesInc.qFlipper", null),
                    ("📦 Ime Keys For US", "tsuchim.ImeKeysForUS", null),
                    ("📦 Cocos Dashboard", "Cocos.CocosDashboard", null),
                    ("📦 Xecrets Cli", "Axantum.XecretsCli", null),
                    ("📦 deja vu", "vshulcz.deja-vu", null),
                    ("📦 Oh Hai Browser", "LucasReade.OhHaiBrowser", null),
                    ("📦 Elite Dangerous Market Connector", "EDCD.EliteDangerousMarketConnector", null),
                    ("📦 tcmd", "JPSoft.tcmd", null),
                    ("📦 Loom", "Loomd.Loom", null),
                    ("📦 Monghoul", "Monghoul.Monghoul", null),
                    ("📦 Get Hardware Info", "nvluan3.GetHardwareInfo", null),
                    ("📦 Key Prank", "hakjav.KeyPrank", null),
                    ("📦 Filen cli", "FilenCloud.Filen-cli", null),
                    ("📦 Click To Reel", "ClickToReel.ClickToReel", null),
                    ("📦 q View", "jurplel.qView", null),
                    ("📦 awem", "mantougg.awem", null),
                    ("📦 Dynamore", "NuwanWimalasena.Dynamore", null),
                    ("📦 Ini Translator", "IniTranslator.IniTranslator", null),
                    ("📦 davmail", "mguessan.davmail", null),
                    ("📦 Soulseek Qt", "Soulseek.SoulseekQt", null),
                    ("📦 Compute A Fan", "LorenCookCompany.Compute-A-Fan", null),
                    ("📦 Command Code Go Manager", "learningdog1.CommandCodeGoManager", null),
                    ("📦 anyvm", "anyvm-org.anyvm", null),
                    ("📦 Step Mania", "StepMania.StepMania", null),
                    ("📦 Arc", "Quadren.Arc", null),
                    ("📦 ENO M", "Cteros.ENO-M", null),
                    ("📦 KPOS", "RT3M1S.KPOS", null),
                    ("📦 minder", "mindersec.minder", null),
                    ("📦 Cliamp", "Bjarneo.Cliamp", null),
                    ("📦 fswatch", "emcrisostomo.fswatch", null),
                    ("📦 Klip", "PoBruno.Klip", null),
                    ("📦 Gbx Dump", "ElectronX.GbxDump", null),
                    ("📦 Corkscrew", "androidWG.Corkscrew", null),
                    ("📦 mdbook mermaid", "badboy.mdbook-mermaid", null),
                    ("📦 Ski Free", "ChrisPirih.SkiFree", null),
                    ("📦 Assessment Disaggregation", "tazzben.Assessment-Disaggregation", null),
                    ("📦 Git Fiend", "TobySuggate.GitFiend", null),
                    ("📦 Addin", "Egnyte.Addin", null),
                    ("📦 easy install", "easy-install.easy-install", null),
                    ("📦 Hash Calculator", "Yubsoft.HashCalculator", null),
                    ("📦 Pik Pak", "PIKCLOUD.PikPak", null),
                    ("📦 MSIWrapper", "EXEMSI.MSIWrapper", null),
                    ("📦 samp", "SampTeam.samp", null),
                    ("📦 Procore Drive", "Procore.ProcoreDrive", null),
                    ("📦 Cloudya", "NFON.Cloudya", null),
                    ("📦 Scribe Hold", "SolimarkLLC.ScribeHold", null),
                    ("📦 duf", "muesli.duf", null),
                    ("📦 Pritunl Client", "Pritunl.PritunlClient", null),
                    ("📦 houdoku", "xgi.houdoku", null),
                    ("📦 Pi hole client", "tsutsu3.Pi-hole-client", null),
                    ("📦 CLI", "MangoDisk.CLI", null),
                    ("📦 Net Assistant", "SunJary.NetAssistant", null),
                    ("📦 cron", "cuong21951.cron", null),
                    ("📦 Windows Hello Fix", "Shivu516.WindowsHelloFix", null),
                    ("📦 Open TAP", "Keysight.OpenTAP", null),
                    ("📦 Motion Pro", "ArrayNetworks.MotionPro", null),
                    ("📦 scrcpygui", "pizi.scrcpygui", null),
                    ("📦 gswatcher", "lxndr.gswatcher", null),
                    ("📦 Classic Volume Mixer", "PopeenCom.ClassicVolumeMixer", null),
                    ("📦 Base Master", "WilsonGlasser.BaseMaster", null),
                    ("📦 Auto Wiki Browser", "WikimediaProject.AutoWikiBrowser", null),
                    ("📦 Force Bind IP", "ForceBindIP.ForceBindIP", null),
                    ("📦 memo Q", "memoQ.memoQ", null),
                    ("📦 Omega", "CathedralOS.Omega", null),
                    ("📦 Autodesk Access", "Autodesk.AutodeskAccess", null),
                    ("📦 rgbart", "MidnightLayers.rgbart", null),
                    ("📦 UDSClient", "VirtualCable.UDSClient", null),
                    ("📦 Featherweight", "dreamtheater484.Featherweight", null),
                    ("📦 G14Control V2", "AlexRedden.G14ControlV2", null),
                    ("📦 Nitrokey App", "NitrokeyGmbH.Nitrokey-App", null),
                    ("📦 Flexoptix App", "Flexoptix.FlexoptixApp", null),
                    ("📦 antimicrox", "AntiMicroX.antimicrox", null),
                    ("📦 Log Looker", "PsyChonek.LogLooker", null),
                    ("📦 sipgatesoftphone", "sipgate.sipgatesoftphone", null),
                    ("📦 Status", "Status.Status", null),
                    ("📦 Rune Lite", "RuneLite.RuneLite", null),
                    ("📦 Muse Hub", "Muse.MuseHub", null),
                    ("📦 Tray QS", "PatrickMenne.TrayQS", null),
                    ("📦 Remote App Tool", "KimKnight.RemoteAppTool", null),
                    ("📦 Open BVE", "leezer3.OpenBVE", null),
                    ("📦 LDView", "TravisCobbs.LDView", null),
                    ("📦 cpod", "z-------------.cpod", null),
                    ("📦 LBRY", "LBRY.LBRY", null),
                    ("📦 Easy Tier", "EasyTier.EasyTier", null),
                    ("📦 Alien FXTools", "T-Troll.AlienFXTools", null),
                    ("📦 TRACE", "ransh2014.TRACE", null),
                    ("📦 Notify Cli", "Zxilly.NotifyCli", null),
                    ("📦 Sublime Merge", "SublimeHQ.SublimeMerge", null),
                    ("📦 Wolfram Engine", "WolframResearch.WolframEngine", null),
                    ("📦 Embrava Connect", "EmbravaPtyLtd.EmbravaConnect", null),
                    ("📦 dpgk", "shibadogcap.dpgk", null),
                    ("📦 Qt Term TCP", "JohnWiseman.QtTermTCP", null),
                    ("📦 Ultra Explorer", "SudoRahman.UltraExplorer", null),
                    ("📦 Tea Client", "TeaSpeak.TeaClient", null),
                    ("📦 Download Format", "JakubFribl.DownloadFormat", null),
                    ("📦 Driver Store Explorer", "lostindark.DriverStoreExplorer", null),
                    ("📦 which", "allankoechke.which", null),
                    ("📦 rust secrets", "edenian-prince.rust-secrets", null),
                    ("📦 Veyon", "VeyonSolutions.Veyon", null),
                    ("📦 Beyond Compare", "ScooterSoftware.BeyondCompare", null),
                    ("📦 Pomatez", "Zidoro.Pomatez", null),
                    ("📦 libvips", "libvips.libvips", null),
                    ("📦 Nova", "Jasmine.Nova", null),
                    ("📦 Spriggit", "MutagenModding.Spriggit", null),
                    ("📦 Venera Next", "CyrilPeng.VeneraNext", null),
                    ("📦 lific", "VoidNullable.lific", null),
                    ("📦 Steps", "Amluto.Steps", null),
                    ("📦 ACDSee", "ACDSystems.ACDSee", null),
                    ("📦 K8", "LilBuba.K8", null),
                    ("📦 boostnote", "boostio.boostnote", null),
                    ("📦 Mukwa", "Wakunguma.Mukwa", null),
                    ("📦 Ultra Star World Party", "UltraStarEspana.UltraStarWorldParty", null),
                    ("📦 Py Py", "PyPy.PyPy", null),
                    ("📦 Constly", "RunTheWall.Constly", null),
                    ("📦 Hollama", "FernandoMaclen.Hollama", null),
                    ("📦 CLI", "InternetData.CLI", null),
                    ("📦 Ultimate Vocal Remover", "Anjok07.UltimateVocalRemover", null),
                    ("📦 PC GINA", "Groeneveld-BEKA.PC-GINA", null),
                    ("📦 Tofu", "OpenTofu.Tofu", null),
                    ("📦 Authentic", "Altova.Authentic", null),
                    ("📦 Resonance", "DBMobile.Resonance", null),
                    ("📦 Global Relay", "GlobalRelay.GlobalRelay", null),
                    ("📦 Rad Pdf", "RedSoftware.RadPdf", null),
                    ("📦 Ry Tune X", "Rayen.RyTuneX", null),
                    ("📦 Ajax Desktop", "Ajax.AjaxDesktop", null),
                    ("📦 Open Cohost", "plynte-labs.OpenCohost", null),
                    ("📦 AUDACSystem Manager", "PVS.AUDACSystemManager", null),
                    ("📦 Petapeta", "daruyanagi.Petapeta", null),
                    ("📦 slickcmd", "johnlng.slickcmd", null),
                    ("📦 Yealink USBConnect", "Yealink.YealinkUSBConnect", null),
                    ("📦 Newsletter CLI", "Loickal.NewsletterCLI", null),
                    ("📦 Maxisnap", "BroadfieldNetworks.Maxisnap", null),
                    ("📦 Unvanquished", "Unvanquished.Unvanquished", null),
                    ("📦 Codex Tweaks", "CodexTweaks.CodexTweaks", null),
                    // Library expansion (verified against winget-pkgs)
                    ("🌐 Microsoft Edge", "Microsoft.Edge", null),
                    ("🌐 Zen Browser", "Zen-Team.Zen-Browser", null),
                    ("💬 TeamSpeak", "TeamSpeakSystems.TeamSpeakClient", null),
                    ("💬 Betterbird", "Betterbird.Betterbird", null),
                    ("🎬 mpv", "mpv.net", null),
                    ("🎬 SMPlayer", "SMPlayer.SMPlayer", null),
                    ("🎬 Jellyfin Media Player", "Jellyfin.JellyfinMediaPlayer", null),
                    ("🎥 OpenShot", "OpenShot.OpenShot", null),
                    ("📸 Flameshot", "Flameshot.Flameshot", null),
                    ("💻 Atom", "GitHub.Atom", null),
                    ("🐙 Fork", "Fork.Fork", null),
                    ("🎯 .NET SDK 9", "Microsoft.DotNet.SDK.9", null),
                    ("🐳 Podman", "RedHat.Podman", null),
                    ("📮 Bruno", "Bruno.Bruno", null),
                    ("📄 PDF24 Creator", "geeksoftwareGmbH.PDF24Creator", null),
                    ("☁️ Sync", "Sync.Sync", null),
                    ("☁️ Proton Drive", "Proton.ProtonDrive", null),
                    ("🔐 Mullvad VPN", "MullvadVPN.MullvadVPN", null),
                    ("🔐 Windscribe", "Windscribe.Windscribe", null),
                    ("🔐 GlassWire", "GlassWire.GlassWire", null),
                    ("🕹️ PPSSPP", "PPSSPPTeam.PPSSPP", null),
                    ("🕹️ BizHawk", "TASEmulators.BizHawk", null),
                    ("⬇️ aria2", "aria2.aria2", null),
                    ("🔎 PowerToys Run Alternative: Wox", "Wox.Wox", null),
                    ("🧰 Speccy", "Piriform.Speccy", null),
                    ("🧰 SyncBackFree", "2BrightSparks.SyncBackFree", null),
                    ("🧰 AOMEI Backupper", "AOMEI.Backupper", null),
                    ("🧊 Fusion 360", "Autodesk.Fusion", null),
                    ("🧊 Bambu Studio", "Bambulab.Bambustudio", null),
                    ("₿ Electrum", "Electrum.Electrum", null),
                    ("💰 TradingView", "TradingView.TradingViewDesktop", null),
                    ("🎧 Voicemeeter Potato", "VB-Audio.Voicemeeter.Potato", null),
                    ("⌨️ Power Automate", "Microsoft.PowerAutomateDesktop", null),
                    ("⌨️ Espanso", "Espanso.Espanso", null),
                    ("📅 Todoist", "Doist.Todoist", null),
                    ("💬 Discord PTB", "Discord.Discord.PTB", null),
                    ("💬 Discord Canary", "Discord.Discord.Canary", null),
                    ("💬 Beeper", "Beeper.Beeper", null),
                    ("💬 Ferdium", "Ferdium.Ferdium", null),
                    ("🎬 GOM Player", "GOMLab.GOMPlayer", null),
                    ("🎵 Dopamine", "Digimezzo.Dopamine", null),
                    ("🎨 Clip Studio Paint", "Celsys.ClipStudioPaint", null),
                    ("📸 Snagit", "TechSmith.Snagit", null),
                    ("💻 IntelliJ IDEA", "JetBrains.IntelliJIDEA.Ultimate", null),
                    ("💻 PyCharm", "JetBrains.PyCharm.Professional", null),
                    ("🐙 GitExtensions", "GitExtensionsTeam.GitExtensions", null),
                    ("🦀 Zig", "zig.zig", null),
                    ("🦀 Erlang", "Erlang.ErlangOTP", null),
                    ("☁️ Pulumi", "Pulumi.Pulumi", null),
                    ("☁️ Minikube", "Kubernetes.minikube", null),
                    ("☁️ Lens", "Mirantis.Lens", null),
                    ("🗄️ PostgreSQL", "PostgreSQL.PostgreSQL", null),
                    ("🗄️ MariaDB", "MariaDB.Server", null),
                    ("🗄️ Redis", "Redis.Redis", null),
                    ("🗄️ SQL Server Express", "Microsoft.SQLServer.2022.Express", null),
                    ("📝 Scrivener", "LiteratureAndLatte.Scrivener", null),
                    ("📝 iA Writer", "iA.iAWriter", null),
                    ("📄 PDF-XChange Editor", "TrackerSoftware.PDF-XChangeEditor", null),
                    ("☁️ iCloud", "Apple.iCloud", null),
                    ("☁️ Nextcloud", "Nextcloud.NextcloudDesktop", null),
                    ("☁️ ownCloud", "ownCloud.ownCloudDesktop", null),
                    ("🔐 RoboForm", "SiberSystems.RoboForm", null),
                    ("🔐 PIA VPN", "PrivateInternetAccess.PrivateInternetAccess", null),
                    ("🔐 Surfshark", "Surfshark.Surfshark", null),
                    ("🔐 CyberGhost", "CyberGhost.CyberGhost", null),
                    ("🔐 IPVanish", "IPVanish.IPVanish", null),
                    ("🎮 Origin", "ElectronicArts.Origin", null),
                    ("🎮 Rockstar Games Launcher", "RockstarGames.Launcher", null),
                    ("🎮 Amazon Games", "Amazon.Games", null),
                    ("🕹️ melonDS", "melonDS.melonDS", null),
                    ("🕹️ Xenia", "Xenia.Xenia", null),
                    ("🗜️ 360 Zip", "360.360Zip", null),
                    ("🧰 BGInfo", "Microsoft.Sysinternals.BGInfo", null),
                    ("🧰 ZoomIt", "Microsoft.Sysinternals.ZoomIt", null),
                    ("🧰 ModernFlyouts", "ModernFlyouts.ModernFlyouts", null),
                    ("🧰 ExplorerPatcher", "valinet.ExplorerPatcher", null),
                    ("🧰 Windhawk", "RamenSoftware.Windhawk", null),
                    ("🧰 Lively Wallpaper", "rocksdanister.LivelyWallpaper", null),
                    ("🤖 Perplexity", "Perplexity.Perplexity", null),
                    ("🤖 Poe", "Quora.Poe", null),
                    ("🔬 Tracker", "OpenSourcePhysics.Tracker", null),
                    ("💰 GnuCash", "GnuCash.GnuCash", null),
                    ("⌨️ SharpKeys", "RandyRants.SharpKeys", null),
                    ("💬 Mattermost", "Mattermost.MattermostDesktop", null),
                    ("🎬 Haruna", "KDE.Haruna", null),
                    ("🎵 Elisa", "KDE.Elisa", null),
                    ("🎵 Quod Libet", "QuodLibet.QuodLibet", null),
                    ("🎵 Deadbeef", "DeaDBeeF.DeaDBeeF", null),
                    ("🎥 Natron", "Natron.Natron", null),
                    ("🎨 MyPaint", "MyPaint.MyPaint", null),
                    ("📸 Ksnip", "ksnip.ksnip", null),
                    ("💻 Micro", "zyedidia.micro", null),
                    ("💻 Pulsar", "Pulsar-Edit.Pulsar", null),
                    ("🐙 Lazygit", "JesseDuffield.lazygit", null),
                    ("🐙 GitDelta", "dandavison.delta", null),
                    ("🦀 Gleam", "Gleam.Gleam", null),
                    ("🦀 Crystal", "CrystalLang.Crystal", null),
                    ("☁️ Packer", "Hashicorp.Packer", null),
                    ("☁️ Consul", "Hashicorp.Consul", null),
                    ("☁️ Vault", "Hashicorp.Vault", null),
                    ("☁️ Nomad", "Hashicorp.Nomad", null),
                    ("🗄️ DuckDB", "DuckDB.cli", null),
                    ("🗄️ SurrealDB", "SurrealDB.SurrealDB", null),
                    ("📝 AppFlowy", "AppFlowy.AppFlowy", null),
                    ("📄 PDF Arranger", "PDFArranger.PDFArranger", null),
                    ("☁️ Seafile", "Seafile.Seafile", null),
                    ("🔐 Proton Mail", "Proton.ProtonMail", null),
                    ("🕹️ DOSBox-X", "joncampbell123.DOSBox-X", null),
                    ("⬇️ Tribler", "Tribler.Tribler", null),
                    ("🗜️ 7-Zip ZS", "mcmilk.7zip-zstd", null),
                    ("🧰 Sysinternals Suite", "Microsoft.Sysinternals.Suite", null),
                    ("🧰 O&O ShutUp10", "OO-Software.ShutUp10", null),
                    ("🤖 Tabby", "TabbyML.Tabby", null),
                    ("🧊 SolveSpace", "SolveSpace.SolveSpace", null),
                    ("🔬 Avogadro", "Avogadro.Avogadro", null),
                    ("💰 HomeBank", "HomeBank.HomeBank", null),
                    ("💰 Skrooge", "KDE.Skrooge", null),
                    ("🧠 RemNote", "RemNote.RemNote", null),
                    ("🧰 Windows Copilot", "Microsoft.Copilot", null),
                    ("💻 GitHub CLI", "GitHub.cli", null),
                    ("💻 GitLab CLI", "GLab.GLab", null),
                    ("☁️ ngrok", "Ngrok.Ngrok", null),
                    ("☁️ ZeroTier", "ZeroTier.ZeroTierOne", null),
                    ("🔐 OpenVPN", "OpenVPNTechnologies.OpenVPN", null),
                    ("🌐 Fiddler", "Telerik.Fiddler.Classic", null),
                    ("🌐 mitmproxy", "mitmproxy.mitmproxy", null),
                    ("🔐 OWASP ZAP", "ZAP.ZAP", null),
                    ("🧰 QuickLook", "QL-Win.QuickLook", null),
                    ("🧰 Directory Opus", "GPSoftware.DirectoryOpus", null),
                    ("☁️ AxCrypt", "AxCrypt.AxCrypt", null),
                    ("🖱️ Mouse Without Borders", "Microsoft.MouseWithoutBorders", null),
                    ("⌨️ ShareMouse", "BartelsMedia.ShareMouse", null),
                    ("📱 scrcpy", "Genymobile.scrcpy", null),
                    ("📱 Android Platform Tools", "Google.PlatformTools", null),
                    ("📱 KDE Connect", "KDE.KDEConnect", null),
                    ("🧰 Sizer", "BrianApps.Sizer", null),
                    ("🧰 WindowManager", "DeskSoft.WindowManager", null),
                    ("🧰 AquaSnap", "NurgoSoftware.AquaSnap", null),
                    ("🧰 Groupy", "Stardock.Groupy", null),
                    ("🧰 Fences", "Stardock.Fences", null),
                    ("🧰 Start11", "Stardock.Start11", null),
                    ("🧰 Nexus Dock", "WinStep.Nexus", null),
                    ("🧰 Sidebar Diagnostics", "ArcadeRenegade.SidebarDiagnostics", null),
                    ("🧰 UltraMon", "RealtimeSoft.UltraMon", null),
                    ("🧰 Monitorian", "emoacht.Monitorian", null),
                    ("🧰 Dimmer", "NelsonPires.Dimmer", null)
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
                            int exitCode = -1;
                            try
                            {
                                (exitCode, lastOutput) =
                                    await ProcessRunner.RunCaptureWithExitAsync(
                                        "winget.exe", args, timeoutSeconds: 1800);
                            }
                            catch (Exception ex) { lastOutput = ex.Message; }
                            // Judge by exit code, not by winget's message
                            // text, which changes with the Windows language.
                            // 0 = installed. -1978335189 (0x8A15002B) =
                            // already installed, no newer version applies.
                            installed = exitCode == 0 || exitCode == -1978335189;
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
                            using var response = await http.GetAsync(app.OfficialUrl,
                                System.Net.Http.HttpCompletionOption.ResponseHeadersRead);
                            response.EnsureSuccessStatusCode();
                            await using (var file = File.Create(dest))
                                await response.Content.CopyToAsync(file);
                            // Known publishers for the direct-download
                            // fallback; the signature must match before
                            // anything is launched.
                            string? publisher = app.Id switch
                            {
                                "Google.Chrome" => "Google",
                                "Mozilla.Firefox" => "Mozilla",
                                "Brave.Brave" => "Brave",
                                "Microsoft.VisualStudioCode" => "Microsoft",
                                "Telegram.TelegramDesktop" => "Telegram",
                                "Discord.Discord" => "Discord",
                                "Zoom.Zoom" => "Zoom",
                                "Valve.Steam" => "Valve",
                                _ => null
                            };
                            ProcessRunner.LaunchInstaller(dest, publisher);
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

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);
    private const uint EsContinuous = 0x80000000;
    private const uint EsSystemRequired = 0x00000001;
    private const uint EsDisplayRequired = 0x00000002;
    private bool _keepAwake;

    private List<ToolItem> UtilityTools() => new()
    {
        Tool("🔔 فحص التحديثات عند التشغيل", "🔔 Update check on startup",
            "عند الفتح، دجن بيسأل GitHub عن إصدار جديد — شغّله أو اقفله",
            "On launch Djn asks GitHub about a new version — turn it on or off",
            () =>
            {
                bool enable = Confirm(
                    _checkUpdatesOnStartup
                        ? "فحص التحديثات عند التشغيل شغال. إيقافه؟ (زرار فحص التحديثات اليدوي هيفضل شغال)"
                        : "فحص التحديثات عند التشغيل مقفول. تشغيله؟",
                    _checkUpdatesOnStartup
                        ? "The startup update check is on. Turn it off? (The manual check button keeps working)"
                        : "The startup update check is off. Turn it on?");
                if (!enable) return Task.FromResult<string?>(L.Cancelled);
                _checkUpdatesOnStartup = !_checkUpdatesOnStartup;
                SaveSettings();
                return Task.FromResult<string?>(_checkUpdatesOnStartup
                    ? L.T("✅ فحص التحديثات عند التشغيل شغال.",
                          "✅ Startup update check is on.")
                    : L.T("✅ فحص التحديثات عند التشغيل مقفول. مش هنتصل بـGitHub عند الفتح.",
                          "✅ Startup update check is off. No GitHub request on launch."));
            }),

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
