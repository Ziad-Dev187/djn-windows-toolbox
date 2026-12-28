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
                bool create = Confirm(
                    "جدولة صيانة صامتة كل جمعة 6 مساءً؟\nهتنضف مؤقت المستخدم وتقارير الأخطاء وكاش الصور والشيدر والمتصفحات بس، وتمسح DNS وتسيب تقرير.\n(لا = إلغاء الجدولة)",
                    "Schedule silent maintenance every Friday 6 PM?\nIt only cleans user temp, error reports, thumbnail/shader/browser caches, flushes DNS and leaves a report.\n(No = cancel the schedule)");
                return create
                    ? await ScheduledMaintenance.ScheduleAsync()
                    : await ScheduledMaintenance.CancelAsync();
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
