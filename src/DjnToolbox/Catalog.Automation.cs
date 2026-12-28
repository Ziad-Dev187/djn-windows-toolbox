using DjnToolbox.Services;
using Microsoft.Win32;

namespace DjnToolbox;

public partial class MainWindow
{
    private List<ToolItem> AutomationTools() => new()
    {
        Tool("📤 تصدير بروفايل أتمتة", "📤 Export automation profile",
            "ملف إعدادات آمن يقدر يتطبق على جهاز تاني أو من سطر الأوامر",
            "A safe settings file to apply on another PC or from the command line",
            () =>
            {
                var presetNames = new[] { L.T("من غير بريسيت", "No preset") }
                    .Concat(PresetEngine.All.Select(p => L.T(p.TitleAr, p.TitleEn)))
                    .ToList();
                int[] presetPick = PickManyFromList(
                    "اختار بريسيت واحد أو سيبه فاضي:",
                    "Pick at most one preset, or leave empty:", presetNames);
                if (presetPick.Length > 1)
                    return Task.FromResult<string?>(L.T(
                        "اختار بريسيت واحد بس.", "Pick at most one preset."));
                string? preset = presetPick.Length == 1 && presetPick[0] > 0
                    ? PresetEngine.All[presetPick[0] - 1].Id : null;

                var actionIds = AutomationProfile.Actions.Keys.ToList();
                int[] actionPick = PickManyFromList(
                    "الإجراءات الآمنة اللي تدخل البروفايل:",
                    "Safe actions to include:",
                    actionIds.Select(id => L.T(
                        AutomationProfile.Actions[id].Ar,
                        AutomationProfile.Actions[id].En)).ToList());
                var cleanupIds = AutomationProfile.CleanupTargets.Keys.ToList();
                int[] cleanupPick = PickManyFromList(
                    "أماكن التنضيف الآمنة اللي تدخل البروفايل:",
                    "Safe cleanup targets to include:",
                    cleanupIds.Select(id => L.T(
                        AutomationProfile.CleanupTargets[id].Ar,
                        AutomationProfile.CleanupTargets[id].En)).ToList());
                if (preset == null && actionPick.Length == 0 && cleanupPick.Length == 0)
                    return Task.FromResult<string?>(L.T(
                        "البروفايل فاضي، ما اتحفظش حاجة.",
                        "The profile is empty; nothing was saved."));

                var dialog = new SaveFileDialog
                {
                    Title = L.T("حفظ بروفايل الأتمتة", "Save automation profile"),
                    Filter = "Djn profile (*.djnprofile.json)|*.djnprofile.json|JSON (*.json)|*.json",
                    FileName = "djn-profile.djnprofile.json"
                };
                if (dialog.ShowDialog(this) != true)
                    return Task.FromResult<string?>(L.Cancelled);
                var profile = new AutomationProfile.Profile(1, preset,
                    actionPick.Select(i => actionIds[i]).ToList(),
                    cleanupPick.Select(i => cleanupIds[i]).ToList());
                AutomationProfile.Save(dialog.FileName, profile);
                return Task.FromResult<string?>(
                    AutomationProfile.Preview(profile) + "\n\n" + L.T(
                        $"✅ اتحفظ: {dialog.FileName}\nللتطبيق الصامت: Djn.exe --apply-profile \"{dialog.FileName}\"",
                        $"✅ Saved: {dialog.FileName}\nSilent apply: Djn.exe --apply-profile \"{dialog.FileName}\""));
            }),

        Tool("📥 استيراد وتطبيق بروفايل أتمتة", "📥 Import automation profile",
            "معاينة كاملة وتأكيد قبل أي تطبيق، وإجراءات معروفة بس",
            "Full preview and confirmation first; known actions only",
            async () =>
            {
                string? path = PickFile("اختار ملف البروفايل", "Pick the profile file",
                    "Djn profile (*.json)|*.json|All files|*.*");
                if (path == null) return null;
                var profile = AutomationProfile.Load(path);
                string preview = AutomationProfile.Preview(profile);
                Log(preview);
                if (!Confirm(preview + "\n\nتطبيق البروفايل ده؟",
                             preview + "\n\nApply this profile?"))
                    return L.Cancelled;
                return await Task.Run(() => AutomationProfile.Apply(profile));
            })
    };
}
