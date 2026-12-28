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

    private static async Task<bool> RunChecked(string exe, string[] args)
    {
        var (exitCode, _) = await ProcessRunner.RunCaptureWithExitAsync(exe, args);
        return exitCode == 0;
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
                    bool powerOk = true;
                    foreach (string mode in new[] { "/setacvalueindex", "/setdcvalueindex" })
                    {
                        powerOk &= await RunChecked("powercfg.exe", new[]
                        {
                            mode, "scheme_current", "sub_processor",
                            "CPMINCORES", "100"
                        });
                        powerOk &= await RunChecked("powercfg.exe", new[]
                        {
                            mode, "scheme_current", "sub_processor",
                            "PROCTHROTTLEMIN", "100"
                        });
                    }
                    powerOk &= await RunChecked("powercfg.exe",
                        new[] { "/setactive", "scheme_current" });
                    return powerOk
                        ? L.T("👹 وضع الوحش شغال. أعد التشغيل لأقصى تأثير، واستمتع بكل فريم.",
                              "👹 Beast mode on. Restart for full effect, and enjoy every frame.")
                        : L.T("⚠️ تعديلات الريجستري اتطبقت، لكن بعض إعدادات الطاقة اترفضت على الجهاز ده.",
                              "⚠️ Registry tweaks applied, but some power settings were refused on this machine.");
                });
            }),

        Tweak("🎥", "إيقاف تسجيل الخلفية Game DVR", "Disable Game DVR recording",
            "منع الويندوز من التسجيل أثناء اللعب وتحرير أداء",
            "Stop Windows recording while you play, freeing performance",
            RegistryHive.CurrentUser, @"System\GameConfigStore",
            "GameDVR_Enabled", 0, 1),
        Tweak("🎥", "إيقاف Game DVR على مستوى النظام", "Disable system-wide Game DVR",
            "منع التسجيل الخلفي بسياسة النظام",
            "Block background recording by system policy",
            RegistryHive.LocalMachine,
            @"SOFTWARE\Policies\Microsoft\Windows\GameDVR",
            "AllowGameDVR", 0, 1),
        Tweak("🎮", "أولوية مهام الألعاب", "Game task priority",
            "أولوية جدولة قصوى لمهام الألعاب",
            "Maximum scheduling priority for game tasks",
            RegistryHive.LocalMachine,
            @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games",
            "Priority", 6, 2),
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
                int pick = PickOneFromList("ركن أنوية المعالج:", "CPU core parking:",
                    new List<string> { L.T("فك ركن كل الأنوية", "Unpark all cores"),
                                       L.T("رجوع للافتراضي", "Back to default") });
                if (pick < 0) return L.Cancelled;
                bool unpark = pick == 0;
                bool ok = true;
                foreach (string mode in new[] { "/setacvalueindex", "/setdcvalueindex" })
                    ok &= await RunChecked("powercfg.exe", new[]
                    {
                        mode, "scheme_current", "sub_processor",
                        "CPMINCORES", unpark ? "100" : "10"
                    });
                ok &= await RunChecked("powercfg.exe",
                    new[] { "/setactive", "scheme_current" });
                if (!ok) return L.T("⚠️ إعداد الطاقة اترفض على الجهاز ده.",
                                    "⚠️ The power setting was refused on this machine.");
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
                int pick = PickOneFromList(
                    "أدنى حالة معالج (100% طاقة وحرارة أكتر):",
                    "Minimum CPU state (100% uses more power and heat):",
                    new List<string> { L.T("تثبيت على 100%", "Pin at 100%"),
                                       L.T("رجوع للافتراضي", "Back to default") });
                if (pick < 0) return L.Cancelled;
                bool pin = pick == 0;
                bool ok = true;
                foreach (string mode in new[] { "/setacvalueindex", "/setdcvalueindex" })
                    ok &= await RunChecked("powercfg.exe", new[]
                    {
                        mode, "scheme_current", "sub_processor",
                        "PROCTHROTTLEMIN", pin ? "100" : "5"
                    });
                ok &= await RunChecked("powercfg.exe",
                    new[] { "/setactive", "scheme_current" });
                if (!ok) return L.T("⚠️ إعداد الطاقة اترفض على الجهاز ده.",
                                    "⚠️ The power setting was refused on this machine.");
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
                int pick = PickOneFromList("توفير طاقة USB وPCIe:", "USB/PCIe power saving:",
                    new List<string> { L.T("إيقافه", "Disable it"),
                                       L.T("تفعيله", "Enable it") });
                if (pick < 0) return L.Cancelled;
                bool off = pick == 0;
                bool ok = true;
                foreach (string mode in new[] { "/setacvalueindex", "/setdcvalueindex" })
                {
                    ok &= await RunChecked("powercfg.exe", new[]
                    {
                        mode, "scheme_current",
                        "2a737441-1930-4402-8d77-b2bebba308a3",
                        "48e6b7a6-50f5-4782-a5d4-53bb8f07e226", off ? "0" : "1"
                    });
                    ok &= await RunChecked("powercfg.exe", new[]
                    {
                        mode, "scheme_current",
                        "501a4d13-42af-4429-9fd1-a8218c268e20",
                        "ee12f906-d277-404b-b6da-e5fa1a576df5", off ? "0" : "1"
                    });
                }
                ok &= await RunChecked("powercfg.exe",
                    new[] { "/setactive", "scheme_current" });
                if (!ok) return L.T("⚠️ بعض إعدادات الطاقة اترفضت على الجهاز ده.",
                                    "⚠️ Some power settings were refused on this machine.");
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
                int pick = PickOneFromList(
                    "Dynamic Tick (يحتاج إعادة تشغيل):",
                    "Dynamic Tick (restart required):",
                    new List<string> { L.T("إيقافه", "Disable it"),
                                       L.T("تفعيله", "Enable it") });
                if (pick < 0) return L.Cancelled;
                bool off = pick == 0;
                if (!await RunChecked("bcdedit.exe",
                        new[] { "/set", "disabledynamictick", off ? "yes" : "no" }))
                    return L.T("⚠️ bcdedit رفض التعديل (Secure Boot ممكن يكون السبب).",
                               "⚠️ bcdedit refused the change (Secure Boot may be why).");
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
                        "⚠️ كسر سرعة: هيتثبت تردد أول كارت NVIDIA على أقصى Boost ويرفع حد الطاقة لأقصى حد رسمي للكارت. حرارة واستهلاك أعلى، وراقب الحرارة. الاسترجاع بأداة إعادة ضبط الكارت. متأكد؟",
                        "⚠️ Overclock: locks the first NVIDIA GPU at max Boost and raises its power limit to the card's official maximum. More heat and power; watch temperatures. Reset with the GPU reset tool. Sure?"))
                    return L.Cancelled;
                try
                {
                    string max = await ProcessRunner.RunCaptureAsync(
                        "nvidia-smi.exe",
                        new[] { "-i", "0", "--query-gpu=clocks.max.graphics",
                                "--format=csv,noheader,nounits" });
                    string mhz = max.Split('\n')[0].Trim();
                    if (!int.TryParse(mhz, out int clock) || clock <= 0)
                        return L.T("ما لقيتش كارت NVIDIA أو تعريفه.",
                                   "No NVIDIA GPU or driver found.");
                    if (!await RunChecked("nvidia-smi.exe",
                            new[] { "-i", "0", "-lgc", $"{clock},{clock}" }))
                        return L.T("⚠️ تعريف NVIDIA رفض تثبيت التردد على الكارت ده.",
                                   "⚠️ The NVIDIA driver refused to lock clocks on this GPU.");
                    string power = await ProcessRunner.RunCaptureAsync(
                        "nvidia-smi.exe",
                        new[] { "-i", "0", "--query-gpu=power.max_limit",
                                "--format=csv,noheader,nounits" });
                    bool powerOk = double.TryParse(power.Split('\n')[0].Trim(),
                        System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture,
                        out double maxWatts) && maxWatts > 0
                        && await RunChecked("nvidia-smi.exe",
                            new[] { "-i", "0", "-pl",
                                    maxWatts.ToString("F0",
                                        System.Globalization.CultureInfo.InvariantCulture) });
                    return powerOk
                        ? L.T($"🚀 الكارت مثبت على {clock} MHz أقصى Boost وحد الطاقة الأقصى الرسمي. راقب الحرارة!",
                              $"🚀 GPU locked at {clock} MHz max Boost with the official maximum power limit. Watch temperatures!")
                        : L.T($"🚀 الكارت مثبت على {clock} MHz، لكن حد الطاقة ما اترفعش على الكارت ده. راقب الحرارة!",
                              $"🚀 GPU locked at {clock} MHz, but the power limit was not raised on this GPU. Watch temperatures!");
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
                    bool clocksOk = await RunChecked("nvidia-smi.exe",
                        new[] { "-i", "0", "-rgc" });
                    string power = await ProcessRunner.RunCaptureAsync(
                        "nvidia-smi.exe",
                        new[] { "-i", "0", "--query-gpu=power.default_limit",
                                "--format=csv,noheader,nounits" });
                    bool powerOk = double.TryParse(power.Split('\n')[0].Trim(),
                        System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture,
                        out double watts) && watts > 0
                        && await RunChecked("nvidia-smi.exe",
                            new[] { "-i", "0", "-pl",
                                    watts.ToString("F0",
                                        System.Globalization.CultureInfo.InvariantCulture) });
                    return clocksOk && powerOk
                        ? L.T("↩️ الكارت رجع للافتراضي الآمن.",
                              "↩️ GPU back to safe defaults.")
                        : L.T("⚠️ إعادة الضبط ما كملتش بالكامل على الكارت ده. أعد تشغيل الجهاز لرجوع الافتراضي.",
                              "⚠️ Reset did not fully apply on this GPU. Restart the PC to restore defaults.");
                }
                catch
                {
                    return L.T("ما لقيتش كارت NVIDIA أو تعريفه.",
                               "No NVIDIA GPU or driver found.");
                }
            }),
    };
}
