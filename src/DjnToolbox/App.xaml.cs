using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace DjnToolbox;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            ReportCrash(args.ExceptionObject as Exception);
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
