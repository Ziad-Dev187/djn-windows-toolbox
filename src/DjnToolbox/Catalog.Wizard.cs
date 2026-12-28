using DjnToolbox.Services;

namespace DjnToolbox;

public partial class MainWindow
{
    private List<ToolItem> WizardTools() => new()
    {
        Tool("🧭 معالج تجهيز جهاز جديد", "🧭 Fresh PC setup wizard",
            "خطوات موجهة بعد الفورمات: نقطة استعادة، برامج، تعديلات، وتقرير صحة",
            "Guided steps after a format: restore point, apps, tweaks and a health report",
            async () =>
            {
                var lines = new List<string>
                {
                    L.T("🧭 معالج تجهيز جهاز جديد", "🧭 Fresh PC setup wizard"),
                    L.T("هنمشي خطوة خطوة، وكل خطوة تقدر تلغيها لوحدها.",
                        "We go step by step, and each step can be skipped.")
                };
                if (!Confirm(
                        "بدء معالج تجهيز الجهاز؟\n1) نقطة استعادة\n2) اختيار برامج\n3) اختيار بريسيت تعديلات\n4) تقرير صحة",
                        "Start the fresh PC wizard?\n1) Restore point\n2) Choose apps\n3) Choose a tweak preset\n4) Health report"))
                    return L.Cancelled;

                if (Confirm("الخطوة 1: إنشاء نقطة استعادة قبل أي تغيير؟",
                            "Step 1: Create a restore point before any changes?"))
                {
                    bool created = await Task.Run(() =>
                        PresetEngine.TryCreateRestorePoint("Djn fresh PC setup"));
                    lines.Add(created
                        ? L.T("✅ اتعملت نقطة الاستعادة.", "✅ Restore point created.")
                        : L.T("⚠️ نقطة الاستعادة ما اتعملتش. شغّل دجن كمسؤول وفعّل حماية النظام، أو كمّل بحذر.",
                              "⚠️ No restore point was created. Run Djn as admin and enable System Protection, or continue carefully."));
                }
                else lines.Add(L.T("⏭️ اتخطت نقطة الاستعادة.", "⏭️ Restore point skipped."));

                lines.Add(await WizardAppsStep());
                lines.Add(await WizardPresetStep());

                string report = await Task.Run(AutomationProfile.SaveHealthReport);
                lines.Add(L.T("الخطوة الأخيرة: تقرير الصحة", "Final step: health report"));
                lines.Add(L.HealthScore(SystemInfo.HealthScore()));
                lines.Add(report);
                lines.Add(L.T("✅ خلص تجهيز الجهاز. أعد التشغيل لو أي برنامج أو تعديل طلب كده.",
                              "✅ Fresh PC setup is done. Restart if any app or tweak asked for it."));
                return Lines(lines);
            })
    };

    private async Task<string> WizardAppsStep()
    {
        var packs = new (string NameAr, string NameEn, string[] Ids)[]
        {
            ("أساسيات كل جهاز", "Everyday essentials",
                new[] { "Google.Chrome", "7zip.7zip", "VideoLAN.VLC", "Microsoft.PowerToys", "Bitwarden.Bitwarden" }),
            ("حزمة مطور", "Developer pack",
                new[] { "Microsoft.VisualStudioCode", "Git.Git", "GitHub.GitHubDesktop", "OpenJS.NodeJS.LTS", "Python.Python.3.12", "Microsoft.WindowsTerminal" }),
            ("حزمة لاعب", "Gamer pack",
                new[] { "Valve.Steam", "EpicGames.EpicGamesLauncher", "Discord.Discord", "OBSProject.OBSStudio" }),
            ("حزمة مكتب وتواصل", "Office and communication pack",
                new[] { "TheDocumentFoundation.LibreOffice", "Telegram.TelegramDesktop", "Zoom.Zoom", "Notion.Notion" })
        };
        var choices = packs.Select(p => L.T(
                $"{p.NameAr}: {string.Join(", ", p.Ids)}",
                $"{p.NameEn}: {string.Join(", ", p.Ids)}"))
            .Append(L.T("فتح مكتبة البرامج الكاملة للاختيار بنفسي",
                        "Open the full app library and choose myself"))
            .ToList();
        int[] pick = PickManyFromList(
            "الخطوة 2: اختار حزمة برامج واحدة، أو المكتبة الكاملة، أو سيبها فاضية للتخطي:",
            "Step 2: Pick one app pack, the full library, or leave empty to skip:",
            choices);
        if (pick.Length == 0)
            return L.T("⏭️ اتخطت خطوة البرامج.", "⏭️ App step skipped.");
        if (pick.Length > 1)
            return L.T("⚠️ اخترت أكتر من حزمة، فاتخطت خطوة البرامج عشان ما نثبتش حاجة بالغلط.",
                       "⚠️ More than one pack was picked, so the app step was skipped to avoid installing the wrong thing.");

        if (pick[0] == packs.Length)
        {
            var library = SoftwareTools().FirstOrDefault(t =>
                t.TitleEn.Contains("Install popular apps"));
            if (library == null)
                return L.T("⚠️ مكتبة البرامج مش متاحة.", "⚠️ The app library is unavailable.");
            string? result = await library.Action();
            return result ?? L.T("⏭️ ما اتختارش برامج من المكتبة.",
                                 "⏭️ No apps were chosen from the library.");
        }

        var pack = packs[pick[0]];
        string names = string.Join(", ", pack.Ids);
        if (!Confirm($"تثبيت حزمة «{pack.NameAr}»؟\n{names}",
                     $"Install the \"{pack.NameEn}\" pack?\n{names}"))
            return L.T("⏭️ اتخطت الخطوة دي.", "⏭️ This step was skipped.");

        var results = new List<string> { L.T($"📦 حزمة {pack.NameAr}:", $"📦 {pack.NameEn}:") };
        for (int i = 0; i < pack.Ids.Length; i++)
        {
            string id = pack.Ids[i];
            ReportProgress(100 * i / pack.Ids.Length,
                L.T($"تثبيت {id} ({i + 1}/{pack.Ids.Length})",
                    $"Installing {id} ({i + 1}/{pack.Ids.Length})"));
            try
            {
                var (exitCode, output) = await ProcessRunner.RunCaptureWithExitAsync(
                    "winget.exe",
                    new[] { "install", "--id", id, "-e", "--silent",
                            "--accept-source-agreements", "--accept-package-agreements" },
                    timeoutSeconds: 1800);
                bool ok = exitCode == 0 || exitCode == -1978335189;
                results.Add(ok ? $"✅ {id}"
                    : L.T($"⚠️ {id} متثبتش:\n{output}", $"⚠️ {id} did not install:\n{output}"));
            }
            catch (Exception ex)
            {
                results.Add(L.T($"⚠️ {id} متثبتش: {ex.Message}",
                                $"⚠️ {id} did not install: {ex.Message}"));
            }
        }
        return Lines(results);
    }

    private async Task<string> WizardPresetStep()
    {
        var choices = PresetEngine.All
            .Select(p => $"{L.T(p.TitleAr, p.TitleEn)} — {L.T(p.DescAr, p.DescEn)}")
            .ToList();
        int[] pick = PickManyFromList(
            "الخطوة 3: اختار بريسيت تعديلات واحد، أو سيبه فاضي للتخطي:",
            "Step 3: Pick one tweak preset, or leave empty to skip:", choices);
        if (pick.Length == 0)
            return L.T("⏭️ اتخطت خطوة التعديلات.", "⏭️ Tweak step skipped.");
        if (pick.Length > 1)
            return L.T("⚠️ اخترت أكتر من بريسيت، فاتخطت خطوة التعديلات.",
                       "⚠️ More than one preset was picked, so the tweak step was skipped.");
        var preset = PresetEngine.All[pick[0]];
        string preview = PresetEngine.Preview(preset);
        Log(preview);
        if (PresetEngine.NeedsAdmin(preset) && !RequireAdmin())
            return preview + "\n\n" + L.NeedAdmin;
        if (!Confirm(preview + "\n\nتطبيق البريسيت ده؟",
                     preview + "\n\nApply this preset?"))
            return L.T("⏭️ اتخطت الخطوة دي.", "⏭️ This step was skipped.");
        return await Task.Run(() => PresetEngine.Apply(preset));
    }
}
