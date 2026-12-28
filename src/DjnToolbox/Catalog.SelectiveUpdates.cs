using DjnToolbox.Services;

namespace DjnToolbox;

public partial class MainWindow
{
    private List<ToolItem> SelectiveUpdateTools() => new()
    {
        Tool("🎯 تحديث برامج مختارة", "🎯 Update selected apps",
            "اختيار تحديثات winget واحد واحد بدل تحديث الكل",
            "Pick winget updates one by one instead of updating everything",
            async () =>
            {
                Log(L.T("بنجيب التحديثات المتاحة من winget...",
                        "Fetching available updates from winget..."));
                var updates = await SelectiveUpdates.AvailableAsync();
                if (updates.Count == 0)
                    return L.T("✅ مفيش تحديثات متاحة، أو winget ما رجعش جدول قابل للقراءة.",
                               "✅ No updates available, or winget returned no readable table.");
                int[] chosen = PickManyFromList(
                    "اختار البرامج اللي عاوز تحدثها بس:",
                    "Choose only the apps you want to update:",
                    updates.Select(u => u.Label).ToList(),
                    okArabic: "تحديث المختار",
                    okEnglish: "Update selected");
                if (chosen.Length == 0) return L.Cancelled;
                var selected = chosen.Select(i => updates[i]).ToList();
                if (!Confirm(
                        $"تحديث {selected.Count} برنامج؟\n\n" +
                        string.Join("\n", selected.Select(u => "• " + u.Label)),
                        $"Update {selected.Count} app(s)?\n\n" +
                        string.Join("\n", selected.Select(u => "• " + u.Label))))
                    return L.Cancelled;

                var lines = new List<string>();
                for (int i = 0; i < selected.Count; i++)
                {
                    ReportProgress(
                        (int)Math.Round(100.0 * i / selected.Count),
                        selected[i].Name);
                    Log(L.T($"بيتحدث {selected[i].Name} ({i + 1}/{selected.Count})...",
                            $"Updating {selected[i].Name} ({i + 1}/{selected.Count})..."));
                    var (_, line) = await SelectiveUpdates.UpgradeAsync(selected[i]);
                    lines.Add(line);
                    Log(line);
                }
                ReportProgress(100, L.T("خلص التحديث المختار", "Selected updates done"));
                return Lines(lines);
            })
    };
}
