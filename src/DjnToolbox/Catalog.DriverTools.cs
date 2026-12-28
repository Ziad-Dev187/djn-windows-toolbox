using System.IO;
using DjnToolbox.Services;

namespace DjnToolbox;

public partial class MainWindow
{
    private List<ToolItem> DriverRestoreTools() => new()
    {
        Tool("🧩 استعادة التعريفات", "🧩 Restore drivers",
            "تثبيت تعريفات من نسخة احتياطية مختارة بمعاينة وتأكيد (مسؤول)",
            "Install drivers from a chosen backup with preview and confirmation (admin)",
            async () =>
            {
                if (!RequireAdmin()) return null;
                string? folder = PickFolder(
                    "اختار مجلد نسخة التعريفات الاحتياطية",
                    "Pick the driver backup folder");
                if (folder == null) return L.Cancelled;
                Log(L.Working);
                var preview = await Task.Run(
                    () => DriverTools.PreviewBackup(folder));
                string sample = string.Join("\n", preview.InfFiles
                    .Take(15)
                    .Select(f => "• " + Path.GetRelativePath(preview.Folder, f)));
                if (preview.InfFiles.Count > 15)
                    sample += L.T($"\n... و{preview.InfFiles.Count - 15} ملف INF كمان.",
                                  $"\n... and {preview.InfFiles.Count - 15} more INF file(s).");
                if (!Confirm(
                        $"استعادة تعريفات من:\n{preview.Folder}\nملفات INF: {preview.InfFiles.Count} ({SystemInfo.FormatBytes(preview.Bytes)})\n\n{sample}\n\nهيتثبت اللي يناسب أجهزة الجهاز بس، وممكن يحتاج إعادة تشغيل.",
                        $"Restore drivers from:\n{preview.Folder}\nINF files: {preview.InfFiles.Count} ({SystemInfo.FormatBytes(preview.Bytes)})\n\n{sample}\n\nOnly drivers matching this PC's devices will install, and a restart may be required."))
                    return L.Cancelled;
                Log(L.T("شغالة استعادة التعريفات...",
                        "Restoring drivers..."));
                return await DriverTools.RestoreAsync(preview);
            }),

        Tool("🩺 كشف التعريفات القديمة والمشاكل", "🩺 Driver age & problem audit",
            "غير الموقع والقديم وناقص البيانات وأجهزة المشاكل، بإرشاد رسمي",
            "Unsigned, old-dated, incomplete drivers and problem devices, with official guidance",
            () => Heavy(DriverTools.Audit))
    };
}
