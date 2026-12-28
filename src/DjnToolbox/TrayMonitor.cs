using System.Drawing;
using System.Net.NetworkInformation;
using System.Windows;
using DjnToolbox.Services;
using Forms = System.Windows.Forms;

namespace DjnToolbox;

public partial class MainWindow
{
    private Forms.NotifyIcon? _trayIcon;
    private Forms.Timer? _trayTimer;
    private Icon? _trayIconImage;
    private bool _trayAlerts = true;
    private bool _trayExiting;
    private int _trayHighSamples;
    private DateTime _trayLastAlert = DateTime.MinValue;
    private long _trayLastReceived;
    private long _trayLastSent;
    private DateTime _trayLastSample = DateTime.MinValue;

    private List<ToolItem> TrayTools() => new()
    {
        Tool("📌 مراقب شريط النظام", "📌 Tray monitor",
            "CPU ورام وشبكة جنب الساعة، مع تنبيهات هادية عند الضغط العالي",
            "CPU, RAM and network by the clock, with quiet high-load alerts",
            () =>
            {
                if (_trayIcon != null)
                {
                    bool stop = Confirm(
                        "مراقب شريط النظام شغال. إيقافه وإزالة الأيقونة؟ (لا = إخفاء النافذة وترك المراقب شغال)",
                        "The tray monitor is running. Stop it and remove the icon? (No = hide the window and keep monitoring)");
                    if (stop)
                    {
                        StopTrayMonitor();
                        return Task.FromResult<string?>(L.T(
                            "✅ وقف مراقب شريط النظام.", "✅ Tray monitor stopped."));
                    }
                    Hide();
                    return Task.FromResult<string?>(L.T(
                        "📌 النافذة اختفت، والمراقب شغال جنب الساعة. دوس على الأيقونة للرجوع.",
                        "📌 Window hidden; the monitor is by the clock. Click its icon to come back."));
                }
                StartTrayMonitor();
                return Task.FromResult<string?>(L.T(
                    "✅ مراقب شريط النظام شغال. دوس على الأيقونة لإظهار/إخفاء النافذة، وكليك يمين للتنبيهات والخروج. قفل النافذة هيخفيها بس طول ما المراقب شغال.",
                    "✅ Tray monitor is running. Click the icon to show/hide, right-click for alerts and exit. Closing the window only hides it while the monitor runs."));
            })
    };

    private void StartTrayMonitor()
    {
        _trayExiting = false;
        _trayHighSamples = 0;
        _trayLastSample = DateTime.MinValue;
        string exe = Environment.ProcessPath ?? "";
        _trayIconImage = exe.Length > 0
            ? System.Drawing.Icon.ExtractAssociatedIcon(exe) : null;
        _trayIcon = new Forms.NotifyIcon
        {
            Icon = _trayIconImage ?? SystemIcons.Application,
            Text = "Djn",
            Visible = true
        };
        var menu = new Forms.ContextMenuStrip();
        var showItem = new Forms.ToolStripMenuItem(
            L.T("إظهار / إخفاء دجن", "Show / hide Djn"));
        showItem.Click += (_, _) => ToggleWindowFromTray();
        var alertsItem = new Forms.ToolStripMenuItem(
            L.T("تنبيهات الضغط العالي", "High-load alerts"))
        {
            Checked = _trayAlerts,
            CheckOnClick = true
        };
        alertsItem.CheckedChanged += (_, _) => _trayAlerts = alertsItem.Checked;
        var stopItem = new Forms.ToolStripMenuItem(
            L.T("إيقاف المراقب", "Stop monitor"));
        stopItem.Click += (_, _) =>
        {
            StopTrayMonitor();
            ShowWindowFromTray();
        };
        var exitItem = new Forms.ToolStripMenuItem(L.T("خروج من دجن", "Exit Djn"));
        exitItem.Click += (_, _) =>
        {
            _trayExiting = true;
            StopTrayMonitor();
            System.Windows.Application.Current.Shutdown();
        };
        menu.Items.Add(showItem);
        menu.Items.Add(alertsItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(stopItem);
        menu.Items.Add(exitItem);
        _trayIcon.ContextMenuStrip = menu;
        _trayIcon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) ToggleWindowFromTray();
        };
        Closing += TrayWindow_Closing;
        _trayTimer = new Forms.Timer { Interval = 5000 };
        _trayTimer.Tick += (_, _) => UpdateTrayMonitor();
        _trayTimer.Start();
        UpdateTrayMonitor();
    }

    private void TrayWindow_Closing(object? sender,
        System.ComponentModel.CancelEventArgs e)
    {
        if (_trayIcon == null || _trayExiting) return;
        // With the monitor running, the close button hides to the tray;
        // real exit stays one right-click away in the tray menu.
        e.Cancel = true;
        Hide();
    }

    private void StopTrayMonitor()
    {
        Closing -= TrayWindow_Closing;
        _trayTimer?.Stop();
        _trayTimer?.Dispose();
        _trayTimer = null;
        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.ContextMenuStrip?.Dispose();
            _trayIcon.Dispose();
            _trayIcon = null;
        }
        _trayIconImage?.Dispose();
        _trayIconImage = null;
    }

    private void ToggleWindowFromTray()
    {
        if (IsVisible) Hide();
        else ShowWindowFromTray();
    }

    private void ShowWindowFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
    }

    private void UpdateTrayMonitor()
    {
        if (_trayIcon == null) return;
        try
        {
            int cpu = SystemInfo.CpuUsagePercent();
            var (ramPct, _, _) = SystemInfo.RamUsage();
            long received = 0, sent = 0;
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces()
                         .Where(n => n.OperationalStatus == OperationalStatus.Up
                                     && n.NetworkInterfaceType != NetworkInterfaceType.Loopback))
            {
                var stats = nic.GetIPStatistics();
                received += stats.BytesReceived;
                sent += stats.BytesSent;
            }
            string net = "";
            var now = DateTime.Now;
            double seconds = (now - _trayLastSample).TotalSeconds;
            if (_trayLastSample != DateTime.MinValue && seconds > 0.5)
            {
                double down = Math.Max(0, received - _trayLastReceived) / seconds;
                double up = Math.Max(0, sent - _trayLastSent) / seconds;
                net = $" | ↓{SystemInfo.FormatBytes(down)}/s ↑{SystemInfo.FormatBytes(up)}/s";
            }
            _trayLastReceived = received;
            _trayLastSent = sent;
            _trayLastSample = now;

            string text = $"Djn | CPU {cpu}% | RAM {ramPct}%{net}";
            // NotifyIcon.Text is capped by Windows; keep it short.
            _trayIcon.Text = text.Length <= 63 ? text : text[..63];

            bool high = cpu >= 90 || ramPct >= 92;
            _trayHighSamples = high ? _trayHighSamples + 1 : 0;
            if (_trayAlerts && _trayHighSamples >= 3
                && now - _trayLastAlert > TimeSpan.FromMinutes(30))
            {
                _trayLastAlert = now;
                _trayHighSamples = 0;
                _trayIcon.ShowBalloonTip(5000, "Djn",
                    L.T($"ضغط عالي مستمر: معالج {cpu}% ورام {ramPct}%. افتح دجن وشوف مين واكل الموارد.",
                        $"Sustained high load: CPU {cpu}%, RAM {ramPct}%. Open Djn to see what is using resources."),
                    Forms.ToolTipIcon.Warning);
            }
        }
        catch { /* tray metrics are best-effort */ }
    }
}
