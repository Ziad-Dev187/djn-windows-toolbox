using System.IO;
using System.Net.NetworkInformation;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DjnToolbox.Services;
using Microsoft.Win32;

namespace DjnToolbox;

public partial class MainWindow : Window
{
    private static readonly Section[] Sections =
    {
        new("dashboard", "📊", "لوحة المعلومات", "Dashboard"),
        new("favorites", "⭐", "المفضلة", "Favorites"),
        new("smart", "👑", "الصيانة الذكية", "Smart Maintenance"),
        new("cleanup", "🧹", "التنضيف والتسريع", "Cleanup"),
        new("performance", "🚀", "الأداء والألعاب", "Performance & Gaming"),
        new("files", "📁", "الملفات والنسخ الاحتياطي", "Files & Backup"),
        new("network", "🌐", "الشبكة", "Network"),
        new("security", "🔐", "الأمان والخصوصية", "Security & Privacy"),
        new("system", "🧰", "النظام والتعريفات", "System & Drivers"),
        new("software", "📦", "البرامج", "Software"),
        new("utilities", "🛠️", "أدوات مساعدة", "Utilities")
    };

    private string _currentSection = "dashboard";
    private bool _checkUpdatesOnStartup = true;
    private readonly HashSet<string> _favorites = new();
    private readonly Dictionary<string, Button> _navButtons = new();
    private readonly DispatcherTimer _dashboardTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private long _lastBytesReceived;
    private long _lastBytesSent;
    private DateTime _lastNetSample = DateTime.MinValue;
    private double? _cpuTempC;
    private string? _availableUpdateVersion;
    private bool _operationRunning;
    private DateTime _cpuTempAt = DateTime.MinValue;

    public MainWindow()
    {
        InitializeComponent();
        // Never open larger than the screen work area (taskbar excluded).
        Width = Math.Min(Width, SystemParameters.WorkArea.Width * 0.97);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height * 0.97);
        LoadSettings();
        CuLoadSavedAccentTheme();
        PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.Modifiers == ModifierKeys.None) return;
            if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F)
            {
                SearchBox.Focus();
                SearchBox.SelectAll();
                e.Handled = true;
            }
            else
            {
                foreach (var (section, combo) in CuLoadSectionShortcuts())
                {
                    if (!CuTryParseShortcut(combo, out var modifiers, out var key))
                        continue;
                    bool digitMatch = key is >= Key.D0 and <= Key.D9
                        && e.Key == Key.NumPad0 + (key - Key.D0);
                    if (Keyboard.Modifiers == modifiers
                        && (e.Key == key || digitMatch))
                    {
                        ShowSection(section);
                        e.Handled = true;
                        break;
                    }
                }
            }
        };
        ApplyLanguage();
        BuildNav();
        ShowSection(_currentSection);
        _dashboardTimer.Tick += (_, _) =>
        {
            if (_currentSection == "dashboard") UpdateDashboard();
        };
        _dashboardTimer.Start();
        Log(L.Welcome);
        Log(L.T($"المحرك: {NativeCore.Version()} | الإصدار {SelfUpdate.CurrentVersion}",
                $"Engine: {NativeCore.Version()} | Version {SelfUpdate.CurrentVersion}"));
        if (_checkUpdatesOnStartup) _ = Task.Run(async () =>
        {
            try
            {
                var update = await SelfUpdate.CheckAsync();
                if (update != null)
                    Dispatcher.Invoke(() =>
                    {
                        _availableUpdateVersion = update.Version;
                        UpdateButton.Content = L.T(
                            $"🔔 تحديث متاح v{update.Version}",
                            $"🔔 Update v{update.Version}");
                        Log(L.T(
                            $"🔔 فيه إصدار جديد v{update.Version}! دوس زرار التحديث فوق.",
                            $"🔔 Update v{update.Version} is available! Tap the update button above."));
                    });
            }
            catch { /* offline: stay silent */ }
        });
    }

    private static string SettingsPath =>
        CompensationSystem.PortableMarkerExists()
            ? Path.Combine(CompensationSystem.ExeDirectory,
                CompensationSystem.PortableSettingsName)
            : Path.Combine(
                Environment.GetFolderPath(
                    Environment.SpecialFolder.ApplicationData),
                "DjnToolbox", "settings.json");

    private void LoadSettings()
    {
        try
        {
            if (!File.Exists(SettingsPath)) return;
            var doc = JsonDocument.Parse(File.ReadAllText(SettingsPath));
            if (doc.RootElement.TryGetProperty("language", out var lang)
                && lang.GetString() == "en")
                L.Current = AppLanguage.English;
            if (doc.RootElement.TryGetProperty("checkUpdatesOnStartup", out var check)
                && check.ValueKind is JsonValueKind.True or JsonValueKind.False)
                _checkUpdatesOnStartup = check.GetBoolean();
            if (doc.RootElement.TryGetProperty("favorites", out var favs)
                && favs.ValueKind == JsonValueKind.Array)
                foreach (var fav in favs.EnumerateArray())
                    if (fav.GetString() is string key) _favorites.Add(key);
        }
        catch { /* corrupted settings: fall back to Arabic */ }
    }

    private void SaveSettings()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(new
            {
                language = L.IsArabic ? "ar" : "en",
                favorites = _favorites.ToArray(),
                checkUpdatesOnStartup = _checkUpdatesOnStartup
            }));
        }
        catch { /* non-fatal */ }
    }

    private void ApplyLanguage()
    {
        FlowDirection = L.IsArabic ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        Title = L.IsArabic ? "دجن" : "Djn";
        TitleText.Text = L.AppTitle + "  v" + SelfUpdate.CurrentVersion;
        SubtitleText.Text = L.AppSubtitle;
        AdminBadge.Text = SystemInfo.IsAdministrator() ? L.AdminYes : L.AdminNo;
        LangButton.Content = L.IsArabic ? "English" : "العربية";
        UpdateButton.Content = _availableUpdateVersion == null
            ? L.T("⬆️ فحص التحديثات", "⬆️ Check updates")
            : L.T($"🔔 تحديث متاح v{_availableUpdateVersion}",
                  $"🔔 Update v{_availableUpdateVersion}");
        SearchBox.ToolTip = L.T("ابحث في كل الأدوات...", "Search all tools...");
        OutputTitle.Text = L.Output;
        CopyOutputButton.Content = L.Copy;
        ClearOutputButton.Content = L.Clear;
        CpuLabel.Text = L.T("المعالج CPU", "CPU");
        RamLabel.Text = L.T("الذاكرة RAM", "Memory (RAM)");
        DiskLabel.Text = L.T("قرص النظام", "System drive");
        NetLabel.Text = L.T("الشبكة والحرارة", "Network & temperature");
        BatteryLabel.Text = L.T("البطارية", "Battery");
        OutputBox.FlowDirection = FlowDirection;
    }

    private async void UpdateButton_Click(object sender, RoutedEventArgs e)
    {
        if (_operationRunning) return;
        _operationRunning = true;
        UpdateButton.IsEnabled = false;
        BeginOperation(L.T("⬆️ تحديث دجن", "⬆️ Update Djn"));
        try
        {
            string? result = await RunSelfUpdateAsync();
            if (!string.IsNullOrWhiteSpace(result)) SetOutput(result);
        }
        catch (Exception ex) { Log(L.Error + ex.Message); }
        finally
        {
            EndOperation();
            _operationRunning = false;
            UpdateButton.IsEnabled = true;
        }
    }

    /// <summary>Shared self-update flow (header button + smart tool).</summary>
    public async Task<string?> RunSelfUpdateAsync()
    {
        Log(L.T("جاري فحص التحديثات...", "Checking for updates..."));
        SelfUpdate.UpdateInfo? update;
        try { update = await SelfUpdate.CheckAsync(); }
        catch (Exception ex)
        {
            return L.T($"⚠️ مقدرناش نوصل لـGitHub: {ex.Message}",
                       $"⚠️ Could not reach GitHub: {ex.Message}");
        }
        if (update == null)
            return L.T($"✅ أنت على أحدث إصدار v{SelfUpdate.CurrentVersion}.",
                       $"✅ You are on the latest version v{SelfUpdate.CurrentVersion}.");
        if (!Confirm($"فيه إصدار جديد v{update.Version}. تنزيله وتثبيته دلوقتي؟ الأداة هتقفل وتفتح لوحدها.",
                     $"Version v{update.Version} is available. Download and install now? Djn will restart itself."))
            return L.Cancelled;
        Log(L.T("جاري تنزيل التحديث...", "Downloading update..."));
        await SelfUpdate.DownloadAndApplyAsync(update);
        Log(L.T("✅ التحديث جاهز. الأداة هتقفل وتفتح بالإصدار الجديد...",
                "✅ Update ready. Restarting into the new version..."));
        await Task.Delay(1200);
        System.Windows.Application.Current.Shutdown();
        return null;
    }

    private void LangButton_Click(object sender, RoutedEventArgs e)
    {
        L.Current = L.IsArabic ? AppLanguage.English : AppLanguage.Arabic;
        SaveSettings();
        ApplyLanguage();
        BuildNav();
        ShowSection(_currentSection);
    }

    private void BuildNav()
    {
        NavPanel.Children.Clear();
        _navButtons.Clear();
        foreach (var section in Sections)
        {
            var btn = new Button
            {
                Content = $"{section.Icon}  {section.Title}",
                Height = 38,
                Margin = new Thickness(0, 0, 0, 4),
                FontSize = 13.5,
                FontWeight = FontWeights.Bold,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Tag = section.Key
            };
            btn.Click += (_, _) => ShowSection(section.Key);
            NavPanel.Children.Add(btn);
            _navButtons[section.Key] = btn;
        }
        HighlightNav();
    }

    private void HighlightNav()
    {
        foreach (var (key, btn) in _navButtons)
        {
            bool active = key == _currentSection;
            btn.Background = new SolidColorBrush(active
                ? Color.FromRgb(0xFF, 0xC8, 0x3C)
                : Color.FromRgb(0x24, 0x24, 0x3E));
            btn.Foreground = new SolidColorBrush(active
                ? Color.FromRgb(0x14, 0x14, 0x20)
                : Colors.White);
        }
    }

    private void ShowSection(string key, bool clearSearch = true)
    {
        if (clearSearch && SearchBox.Text.Length > 0)
        {
            SearchBox.Text = "";
            // TextChanged already rebuilt this section.
            if (_currentSection == key) return;
        }
        _currentSection = key;
        HighlightNav();
        var section = Sections.First(s => s.Key == key);
        PageTitle.Text = $"{section.Icon}  {section.Title}";
        DashboardPanel.Visibility = key == "dashboard" ? Visibility.Visible : Visibility.Collapsed;
        if (key == "dashboard") UpdateDashboard();

        ToolsPanel.Children.Clear();
        ToolsPanel.Opacity = 0;
        var fade = new System.Windows.Media.Animation.DoubleAnimation(0, 1,
            new Duration(TimeSpan.FromMilliseconds(220)));
        ToolsPanel.BeginAnimation(OpacityProperty, fade);
        var catalog = BuildCatalog();
        if (key == "favorites")
        {
            var favTools = catalog.Values.SelectMany(v => v)
                .Where(tool => _favorites.Contains(FavoriteKey(tool)) || _favorites.Contains(tool.TitleEn)).ToList();
            if (favTools.Count == 0)
                Log(L.T("⭐ لسه مفيش مفضلة. دوس النجمة على أي أداة عشان تثبتها هنا.",
                        "⭐ No favorites yet. Tap the star on any tool to pin it here."));
            foreach (var tool in favTools)
                ToolsPanel.Children.Add(MakeToolCard(tool));
            return;
        }
        if (!catalog.TryGetValue(key, out var tools)) return;
        foreach (var tool in tools)
            ToolsPanel.Children.Add(MakeToolCard(tool));
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        string query = SearchBox.Text.Trim();
        if (query.Length == 0)
        {
            ShowSection(_currentSection, clearSearch: false);
            return;
        }
        var catalog = BuildCatalog();
        var matches = catalog.Values.SelectMany(v => v)
            .Where(tool => tool.TitleAr.Contains(query, StringComparison.OrdinalIgnoreCase)
                           || tool.TitleEn.Contains(query, StringComparison.OrdinalIgnoreCase)
                           || tool.DescAr.Contains(query, StringComparison.OrdinalIgnoreCase)
                           || tool.DescEn.Contains(query, StringComparison.OrdinalIgnoreCase))
            .ToList();
        PageTitle.Text = L.T($"🔎 نتائج البحث: {matches.Count}", $"🔎 Search results: {matches.Count}");
        DashboardPanel.Visibility = Visibility.Collapsed;
        ToolsPanel.Children.Clear();
        foreach (var tool in matches)
            ToolsPanel.Children.Add(MakeToolCard(tool));
    }

    private static string FavoriteKey(ToolItem tool) =>
        tool.Section + "|" + tool.TitleEn;

    private UIElement MakeToolCard(ToolItem tool)
    {
        var title = new TextBlock
        {
            Text = tool.Title,
            FontWeight = FontWeights.Bold,
            FontSize = 13.5,
            TextWrapping = TextWrapping.Wrap
        };
        var desc = new TextBlock
        {
            Text = tool.Desc,
            FontSize = 11.5,
            Opacity = 0.75,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 3, 0, 0)
        };
        var stack = new StackPanel();
        stack.Children.Add(title);
        stack.Children.Add(desc);
        var btn = new Button
        {
            Content = stack,
            Width = 296,
            MinHeight = 86,
            Margin = new Thickness(5),
            HorizontalContentAlignment = HorizontalAlignment.Left,
            VerticalContentAlignment = VerticalAlignment.Top,
            Padding = new Thickness(14, 11, 48, 11)
        };
        var star = new Button
        {
            Content = _favorites.Contains(FavoriteKey(tool))
                || _favorites.Contains(tool.TitleEn) ? "⭐" : "☆",
            Width = 34,
            Height = 30,
            FontSize = 14,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 8, 12, 0),
            ToolTip = L.T("تثبيت في المفضلة", "Pin to favorites")
        };
        star.Click += (_, _) =>
        {
            string key = FavoriteKey(tool);
            bool wasFavorite = _favorites.Contains(key)
                || _favorites.Contains(tool.TitleEn);
            _favorites.Remove(key);
            _favorites.Remove(tool.TitleEn);
            if (!wasFavorite) _favorites.Add(key);
            SaveSettings();
            star.Content = wasFavorite ? "☆" : "⭐";
            if (_currentSection == "favorites") ShowSection("favorites");
        };
        btn.Click += async (_, _) =>
        {
            if (_operationRunning)
            {
                Log(L.T("⏳ فيه عملية شغالة. استنى تخلص الأول.",
                        "⏳ Another operation is running. Wait for it to finish."));
                return;
            }
            _operationRunning = true;
            btn.IsEnabled = false;
            BeginOperation(tool.Title);
            try
            {
                string? result = await tool.Action();
                if (!string.IsNullOrWhiteSpace(result)) SetOutput(result);
            }
            catch (Exception ex)
            {
                Log(L.Error + ex.Message);
            }
            finally
            {
                EndOperation();
                _operationRunning = false;
                btn.IsEnabled = true;
            }
        };
        var grid = new Grid { Margin = new Thickness(0) };
        grid.Children.Add(btn);
        grid.Children.Add(star);
        return grid;
    }

    private DateTime _operationStarted;

    private void BeginOperation(string title)
    {
        _operationStarted = DateTime.Now;
        OperationProgress.Visibility = Visibility.Visible;
        OperationLabel.Visibility = Visibility.Visible;
        OperationProgress.IsIndeterminate = true;
        OperationLabel.Text = title;
    }

    /// <summary>Report determinate progress (0-100) for the running tool.</summary>
    public void ReportProgress(int percent, string label)
    {
        Dispatcher.Invoke(() =>
        {
            OperationProgress.Visibility = Visibility.Visible;
            OperationLabel.Visibility = Visibility.Visible;
            OperationProgress.IsIndeterminate = false;
            OperationProgress.Value = Math.Clamp(percent, 0, 100);
            OperationLabel.Text = $"{percent}% — {label}";
        });
    }

    private void EndOperation()
    {
        OperationProgress.IsIndeterminate = false;
        OperationProgress.Value = 100;
        var elapsed = DateTime.Now - _operationStarted;
        OperationLabel.Text = L.T(
            $"✅ خلصت في {elapsed.TotalSeconds:N1} ثانية",
            $"✅ Done in {elapsed.TotalSeconds:N1}s");
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            OperationProgress.Visibility = Visibility.Collapsed;
            OperationLabel.Visibility = Visibility.Collapsed;
        };
        timer.Start();
    }

    private double? CpuTemperature()
    {
        if (DateTime.Now - _cpuTempAt < TimeSpan.FromSeconds(30))
            return _cpuTempC;
        _cpuTempAt = DateTime.Now;
        try
        {
            using var searcher = new System.Management.ManagementObjectSearcher(
                @"root\wmi",
                "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature");
            var zone = searcher.Get().Cast<System.Management.ManagementObject>()
                .FirstOrDefault();
            _cpuTempC = zone == null ? null
                : Convert.ToDouble(zone["CurrentTemperature"]) / 10.0 - 273.15;
            if (_cpuTempC is < 0 or > 130) _cpuTempC = null;
        }
        catch { _cpuTempC = null; }
        return _cpuTempC;
    }

    private void UpdateDashboard()
    {
      try
      {
        int cpu = SystemInfo.CpuUsagePercent();
        CpuBar.Value = cpu;
        CpuValue.Text = L.T($"الاستهلاك الآن: {cpu}%", $"Current usage: {cpu}%");

        var (ramPct, ramTotal, ramFree) = SystemInfo.RamUsage();
        RamBar.Value = ramPct;
        RamValue.Text = L.T(
            $"الاستهلاك: {ramPct}% | الفاضي: {SystemInfo.FormatBytes(ramFree)} من {SystemInfo.FormatBytes(ramTotal)}",
            $"Usage: {ramPct}% | Free: {SystemInfo.FormatBytes(ramFree)} of {SystemInfo.FormatBytes(ramTotal)}");

        var sys = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\");
        int usedPct = (int)Math.Round(100.0 * (1 - (double)sys.AvailableFreeSpace / sys.TotalSize));
        DiskBar.Value = usedPct;
        DiskValue.Text = L.T(
            $"قرص {sys.Name} مستخدم {usedPct}% | الفاضي: {SystemInfo.FormatBytes(sys.AvailableFreeSpace)} من {SystemInfo.FormatBytes(sys.TotalSize)}",
            $"Drive {sys.Name} used {usedPct}% | Free: {SystemInfo.FormatBytes(sys.AvailableFreeSpace)} of {SystemInfo.FormatBytes(sys.TotalSize)}");

        HealthLabel.Text = L.HealthScore(SystemInfo.HealthScore());

        // Live network speed + CPU temperature (when the sensor exists).
        try
        {
            long received = 0, sent = 0;
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces()
                         .Where(n => n.OperationalStatus == OperationalStatus.Up
                                     && n.NetworkInterfaceType != NetworkInterfaceType.Loopback))
            {
                var stats = nic.GetIPStatistics();
                received += stats.BytesReceived;
                sent += stats.BytesSent;
            }
            var now = DateTime.Now;
            double seconds = (now - _lastNetSample).TotalSeconds;
            NetLabel.Text = L.T("الشبكة والحرارة", "Network & temperature");
            if (_lastNetSample != DateTime.MinValue && seconds > 0.5)
            {
                double down = Math.Max(0, received - _lastBytesReceived) / seconds;
                double up = Math.Max(0, sent - _lastBytesSent) / seconds;
                string temp = CpuTemperature() is double c
                    ? L.T($" | حرارة المعالج: {c:N0}°م", $" | CPU temp: {c:N0}°C")
                    : "";
                NetValue.Text = L.T(
                    $"⬇️ تنزيل: {SystemInfo.FormatBytes((long)down)}/ث | ⬆️ رفع: {SystemInfo.FormatBytes((long)up)}/ث{temp}",
                    $"⬇️ Down: {SystemInfo.FormatBytes((long)down)}/s | ⬆️ Up: {SystemInfo.FormatBytes((long)up)}/s{temp}");
            }
            _lastBytesReceived = received;
            _lastBytesSent = sent;
            _lastNetSample = now;
        }
        catch { /* network stats are best-effort */ }

        var battery = InternalTools.BatterySnapshot();
        if (battery == null)
        {
            BatteryPanel.Visibility = Visibility.Collapsed;
        }
        else
        {
            BatteryPanel.Visibility = Visibility.Visible;
            BatteryLabel.Text = L.T("البطارية", "Battery");
            BatteryBar.Value = battery.Value.Charge;
            string state = battery.Value.Status switch
            {
                2 => L.T("على الشاحن", "plugged in"),
                3 => L.T("مشحونة بالكامل", "fully charged"),
                6 or 7 or 8 or 9 => L.T("بيتشحن", "charging"),
                4 or 5 => L.T("بطارية ضعيفة", "low battery"),
                _ => L.T("على البطارية", "on battery")
            };
            BatteryValue.Text = battery.Value.Health is double health
                ? L.T($"الشحن: {battery.Value.Charge}% ({state}) | الصحة الحقيقية: {health:N1}%",
                      $"Charge: {battery.Value.Charge}% ({state}) | Real health: {health:N1}%")
                : L.T($"الشحن: {battery.Value.Charge}% ({state})",
                      $"Charge: {battery.Value.Charge}% ({state})");
        }
      }
      catch { /* dashboard metrics must never crash the app */ }
    }

    public void Log(string text)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.Invoke(() => Log(text)); return; }
        OutputBox.AppendText($"[{DateTime.Now:HH:mm:ss}] {text}\n");
        OutputBox.ScrollToEnd();
    }

    public void SetOutput(string text)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.Invoke(() => SetOutput(text)); return; }
        OutputBox.Text = text;
        OutputBox.ScrollToHome();
    }

    private void CopyOutput_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(OutputBox.Text)) Clipboard.SetText(OutputBox.Text);
    }

    private void ClearOutput_Click(object sender, RoutedEventArgs e) => OutputBox.Clear();

    public bool Confirm(string arabic, string english) =>
        MessageBox.Show(this, L.T(arabic, english), L.ConfirmTitle,
            MessageBoxButton.YesNo, MessageBoxImage.Warning,
            MessageBoxResult.No,
            L.IsArabic ? MessageBoxOptions.RtlReading : MessageBoxOptions.None)
        == MessageBoxResult.Yes;

    public bool RequireAdmin()
    {
        if (SystemInfo.IsAdministrator()) return true;
        Log(L.NeedAdmin);
        return false;
    }

    public string? PickFolder(string arabic, string english)
    {
        var dlg = new OpenFolderDialog { Title = L.T(arabic, english) };
        return dlg.ShowDialog(this) == true ? dlg.FolderName : null;
    }

    public string? PickFile(string arabic, string english, string filter = "All files|*.*")
    {
        var dlg = new OpenFileDialog { Title = L.T(arabic, english), Filter = filter };
        return dlg.ShowDialog(this) == true ? dlg.FileName : null;
    }

    public string[] PickFiles(string arabic, string english, string filter = "All files|*.*")
    {
        var dlg = new OpenFileDialog
        {
            Title = L.T(arabic, english),
            Filter = filter,
            Multiselect = true
        };
        return dlg.ShowDialog(this) == true ? dlg.FileNames : Array.Empty<string>();
    }

    public string? AskText(string arabic, string english, string defaultValue = "")
    {
        bool multiline = arabic.Contains("ملاحظة") || arabic.Contains("نص")
            || english.Contains("note", StringComparison.OrdinalIgnoreCase)
            || english.Contains("text", StringComparison.OrdinalIgnoreCase)
            || english.Contains("JSON", StringComparison.OrdinalIgnoreCase)
            || english.Contains("regex", StringComparison.OrdinalIgnoreCase);
        var input = new TextBox
        {
            Text = defaultValue, Margin = new Thickness(0, 0, 0, 12),
            MinWidth = multiline ? 520 : 340,
            MinHeight = multiline ? 160 : 0,
            AcceptsReturn = multiline,
            TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
            VerticalScrollBarVisibility = multiline
                ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled
        };
        var ok = new Button { Content = L.T("تمام", "OK"), IsDefault = true, MinWidth = 80, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = L.T("إلغاء", "Cancel"), IsCancel = true, MinWidth = 80 };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var stack = new StackPanel { Margin = new Thickness(16) };
        stack.Children.Add(new TextBlock
        {
            Text = L.T(arabic, english),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 10),
            Foreground = Brushes.White
        });
        stack.Children.Add(input);
        stack.Children.Add(buttons);
        var dialog = new Window
        {
            Title = L.T("إدخال", "Input"),
            Content = stack,
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            Background = new SolidColorBrush(Color.FromRgb(0x18, 0x18, 0x2A)),
            FlowDirection = FlowDirection
        };
        ok.Click += (_, _) => dialog.DialogResult = true;
        dialog.Loaded += (_, _) => { input.Focus(); input.SelectAll(); };
        return dialog.ShowDialog() == true ? input.Text.Trim() : null;
    }


    public string? AskPassword(string arabic, string english)
    {
        var input = new PasswordBox { Margin = new Thickness(0, 0, 0, 12), MinWidth = 340 };
        var ok = new Button { Content = L.T("تمام", "OK"), IsDefault = true, MinWidth = 80, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = L.T("إلغاء", "Cancel"), IsCancel = true, MinWidth = 80 };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var stack = new StackPanel { Margin = new Thickness(16) };
        stack.Children.Add(new TextBlock
        {
            Text = L.T(arabic, english),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 10),
            Foreground = Brushes.White
        });
        stack.Children.Add(input);
        stack.Children.Add(buttons);
        var dialog = new Window
        {
            Title = L.T("إدخال", "Input"),
            Content = stack,
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            Background = new SolidColorBrush(Color.FromRgb(0x18, 0x18, 0x2A)),
            FlowDirection = FlowDirection
        };
        ok.Click += (_, _) => dialog.DialogResult = true;
        dialog.Loaded += (_, _) => input.Focus();
        return dialog.ShowDialog() == true ? input.Password : null;
    }

    /// <summary>Category of an app by its leading emoji (library naming).</summary>
    private static string AppCategory(string name)
    {
        string emoji = name.Split(' ')[0];
        return emoji switch
        {
            "🌐" or "🧅" or "🦆" => L.T("🌐 متصفحات", "🌐 Browsers"),
            "🎮" or "⛏️" or "📱" or "🔥" => L.T("🎮 ألعاب ومحاكيات", "🎮 Games & emulators"),
            "💻" or "🐙" or "🐍" or "☕" or "🦀" or "🐹" or "🟢" or "🐳" or "📮"
                or "🗄️" or "🐬" or "🐘" or "🍃" or "🦁" or "⌨️" or "⚡"
                or "🦕" or "💎" or "🦋" or "☸️" or "🏗️" or "🔀" or "🐢"
                or "🦈" or "🔧" or "🟣" or "🦉" or "💧" or "🎯" or "🐦" or "🔢"
                or "🧮" or "📊" or "📝" => L.T("💻 تطوير وبرمجة", "💻 Development"),
            "🎬" or "🎵" or "🎥" or "🎙️" or "🎞️" or "🎨" or "🧊" or "✏️" or "📸"
                or "✂️" or "📺" or "🍎" or "🏷️" or "🎛️" or "🎹" or "🎼" or "🎸"
                or "✨" or "🖼️" or "ℹ️" => L.T("🎨 ميديا وتصميم", "🎨 Media & design"),
            "🔐" or "🔑" or "🛡️" or "🔒" or "🕷️" or "💀"
                => L.T("🔐 أمان وخصوصية", "🔐 Security & privacy"),
            "✈️" or "💬" or "🎧" or "📹" or "💼" or "📞" or "📧"
                => L.T("💬 تواصل", "💬 Communication"),
            "📄" or "📕" or "🗒️" or "🪨" or "🃏" or "📚" or "🔖" or "🍒" or "📅"
                => L.T("📄 أوفيس وملاحظات", "📄 Office & notes"),
            "☁️" or "🔄" or "💾" => L.T("☁️ سحابة ونسخ احتياطي", "☁️ Cloud & backup"),
            "🦙" or "🤖" => L.T("🤖 ذكاء اصطناعي", "🤖 AI tools"),
            "⬇️" => L.T("⬇️ تحميل وتورنت", "⬇️ Download & torrent"),
            "💰" or "₿" or "📈" => L.T("💰 مالية وكريبتو", "💰 Finance & crypto"),
            "🏠" or "🖨️" or "🗿" or "🌌" or "🌍" or "🗺️" or "📐"
                => L.T("🧊 ثلاثي الأبعاد وعلوم", "🧊 3D & science"),
            "📦" => L.T("📦 برامج أخرى", "📦 Other apps"),
            _ => L.T("🧰 أدوات ونظام", "🧰 Tools & system")
        };
    }

    /// <summary>App library dialog: categories on the side, search on top,
    /// multi-select preserved across category/search changes.</summary>
    public int[] PickCategorizedApps(IReadOnlyList<(string Name, string Id)> items)
    {
        var selected = new HashSet<int>();
        string allLabel = L.T($"📚 الكل ({items.Count})", $"📚 All ({items.Count})");
        var categories = items.Select(a => AppCategory(a.Name))
            .GroupBy(c => c).OrderByDescending(g => g.Count())
            .Select(g => (Name: g.Key, Count: g.Count())).ToList();

        var search = new TextBox { Margin = new Thickness(0, 0, 0, 8), MinWidth = 640 };
        var categoryList = new ListBox
        {
            Width = 220, Height = 440, FontSize = 13.5,
            Background = new SolidColorBrush(Color.FromRgb(0x10, 0x10, 0x1E)),
            Foreground = Brushes.White
        };
        categoryList.Items.Add(new ListBoxItem { Content = allLabel, Tag = "" });
        foreach (var (name, count) in categories)
            categoryList.Items.Add(new ListBoxItem
            {
                Content = $"{name} ({count})",
                Tag = name
            });
        categoryList.SelectedIndex = 0;

        var list = new ListBox
        {
            SelectionMode = SelectionMode.Multiple,
            Width = 430, Height = 440, FontSize = 14,
            Background = new SolidColorBrush(Color.FromRgb(0x10, 0x10, 0x1E)),
            Foreground = Brushes.White
        };
        var countLabel = new TextBlock
        {
            Foreground = Brushes.White, FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 8, 0, 0)
        };

        void Refresh()
        {
            string category = (categoryList.SelectedItem as ListBoxItem)?.Tag as string ?? "";
            string filter = search.Text.Trim();
            list.Items.Clear();
            for (int i = 0; i < items.Count; i++)
            {
                if (category.Length > 0 && AppCategory(items[i].Name) != category) continue;
                if (filter.Length > 0
                    && !items[i].Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                    && !items[i].Id.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
                var item = new ListBoxItem
                {
                    Content = $"{items[i].Name}  ·  {items[i].Id}", Tag = i
                };
                list.Items.Add(item);
                if (selected.Contains(i)) list.SelectedItems.Add(item);
            }
            countLabel.Text = L.T($"المختار: {selected.Count} برنامج",
                                  $"Selected: {selected.Count} app(s)");
        }
        list.SelectionChanged += (_, _) =>
        {
            foreach (ListBoxItem item in list.Items)
            {
                int index = (int)item.Tag;
                if (list.SelectedItems.Contains(item)) selected.Add(index);
                else selected.Remove(index);
            }
            countLabel.Text = L.T($"المختار: {selected.Count} برنامج",
                                  $"Selected: {selected.Count} app(s)");
        };
        categoryList.SelectionChanged += (_, _) => Refresh();
        search.TextChanged += (_, _) => Refresh();
        Refresh();

        var ok = new Button
        {
            Content = L.T("تثبيت المختار", "Install selected"),
            IsDefault = true, MinWidth = 140, Margin = new Thickness(0, 0, 8, 0)
        };
        var cancel = new Button { Content = L.T("إلغاء", "Cancel"), IsCancel = true, MinWidth = 90 };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);

        var body = new StackPanel { Orientation = Orientation.Horizontal };
        body.Children.Add(categoryList);
        body.Children.Add(new Border { Width = 10 });
        body.Children.Add(list);

        var stack = new StackPanel { Margin = new Thickness(16) };
        stack.Children.Add(new TextBlock
        {
            Text = L.T("مكتبة البرامج — اختار تصنيف وابحث وعلّم على اللي عاوزه:",
                       "App library — pick a category, search, and tick what you want:"),
            Foreground = Brushes.White, FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 8)
        });
        stack.Children.Add(search);
        stack.Children.Add(body);
        stack.Children.Add(countLabel);
        stack.Children.Add(new Border { Height = 8 });
        stack.Children.Add(buttons);

        var dialog = new Window
        {
            Title = L.T("مكتبة البرامج", "App library"),
            Content = stack,
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            Background = new SolidColorBrush(Color.FromRgb(0x18, 0x18, 0x2A)),
            FlowDirection = FlowDirection
        };
        ok.Click += (_, _) => dialog.DialogResult = true;
        dialog.Loaded += (_, _) => search.Focus();
        if (dialog.ShowDialog() != true) return Array.Empty<int>();
        return selected.OrderBy(i => i).ToArray();
    }

    /// <summary>Searchable multi-select list dialog. Returns chosen indices.</summary>
    public int[] PickManyFromList(string arabic, string english,
        IReadOnlyList<string> items, IReadOnlyCollection<int>? preselected = null,
        string? okArabic = null, string? okEnglish = null)
    {
        var selected = preselected != null
            ? new HashSet<int>(preselected) : new HashSet<int>();
        var search = new TextBox
        {
            Margin = new Thickness(0, 0, 0, 8),
            MinWidth = 420
        };
        var list = new ListBox
        {
            SelectionMode = SelectionMode.Multiple,
            Height = 380,
            Background = new SolidColorBrush(Color.FromRgb(0x10, 0x10, 0x1E)),
            Foreground = Brushes.White,
            FontSize = 14
        };
        void Refresh(string filter)
        {
            list.Items.Clear();
            for (int i = 0; i < items.Count; i++)
            {
                if (filter.Length > 0
                    && !items[i].Contains(filter, StringComparison.OrdinalIgnoreCase))
                    continue;
                var item = new ListBoxItem { Content = items[i], Tag = i };
                list.Items.Add(item);
                if (selected.Contains(i)) list.SelectedItems.Add(item);
            }
        }
        list.SelectionChanged += (_, _) =>
        {
            foreach (ListBoxItem item in list.Items)
            {
                int index = (int)item.Tag;
                if (list.SelectedItems.Contains(item)) selected.Add(index);
                else selected.Remove(index);
            }
        };
        Refresh("");
        search.TextChanged += (_, _) => Refresh(search.Text.Trim());

        var ok = new Button { Content = L.T(okArabic ?? "تأكيد الاختيار", okEnglish ?? "Confirm selection"), IsDefault = true, MinWidth = 130, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = L.T("إلغاء", "Cancel"), IsCancel = true, MinWidth = 90 };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var stack = new StackPanel { Margin = new Thickness(16) };
        stack.Children.Add(new TextBlock
        {
            Text = L.T(arabic, english),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8),
            Foreground = Brushes.White,
            FontWeight = FontWeights.Bold
        });
        stack.Children.Add(search);
        stack.Children.Add(list);
        stack.Children.Add(new Border { Height = 10 });
        stack.Children.Add(buttons);
        var dialog = new Window
        {
            Title = L.T("اختيار", "Select"),
            Content = stack,
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            Background = new SolidColorBrush(Color.FromRgb(0x18, 0x18, 0x2A)),
            FlowDirection = FlowDirection
        };
        ok.Click += (_, _) => dialog.DialogResult = true;
        dialog.Loaded += (_, _) => search.Focus();
        if (dialog.ShowDialog() != true) return Array.Empty<int>();
        return selected.OrderBy(i => i).ToArray();
    }


    /// <summary>Searchable single-select list dialog. Returns -1 if cancelled.</summary>
    public int PickOneFromList(string arabic, string english,
        IReadOnlyList<string> items)
    {
        var search = new TextBox { Margin = new Thickness(0, 0, 0, 8), MinWidth = 460 };
        var list = new ListBox
        {
            Height = 400,
            Background = new SolidColorBrush(Color.FromRgb(0x10, 0x10, 0x1E)),
            Foreground = Brushes.White,
            FontSize = 14
        };
        void Refresh(string filter)
        {
            list.Items.Clear();
            for (int i = 0; i < items.Count; i++)
            {
                if (filter.Length > 0
                    && !items[i].Contains(filter, StringComparison.OrdinalIgnoreCase))
                    continue;
                list.Items.Add(new ListBoxItem { Content = items[i], Tag = i });
            }
        }
        Refresh("");
        search.TextChanged += (_, _) => Refresh(search.Text.Trim());
        var ok = new Button { Content = L.T("اختيار", "Select"), IsDefault = true, IsEnabled = false, MinWidth = 110, Margin = new Thickness(0, 0, 8, 0) };
        list.SelectionChanged += (_, _) => ok.IsEnabled = list.SelectedItem != null;
        var cancel = new Button { Content = L.T("إلغاء", "Cancel"), IsCancel = true, MinWidth = 90 };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var stack = new StackPanel { Margin = new Thickness(16) };
        stack.Children.Add(new TextBlock
        {
            Text = L.T(arabic, english),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8),
            Foreground = Brushes.White,
            FontWeight = FontWeights.Bold
        });
        stack.Children.Add(search);
        stack.Children.Add(list);
        stack.Children.Add(new Border { Height = 10 });
        stack.Children.Add(buttons);
        var dialog = new Window
        {
            Title = L.T("اختيار", "Select"),
            Content = stack,
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            Background = new SolidColorBrush(Color.FromRgb(0x18, 0x18, 0x2A)),
            FlowDirection = FlowDirection
        };
        ok.Click += (_, _) =>
        {
            if (list.SelectedItem != null) dialog.DialogResult = true;
        };
        list.MouseDoubleClick += (_, _) =>
        {
            if (list.SelectedItem != null) dialog.DialogResult = true;
        };
        dialog.Loaded += (_, _) => search.Focus();
        if (dialog.ShowDialog() != true) return -1;
        return (int)((ListBoxItem)list.SelectedItem).Tag;
    }

    /// <summary>Run heavy work off the UI thread; result text goes to output.</summary>
    public static Task<string?> Heavy(Func<string> work) =>
        Task.Run(() => (string?)work());
}
