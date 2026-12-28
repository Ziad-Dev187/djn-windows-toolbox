using DjnToolbox.Services;

namespace DjnToolbox;

public partial class MainWindow
{
    private List<ToolItem> DeepUninstallTools() => new()
    {
        Tool("🧹 إلغاء تثبيت عميق", "🧹 Deep uninstall",
            "إلغاء رسمي ثم معاينة البقايا المرتبطة بوضوح قبل حذفها",
            "Official uninstall, then preview clearly linked leftovers before deleting",
            async () =>
            {
                Log(L.Working);
                var apps = await Task.Run(DeepUninstall.InstalledApps);
                if (apps.Count == 0)
                    return L.T("ملقيناش برامج مثبتة مسجلة.",
                               "No registered installed programs found.");
                int pick = PickOneFromList(
                    "اختار البرنامج اللي عاوز تلغي تثبيته:",
                    "Choose the program to uninstall:",
                    apps.Select(a => a.Label).ToList());
                if (pick < 0) return L.Cancelled;
                var app = apps[pick];

                string preview;
                bool officialRan = false;
                try
                {
                    preview = DeepUninstall.ParseUninstaller(app).Preview;
                }
                catch (Exception ex)
                {
                    if (!Confirm(
                            $"{ex.Message}\n\nنكمل بفحص البقايا بس من غير تشغيل إلغاء رسمي؟",
                            $"{ex.Message}\n\nContinue with a leftover scan only, without running an official uninstaller?"))
                        return L.Cancelled;
                    preview = "";
                }

                if (preview.Length > 0)
                {
                    if (!Confirm(
                            $"إلغاء تثبيت {app.Label}؟\nالناشر: {app.Publisher}\nمكان التثبيت: {app.InstallLocation}\nالأمر الرسمي:\n{preview}",
                            $"Uninstall {app.Label}?\nPublisher: {app.Publisher}\nInstall location: {app.InstallLocation}\nOfficial command:\n{preview}"))
                        return L.Cancelled;
                    Log(L.T("شغال إلغاء التثبيت الرسمي...",
                            "Running the official uninstaller..."));
                    int exitCode = await DeepUninstall.RunOfficialAsync(app);
                    if (exitCode is not (0 or 1641 or 3010))
                        return L.T(
                            $"⚠️ إلغاء التثبيت الرسمي فشل أو اتلغى (كود {exitCode})، فمش هنحذف أي بقايا يدويًا والبرنامج ممكن يكون لسه مثبت.",
                            $"⚠️ The official uninstall failed or was cancelled (code {exitCode}), so no leftovers will be deleted manually; the app may still be installed.");
                    officialRan = true;
                    Log(L.T($"أداة إلغاء التثبيت خلصت بكود {exitCode}. بنفحص البقايا...",
                            $"Uninstaller finished with code {exitCode}. Scanning leftovers..."));
                }

                var leftovers = await Task.Run(() => DeepUninstall.FindLeftovers(app));
                if (!officialRan)
                    leftovers = leftovers.Select(l => l with { Certain = false }).ToList();
                if (leftovers.Count == 0)
                    return L.T("✅ مفيش بقايا مرتبطة بوضوح أو مشابهة لقيناها.",
                               "✅ No clearly linked or similar leftovers found.");
                int[] chosen = PickManyFromList(
                    "البقايا اللي لقيناها. ✅ بس هي اللي ممكن تتحذف؛ 👀 للمراجعة ومش هتتحذف حتى لو علمت عليها:",
                    "Leftovers found. Only ✅ items can be deleted; 👀 items are review-only even if ticked:",
                    leftovers.Select(l => l.Label).ToList(),
                    preselected: leftovers
                        .Select((l, i) => (l, i))
                        .Where(x => x.l.Certain)
                        .Select(x => x.i).ToList(),
                    okArabic: "حذف المؤكد المختار",
                    okEnglish: "Delete selected certain items");
                if (chosen.Length == 0) return L.Cancelled;
                var selected = chosen.Select(i => leftovers[i]).ToList();
                var certain = selected.Where(l => l.Certain).ToList();
                if (certain.Count == 0)
                    return L.T("اللي اخترته للمراجعة بس، فمفيش حاجة اتحذفت.",
                               "You selected review-only items, so nothing was deleted.");
                long bytes = certain.Sum(l => l.Bytes);
                if (!Confirm(
                        $"حذف {certain.Count} بقايا مؤكدة ({SystemInfo.FormatBytes(bytes)}) نهائيًا؟\n\n" +
                        string.Join("\n", certain.Select(l => l.Label)),
                        $"Permanently delete {certain.Count} certain leftover(s) ({SystemInfo.FormatBytes(bytes)})?\n\n" +
                        string.Join("\n", certain.Select(l => l.Label))))
                    return L.Cancelled;
                var lines = await Task.Run(
                    () => DeepUninstall.DeleteCertain(app, selected));
                return Lines(lines);
            })
    };
}
