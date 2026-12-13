using DjnToolbox.Services;
using Microsoft.Win32;

namespace DjnToolbox;

/// <summary>Beast gaming system (admin): break Windows performance
/// limits, cut latency, unlock CPU/GPU headroom. Every change is a
/// reversible toggle; overclocking is opt-in with explicit warnings
/// and a one-click reset.</summary>
public partial class MainWindow
{
    private static void SetReg(RegistryHive hive, string key,
        string value, int data)
    {
        using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
        using var sub = baseKey.CreateSubKey(key);
        sub.SetValue(value, data, RegistryValueKind.DWord);
    }

    private List<ToolItem> GamingTools() => new()
    {
        Tool("👹 وضع الوحش: كسر حدود الأداء", "👹 Beast mode: break performance limits",
            "كل تعديلات الأداء القصوى في ضغطة واحدة (مسؤول)",
            "Every max-performance tweak in one click (admin)",
            async () =>
            {
                if (!SystemInfo.IsAdministrator()) return L.NeedAdmin;
                if (!Confirm(
                        "تفعيل وضع الوحش؟ هيطبق: أولوية ألعاب قصوى، إيقاف خنق الشبكة والطاقة، إيقاف تسجيل الخلفية، فك ركن الأنوية، وأدنى حالة معالج 100%. كلها قابلة للاسترجاع من أدواتها.",
                        "Enable Beast mode? Applies: max game priority, no network/power throttling, no background recording, core unparking, 100% minimum CPU state. All reversible from their own tools."))
                    return L.Cancelled;
                return await Task.Run(async () =>
                {
                    // Game priority + responsiveness
                    SetReg(RegistryHive.LocalMachine,
                        @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile",
                        "SystemResponsiveness", 0);
                    SetReg(RegistryHive.LocalMachine,
                        @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile",
                        "NetworkThrottlingIndex", unchecked((int)0xFFFFFFFF));
                    SetReg(RegistryHive.LocalMachine,
                        @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games",
                        "GPU Priority", 8);
                    SetReg(RegistryHive.LocalMachine,
                        @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games",
                        "Priority", 6);
                    SetReg(RegistryHive.LocalMachine,
                        @"SYSTEM\CurrentControlSet\Control\PriorityControl",
                        "Win32PrioritySeparation", 0x26);
                    // No background recording / Game DVR
                    SetReg(RegistryHive.CurrentUser,
                        @"System\GameConfigStore", "GameDVR_Enabled", 0);
                    SetReg(RegistryHive.LocalMachine,
                        @"SOFTWARE\Policies\Microsoft\Windows\GameDVR",
                        "AllowGameDVR", 0);
                    // Power: no throttling, cores unparked, min state 100%
                    SetReg(RegistryHive.LocalMachine,
                        @"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling",
                        "PowerThrottlingOff", 1);
                    await ProcessRunner.RunCaptureAsync("powercfg.exe", new[]
                    {
                        "/setacvalueindex", "scheme_current", "sub_processor",
                        "CPMINCORES", "100"
                    });
                    await ProcessRunner.RunCaptureAsync("powercfg.exe", new[]
                    {
                        "/setacvalueindex", "scheme_current", "sub_processor",
                        "PROCTHROTTLEMIN", "100"
                    });
                    await ProcessRunner.RunCaptureAsync("powercfg.exe", new[]
                    {
                        "/setactive", "scheme_current"
                    });
                    return L.T("👹 وضع الوحش شغال. أعد التشغيل لأقصى تأثير، واستمتع بكل فريم.",
                               "👹 Beast mode on. Restart for full effect, and enjoy every frame.");
                });
            }),

        Tweak("🎥", "إيقاف تسجيل الخلفية Game DVR", "Disable Game DVR recording",
            "منع الويندوز من التسجيل أثناء اللعب وتحرير أداء",
            "Stop Windows recording while you play, freeing performance",
            RegistryHive.CurrentUser, @"System\GameConfigStore",
            "GameDVR_Enabled", 0, 1),
        Tweak("🖥️", "إيقاف تحسينات ملء الشاشة", "Disable fullscreen optimizations",
            "ملء شاشة حقيقي بتأخير أقل في الألعاب القديمة والتنافسية",
            "True exclusive fullscreen with lower latency",
            RegistryHive.CurrentUser, @"System\GameConfigStore",
            "GameDVR_FSEBehaviorMode", 2, 0),
        Tweak("🌐", "كسر خنق الشبكة", "Break network throttling",
            "إلغاء حد الويندوز لسرعة الشبكة أثناء الوسائط والألعاب",
            "Remove Windows network speed cap during media and games",
            RegistryHive.LocalMachine,
            @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile",
            "NetworkThrottlingIndex", unchecked((int)0xFFFFFFFF), 10),
        Tweak("⚡", "استجابة نظام قصوى", "Maximum system responsiveness",
            "حجز 0% من المعالج لمهام الخلفية أثناء اللعب",
            "Reserve 0% CPU for background tasks while gaming",
            RegistryHive.LocalMachine,
            @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile",
            "SystemResponsiveness", 0, 20),
        Tweak("🎯", "أولوية واجهة قصوى", "Foreground priority boost",
            "أقوى جدولة معالج للبرنامج اللي قدامك (اللعبة)",
            "Strongest CPU scheduling for the foreground app (the game)",
            RegistryHive.LocalMachine,
            @"SYSTEM\CurrentControlSet\Control\PriorityControl",
            "Win32PrioritySeparation", 0x26, 2),

        Tool("🧠 فك ركن أنوية المعالج", "🧠 Unpark CPU cores",
            "كل الأنوية صاحية وجاهزة، من غير نوم (مسؤول)",
            "All cores awake and ready, none sleeping (admin)",
            async () =>
            {
                if (!SystemInfo.IsAdministrator()) return L.NeedAdmin;
                bool unpark = Confirm("فك ركن كل الأنوية؟ (لا = رجوع للافتراضي)",
                                      "Unpark all cores? (No = back to default)");
                await ProcessRunner.RunCaptureAsync("powercfg.exe", new[]
                {
                    "/setacvalueindex", "scheme_current", "sub_processor",
                    "CPMINCORES", unpark ? "100" : "10"
                });
                await ProcessRunner.RunCaptureAsync("powercfg.exe",
                    new[] { "/setactive", "scheme_current" });
                return unpark
                    ? L.T("🧠 كل الأنوية صاحية.", "🧠 All cores unparked.")
                    : L.T("🧠 رجع ركن الأنوية للافتراضي.", "🧠 Core parking back to default.");
            }),

        Tool("🔥 أدنى حالة معالج 100%", "🔥 Minimum CPU state 100%",
            "المعالج على أقصى تردد دايماً، من غير هبوط (مسؤول)",
            "CPU pinned at max frequency, no downclocking (admin)",
            async () =>
            {
                if (!SystemInfo.IsAdministrator()) return L.NeedAdmin;
                bool pin = Confirm("تثبيت المعالج على 100%؟ هيستهلك طاقة وحرارة أكتر. (لا = افتراضي)",
                                   "Pin CPU at 100%? More power and heat. (No = default)");
                await ProcessRunner.RunCaptureAsync("powercfg.exe", new[]
                {
                    "/setacvalueindex", "scheme_current", "sub_processor",
                    "PROCTHROTTLEMIN", pin ? "100" : "5"
                });
                await ProcessRunner.RunCaptureAsync("powercfg.exe",
                    new[] { "/setactive", "scheme_current" });
                return pin
                    ? L.T("🔥 المعالج مثبت على أقصى تردد.", "🔥 CPU pinned at max frequency.")
                    : L.T("🔥 رجعت حالة المعالج للافتراضي.", "🔥 CPU state back to default.");
            }),

        Tool("🔌 إيقاف توفير طاقة USB وPCIe", "🔌 Disable USB/PCIe power saving",
            "منع نوم منافذ USB وكارت الشاشة أثناء اللعب (مسؤول)",
            "Stop USB ports and GPU link sleeping mid-game (admin)",
            async () =>
            {
                if (!SystemInfo.IsAdministrator()) return L.NeedAdmin;
                bool off = Confirm("إيقاف توفير طاقة USB وPCIe؟ (لا = تفعيله)",
                                   "Disable USB/PCIe power saving? (No = enable it)");
                await ProcessRunner.RunCaptureAsync("powercfg.exe", new[]
                {
                    "/setacvalueindex", "scheme_current",
                    "2a737441-1930-4402-8d77-b2bebba308a3",
                    "48e6b7a6-50f5-4782-a5d4-53bb8f07e226", off ? "0" : "1"
                });
                await ProcessRunner.RunCaptureAsync("powercfg.exe", new[]
                {
                    "/setacvalueindex", "scheme_current",
                    "501a4d13-42af-4429-9fd1-a8218c268e20",
                    "ee12f906-d277-404b-b6da-e5fa1a576df5", off ? "0" : "1"
                });
                await ProcessRunner.RunCaptureAsync("powercfg.exe",
                    new[] { "/setactive", "scheme_current" });
                return off
                    ? L.T("🔌 توفير طاقة USB وPCIe وقف.", "🔌 USB/PCIe power saving off.")
                    : L.T("🔌 توفير الطاقة رجع.", "🔌 Power saving back on.");
            }),

        Tool("⏱️ إيقاف Dynamic Tick", "⏱️ Disable Dynamic Tick",
            "مؤقت نظام ثابت لتأخير أقل وثبات فريمات (مسؤول، إعادة تشغيل)",
            "Fixed system timer for lower latency and steadier frames (admin, restart)",
            async () =>
            {
                if (!SystemInfo.IsAdministrator()) return L.NeedAdmin;
                bool off = Confirm("إيقاف Dynamic Tick؟ يحتاج إعادة تشغيل. (لا = تفعيله)",
                                   "Disable Dynamic Tick? Restart required. (No = enable it)");
                await ProcessRunner.RunCaptureAsync("bcdedit.exe",
                    new[] { "/set", "disabledynamictick", off ? "yes" : "no" });
                return off
                    ? L.T("⏱️ Dynamic Tick وقف. أعد التشغيل.", "⏱️ Dynamic Tick off. Restart now.")
                    : L.T("⏱️ Dynamic Tick رجع. أعد التشغيل.", "⏱️ Dynamic Tick back on. Restart now.");
            }),

        Tool("🚀 كسر سرعة كارت NVIDIA", "🚀 NVIDIA GPU overclock",
            "تثبيت تردد الكارت على أقصى Boost رسمي (مسؤول)",
            "Lock GPU clocks at maximum official Boost (admin)",
            async () =>
            {
                if (!SystemInfo.IsAdministrator()) return L.NeedAdmin;
                if (!Confirm(
                        "⚠️ كسر سرعة: هيتثبت تردد كارت NVIDIA على أقصى Boost. حرارة واستهلاك أعلى، وراقب الحرارة. الاسترجاع بأداة إعادة ضبط الكارت. متأكد؟",
                        "⚠️ Overclock: locks your NVIDIA GPU at max Boost. More heat and power; watch temperatures. Reset with the GPU reset tool. Sure?"))
                    return L.Cancelled;
                try
                {
                    string max = await ProcessRunner.RunCaptureAsync(
                        "nvidia-smi.exe",
                        new[] { "--query-gpu=clocks.max.graphics",
                                "--format=csv,noheader,nounits" });
                    string mhz = max.Split('\n')[0].Trim();
                    if (!int.TryParse(mhz, out int clock) || clock <= 0)
                        return L.T("ما لقيتش كارت NVIDIA أو تعريفه.",
                                   "No NVIDIA GPU or driver found.");
                    await ProcessRunner.RunCaptureAsync("nvidia-smi.exe",
                        new[] { "-lgc", $"{clock},{clock}" });
                    await ProcessRunner.RunCaptureAsync("nvidia-smi.exe",
                        new[] { "-pl", "999" });
                    return L.T($"🚀 الكارت مثبت على {clock} MHz أقصى Boost. راقب الحرارة!",
                               $"🚀 GPU locked at {clock} MHz max Boost. Watch temperatures!");
                }
                catch
                {
                    return L.T("ما لقيتش كارت NVIDIA أو تعريفه.",
                               "No NVIDIA GPU or driver found.");
                }
            }),

        Tool("↩️ إعادة ضبط كارت NVIDIA", "↩️ Reset NVIDIA GPU clocks",
            "رجوع التردد وحد الطاقة للافتراضي الآمن (مسؤول)",
            "Back to safe default clocks and power limit (admin)",
            async () =>
            {
                if (!SystemInfo.IsAdministrator()) return L.NeedAdmin;
                try
                {
                    await ProcessRunner.RunCaptureAsync("nvidia-smi.exe",
                        new[] { "-rgc" });
                    await ProcessRunner.RunCaptureAsync("nvidia-smi.exe",
                        new[] { "-pl", "0" });
                    return L.T("↩️ الكارت رجع للافتراضي الآمن.",
                               "↩️ GPU back to safe defaults.");
                }
                catch
                {
                    return L.T("ما لقيتش كارت NVIDIA أو تعريفه.",
                               "No NVIDIA GPU or driver found.");
                }
            }),
    };
}
