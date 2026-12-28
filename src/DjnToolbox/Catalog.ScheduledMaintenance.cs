using DjnToolbox.Services;

namespace DjnToolbox;

public partial class MainWindow
{
    private List<ToolItem> ScheduledMaintenanceTools() => new()
    {
        Tool("🕕 صيانة صامتة مجدولة", "🕕 Scheduled silent maintenance",
            "تنضيف كاش ومؤقتات آمنة كل جمعة 6 مساءً مع تقرير، وقابلة للإلغاء",
            "Safe cache/temp cleanup every Friday 6 PM with a report; cancellable",
            async () =>
            {
                int pick = PickOneFromList(
                    "صيانة صامتة كل جمعة 6 مساءً: تنضيف آمن وتقرير.",
                    "Silent maintenance every Friday 6 PM: safe cleanup and a report.",
                    new List<string>
                    {
                        L.T("جدولة الصيانة", "Schedule maintenance"),
                        L.T("إلغاء الجدولة", "Cancel the schedule")
                    });
                return pick switch
                {
                    0 => await ScheduledMaintenance.ScheduleAsync(),
                    1 => await ScheduledMaintenance.CancelAsync(),
                    _ => L.Cancelled
                };
            }),

        Tool("🧾 آخر تقرير صيانة", "🧾 Last maintenance report",
            "نتيجة آخر صيانة صامتة اتنفذت",
            "Result of the last silent maintenance run",
            () => Task.FromResult<string?>(
                ScheduledMaintenance.LastReport() ?? L.T(
                    "لسه مفيش صيانة صامتة اتنفذت.",
                    "Silent maintenance has not run yet.")))
    };
}
