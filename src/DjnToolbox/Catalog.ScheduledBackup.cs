using DjnToolbox.Services;

namespace DjnToolbox;

public partial class MainWindow
{
    private List<ToolItem> ScheduledBackupTools() => new()
    {
        Tool("💾 نسخ احتياطي مجدول", "💾 Scheduled backup",
            "نسخ مجلد أسبوعيًا في معاد ثابت، المتغير بس ومن غير حذف",
            "Weekly folder backup at a fixed time, changed files only, no deletions",
            async () =>
            {
                string? source = PickFolder(
                    "اختار المجلد اللي هيتنسخ", "Pick the folder to back up");
                if (source == null) return L.Cancelled;
                string? destination = PickFolder(
                    "اختار مكان حفظ النسخة", "Pick where the backup goes");
                if (destination == null) return L.Cancelled;
                string[] dayCodes = { "MON", "TUE", "WED", "THU", "FRI", "SAT", "SUN" };
                string[] dayLabels =
                {
                    L.T("الاثنين", "Monday"), L.T("الثلاثاء", "Tuesday"),
                    L.T("الأربعاء", "Wednesday"), L.T("الخميس", "Thursday"),
                    L.T("الجمعة", "Friday"), L.T("السبت", "Saturday"),
                    L.T("الأحد", "Sunday")
                };
                int dayPick = PickOneFromList(
                    "اختار يوم النسخ الأسبوعي:", "Pick the weekly backup day:",
                    dayLabels);
                if (dayPick < 0) return L.Cancelled;
                string? time = AskText(
                    "وقت النسخ بصيغة HH:mm (مثال 18:30):",
                    "Backup time as HH:mm (for example 18:30):",
                    "18:30");
                if (time == null) return L.Cancelled;
                var config = new ScheduledBackup.Config(
                    source, destination, dayCodes[dayPick], time.Trim());
                ScheduledBackup.Validate(config);
                if (!Confirm(
                        $"جدولة نسخ أسبوعي؟\nاليوم: {dayLabels[dayPick]} {config.Time}\nمن: {source}\nإلى: {destination}\nالمتغير بس هيتنسخ، ومفيش حذف من الوجهة.",
                        $"Schedule a weekly backup?\nDay: {dayLabels[dayPick]} {config.Time}\nFrom: {source}\nTo: {destination}\nOnly changed files are copied, with no deletions at the destination."))
                    return L.Cancelled;
                return await ScheduledBackup.ScheduleAsync(config);
            }),

        Tool("▶️ تشغيل النسخ المجدول الآن", "▶️ Run scheduled backup now",
            "تنفيذ نفس النسخ المجدول فورًا ومراجعة نتيجته",
            "Run the configured scheduled backup now and see its result",
            async () =>
            {
                if (ScheduledBackup.Load() == null)
                    return L.T("لسه مفيش نسخ مجدول. اعمله من أداة «نسخ احتياطي مجدول».",
                               "No scheduled backup yet. Create one with the Scheduled backup tool.");
                Log(L.Working);
                return await Task.Run(ScheduledBackup.RunOnce);
            }),

        Tool("🧾 آخر تقرير نسخ احتياطي", "🧾 Last backup report",
            "نتيجة آخر نسخ مجدول وإعداداته الحالية",
            "Result of the last scheduled backup and its current settings",
            () =>
            {
                var config = ScheduledBackup.Load();
                string settings = config == null
                    ? L.T("مفيش نسخ مجدول حاليًا.", "No scheduled backup is configured.")
                    : L.T($"الإعداد الحالي: كل {config.Day} {config.Time}\nمن: {config.Source}\nإلى: {config.Destination}",
                          $"Current setting: every {config.Day} {config.Time}\nFrom: {config.Source}\nTo: {config.Destination}");
                string report = ScheduledBackup.LastReport() ?? L.T(
                    "لسه النسخ ما اتنفذش.", "The backup has not run yet.");
                return Task.FromResult<string?>(settings + "\n\n" + report);
            }),

        Tool("🛑 إلغاء النسخ المجدول", "🛑 Cancel scheduled backup",
            "حذف مهمة النسخ الأسبوعية وإعداداتها",
            "Delete the weekly backup task and its settings",
            async () =>
            {
                if (!Confirm("إلغاء النسخ الاحتياطي المجدول؟ النسخ الموجودة في الوجهة مش هتتمسح.",
                             "Cancel the scheduled backup? Existing backups at the destination stay untouched."))
                    return L.Cancelled;
                return await ScheduledBackup.CancelAsync();
            })
    };
}
