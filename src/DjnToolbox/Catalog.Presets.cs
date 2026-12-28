using DjnToolbox.Services;

namespace DjnToolbox;

public partial class MainWindow
{
    private List<ToolItem> PresetTools()
    {
        var tools = PresetEngine.All.Select(preset => Tool(
            $"🎛️ بريسيت: {preset.TitleAr}",
            $"🎛️ Preset: {preset.TitleEn}",
            preset.DescAr + " — معاينة واسترجاع",
            preset.DescEn + " — preview and undo",
            async () =>
            {
                string preview = PresetEngine.Preview(preset);
                Log(preview);
                if (PresetEngine.NeedsAdmin(preset) && !RequireAdmin())
                    return preview + "\n\n" + L.NeedAdmin;
                if (!Confirm(preview + "\n\nتطبيق البريسيت ده؟",
                             preview + "\n\nApply this preset?"))
                    return L.Cancelled;
                return await Task.Run(() => PresetEngine.Apply(preset));
            })).ToList();

        tools.Add(Tool("↩️ استرجاع آخر بريسيت", "↩️ Undo last preset",
            "رجوع الإعدادات للقيم اللي كانت قبل آخر بريسيت بالضبط",
            "Restore the exact values from before the last preset",
            async () =>
            {
                string? preview = PresetEngine.UndoPreview();
                if (preview == null)
                    return L.T("مفيش بريسيت محفوظ للاسترجاع.",
                               "No saved preset to undo.");
                if (!Confirm(preview, preview)) return L.Cancelled;
                return await Task.Run(PresetEngine.UndoLast);
            }));
        return tools;
    }
}
