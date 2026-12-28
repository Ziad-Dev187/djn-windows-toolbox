using System.IO;
using System.Windows;
using System.Windows.Threading;
using DjnToolbox.Services;

namespace DjnToolbox;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            ReportCrash(args.ExceptionObject as Exception);
        if (TryRunSilent(e.Args)) return;
        new MainWindow().Show();
    }

    /// <summary>Silent modes never open the window. A profile can only
    /// name allow-listed actions, so this cannot become a script runner.</summary>
    private bool TryRunSilent(string[] args)
    {
        if (args.Length == 0) return false;
        try
        {
            if (args.Length == 2 && args[0] == "--apply-profile")
            {
                var profile = AutomationProfile.Load(args[1]);
                string result = AutomationProfile.Apply(profile);
                AutomationProfile.LogSilentResult("apply-profile", result);
                Shutdown(0);
                return true;
            }
            if (args.Length == 1 && args[0] == "--scheduled-backup")
            {
                string result = ScheduledBackup.RunOnce();
                AutomationProfile.LogSilentResult("scheduled-backup", result);
                Shutdown(0);
                return true;
            }
            if (args.Length == 1 && args[0] is "--night-mode-on" or "--night-mode-off")
            {
                CompensationSystem.SetDarkMode(args[0] == "--night-mode-on");
                Shutdown(0);
                return true;
            }
            if (args.Length == 1 && args[0] == "--silent-maintenance")
            {
                string result = ScheduledMaintenance.RunOnce();
                AutomationProfile.LogSilentResult("silent-maintenance", result);
                Shutdown(0);
                return true;
            }
            AutomationProfile.LogSilentResult("unknown-arguments",
                "Refused unknown command-line arguments.");
            Shutdown(2);
            return true;
        }
        catch (Exception ex)
        {
            AutomationProfile.LogSilentResult("silent-error", ex.Message);
            Shutdown(1);
            return true;
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        ReportCrash(e.Exception);
        e.Handled = true;
    }

    /// <summary>Do not crash on startup: log the crash and tell the user where.</summary>
    private static void ReportCrash(Exception? exception)
    {
        if (exception == null) return;
        string logDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DjnToolbox", "logs");
        string logPath = Path.Combine(logDir, "Djn-crash.log");
        try
        {
            Directory.CreateDirectory(logDir);
            File.AppendAllText(logPath,
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {exception}\n\n");
        }
        catch { /* log folder not writable; still show the message */ }
        try
        {
            MessageBox.Show(
                "حصل خطأ غير متوقع / Unexpected error:\n\n" + exception.Message +
                "\n\nتفاصيل الخطأ اتحفظت في / Details saved to:\n" + logPath,
                "Djn",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch { /* shutting down */ }
    }
}
