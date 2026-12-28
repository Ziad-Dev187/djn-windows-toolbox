using System.IO;

namespace DjnToolbox.Services;

/// <summary>Optional weekly silent maintenance. It only cleans the same
/// allow-listed cache/temp folders as the manual cleanup tools, flushes
/// DNS and writes a report; nothing else is representable here.</summary>
public static class ScheduledMaintenance
{
    public const string TaskName = "Djn Silent Maintenance";

    private static string ReportPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DjnToolbox", "reports", "last-maintenance.txt");

    public static string RunOnce()
    {
        var profile = new AutomationProfile.Profile(1, null,
            new List<string> { "flush-dns", "health-report" },
            new List<string>
            {
                "user-temp", "wer-reports", "crash-dumps",
                "thumbnail-cache", "shader-cache", "browser-caches"
            });
        string result = AutomationProfile.Apply(profile);
        string report = L.T(
            $"صيانة دجن الصامتة — {DateTime.Now:yyyy-MM-dd HH:mm}\n{result}\n",
            $"Djn silent maintenance — {DateTime.Now:yyyy-MM-dd HH:mm}\n{result}\n");
        Directory.CreateDirectory(Path.GetDirectoryName(ReportPath)!);
        File.WriteAllText(ReportPath, report);
        return report.TrimEnd();
    }

    public static string? LastReport() =>
        File.Exists(ReportPath) ? File.ReadAllText(ReportPath).TrimEnd() : null;

    public static async Task<string> ScheduleAsync()
    {
        string exe = Environment.ProcessPath
            ?? throw new InvalidOperationException("Executable path is unknown.");
        // The task action is this same executable with one fixed switch;
        // no user text ever reaches the scheduled command.
        var (exitCode, output) = await ProcessRunner.RunCaptureWithExitAsync(
            "schtasks.exe", new[]
            {
                "/create", "/tn", TaskName,
                "/tr", $"\"{exe}\" --silent-maintenance",
                "/sc", "WEEKLY", "/d", "FRI", "/st", "18:00", "/f"
            });
        if (exitCode != 0)
            throw new InvalidOperationException(output);
        return L.T(
            "✅ الصيانة الصامتة اتجدولت: كل جمعة 6 مساءً. هتنضف الكاش والمؤقتات الآمنة بس، وتسيب تقرير في أداة «آخر تقرير صيانة».",
            "✅ Silent maintenance scheduled: every Friday 6 PM. It only cleans safe cache/temp folders and leaves a report in the \"Last maintenance report\" tool.");
    }

    public static async Task<string> CancelAsync()
    {
        var (exitCode, output) = await ProcessRunner.RunCaptureWithExitAsync(
            "schtasks.exe", new[] { "/delete", "/tn", TaskName, "/f" });
        if (exitCode != 0)
            return L.T("ℹ️ مفيش صيانة مجدولة أصلاً، أو ما اتلغتش:\n" + output,
                       "ℹ️ No scheduled maintenance exists, or it could not be cancelled:\n" + output);
        return L.T("✅ اتلغت الصيانة المجدولة.", "✅ Scheduled maintenance cancelled.");
    }
}
