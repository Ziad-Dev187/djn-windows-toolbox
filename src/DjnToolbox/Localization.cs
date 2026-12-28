namespace DjnToolbox;

/// <summary>
/// Bilingual UI (Arabic / English). Every user-facing string carries both
/// languages; switching flips FlowDirection for the whole window.
/// </summary>
public enum AppLanguage { Arabic, English }

public static class L
{
    public static AppLanguage Current { get; set; } = AppLanguage.Arabic;
    public static bool IsArabic => Current == AppLanguage.Arabic;

    /// <summary>Pick the string for the active language.</summary>
    public static string T(string arabic, string english) => IsArabic ? arabic : english;

    public static string AppTitle => T("🛠️ دجن", "🛠️ Djn");
    public static string AppSubtitle => T(
        "تنضيف • أداء • ملفات • شبكة • أمان • نظام — آمنة ومن غير إعلانات ولا تتبّع",
        "Cleanup • Performance • Files • Network • Security • System — safe, no ads, no telemetry");
    public static string AdminYes => T("يعمل كمسؤول ✅", "Running as administrator ✅");
    public static string AdminNo => T("وضع عادي — بعض الأدوات تحتاج مسؤول", "Standard mode — some tools need admin");
    public static string Output => T("النتيجة", "Output");
    public static string Copy => T("نسخ", "Copy");
    public static string Clear => T("مسح", "Clear");
    public static string ConfirmTitle => T("تأكيد", "Confirm");
    public static string Welcome => T(
        "أهلاً بيك في أداة دجن الشاملة 🛠️ اختار قسم من الجنب وابدأ. أي حذف أو تعديل بيطلب تأكيدك الأول.",
        "Welcome to Djn 🛠️ Pick a section to start. Every deletion or change asks for your confirmation first.");
    public static string NeedAdmin => T(
        "⚠️ الأداة دي تحتاج تشغيل كمسؤول. اقفل الأداة وشغّلها بكليك يمين ثم Run as administrator.",
        "⚠️ This tool needs administrator rights. Close the app and run it via right-click → Run as administrator.");
    public static string Error => T("⚠️ خطأ: ", "⚠️ Error: ");
    public static string Cancelled => T("اتلغت العملية.", "Operation cancelled.");
    public static string Working => T("جاري التنفيذ...", "Working...");
    public static string HealthScore(int score) => T($"صحة الجهاز: {score}/100", $"Device health: {score}/100");
}

public sealed record Section(string Key, string Icon, string TitleAr, string TitleEn)
{
    public string Title => L.T(TitleAr, TitleEn);
}

public sealed record ToolItem(
    string TitleAr, string TitleEn,
    string DescAr, string DescEn,
    Func<Task<string?>> Action)
{
    public string Section { get; init; } = "";
    public string Title => L.T(TitleAr, TitleEn);
    public string Desc => L.T(DescAr, DescEn);
}
