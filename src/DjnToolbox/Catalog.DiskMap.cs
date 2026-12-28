using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DjnToolbox.Services;

namespace DjnToolbox;

public partial class MainWindow
{
    private List<ToolItem> DiskMapTools() => new()
    {
        Tool("🗺️ خريطة مساحة القرص", "🗺️ Disk space map",
            "عرض بصري لأكبر المجلدات والملفات ونسبها، مع إلغاء وتنقل",
            "Visual map of the largest folders and files with shares, cancel and drill-down",
            () =>
            {
                string? root = PickFolder(
                    "اختار مجلد أو قرص لفحص مساحته",
                    "Pick a folder or drive to map");
                if (root == null) return Task.FromResult<string?>(L.Cancelled);
                ShowDiskMap(root);
                return Task.FromResult<string?>(L.T(
                    "اتقفلت خريطة المساحة.", "Disk map closed."));
            })
    };

    private void ShowDiskMap(string initialRoot)
    {
        string root = Path.GetFullPath(initialRoot);
        CancellationTokenSource? scanCts = null;
        bool scanning = false;

        var title = new TextBlock
        {
            Foreground = Brushes.White,
            FontWeight = FontWeights.Bold,
            FontSize = 15,
            TextWrapping = TextWrapping.Wrap
        };
        var status = new TextBlock
        {
            Foreground = Brushes.White,
            Opacity = 0.85,
            Margin = new Thickness(0, 4, 0, 8),
            TextWrapping = TextWrapping.Wrap
        };
        var list = new ListBox
        {
            Width = 760,
            Height = 500,
            Background = new SolidColorBrush(Color.FromRgb(0x10, 0x10, 0x1E)),
            Foreground = Brushes.White
        };
        var upButton = new Button
        {
            Content = L.T("⬆️ المجلد اللي فوق", "⬆️ Parent folder"),
            MinWidth = 150, Margin = new Thickness(0, 0, 8, 0)
        };
        var cancelButton = new Button
        {
            Content = L.T("إلغاء الفحص", "Cancel scan"),
            MinWidth = 120, Margin = new Thickness(0, 0, 8, 0),
            IsEnabled = false
        };
        var closeButton = new Button
        {
            Content = L.T("قفل", "Close"), MinWidth = 90, IsCancel = true
        };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        buttons.Children.Add(upButton);
        buttons.Children.Add(cancelButton);
        buttons.Children.Add(closeButton);
        var stack = new StackPanel { Margin = new Thickness(16) };
        stack.Children.Add(title);
        stack.Children.Add(status);
        stack.Children.Add(list);
        stack.Children.Add(new Border { Height = 10 });
        stack.Children.Add(buttons);
        var dialog = new Window
        {
            Title = L.T("خريطة مساحة القرص", "Disk space map"),
            Content = stack,
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            Background = new SolidColorBrush(Color.FromRgb(0x18, 0x18, 0x2A)),
            FlowDirection = FlowDirection
        };

        Color[] palette =
        {
            Color.FromRgb(0xFF, 0xC8, 0x3C), Color.FromRgb(0x4C, 0xC9, 0xF0),
            Color.FromRgb(0x80, 0xED, 0x99), Color.FromRgb(0xF7, 0x25, 0x85),
            Color.FromRgb(0xB8, 0x8B, 0xFF), Color.FromRgb(0xFF, 0x9F, 0x1C)
        };

        async Task ScanAsync(string scanRoot)
        {
            if (scanning) return;
            scanning = true;
            root = scanRoot;
            scanCts = new CancellationTokenSource();
            var token = scanCts.Token;
            title.Text = root;
            status.Text = L.T("جاري الفحص... تقدر تلغي في أي وقت.",
                              "Scanning... you can cancel at any time.");
            list.Items.Clear();
            cancelButton.IsEnabled = true;
            upButton.IsEnabled = false;
            try
            {
                var result = await Task.Run(() => DiskMap.Scan(
                    scanRoot, token,
                    (visited, _) => Dispatcher.BeginInvoke(() =>
                    {
                        if (!token.IsCancellationRequested)
                            status.Text = L.T(
                                $"جاري الفحص... اتفحص {visited:N0} عنصر.",
                                $"Scanning... {visited:N0} items checked.");
                    })), token);
                list.Items.Clear();
                int index = 0;
                foreach (var entry in result.Entries)
                {
                    double share = result.TotalBytes > 0
                        ? (double)entry.Bytes / result.TotalBytes : 0;
                    var bar = new Border
                    {
                        Width = 24 + 430 * Math.Sqrt(share),
                        Height = 18,
                        CornerRadius = new CornerRadius(4),
                        Background = new SolidColorBrush(
                            palette[index++ % palette.Length]),
                        HorizontalAlignment = HorizontalAlignment.Left
                    };
                    var label = new TextBlock
                    {
                        Text = $"{(entry.IsFolder ? "📁" : "📄")} {entry.Name}  —  " +
                               $"{SystemInfo.FormatBytes(entry.Bytes)}  ({share * 100:N1}%)",
                        Foreground = Brushes.White,
                        FontSize = 13.5,
                        Margin = new Thickness(0, 0, 0, 3),
                        TextWrapping = TextWrapping.Wrap
                    };
                    var itemStack = new StackPanel
                    {
                        Margin = new Thickness(4, 4, 4, 7),
                        ToolTip = entry.Path
                    };
                    itemStack.Children.Add(label);
                    itemStack.Children.Add(bar);
                    list.Items.Add(new ListBoxItem
                    {
                        Content = itemStack,
                        Tag = entry
                    });
                }
                status.Text = L.T(
                    $"الإجمالي المفحوص: {SystemInfo.FormatBytes(result.TotalBytes)} | عناصر اتفحصت: {result.Visited:N0}" +
                    (result.Partial ? " | النتيجة جزئية بسبب حدود الفحص أو صلاحيات." : "") +
                    " | دوس مرتين على مجلد للدخول فيه.",
                    $"Scanned total: {SystemInfo.FormatBytes(result.TotalBytes)} | Items checked: {result.Visited:N0}" +
                    (result.Partial ? " | Partial result due to scan limits or permissions." : "") +
                    " | Double-click a folder to open it.");
            }
            catch (OperationCanceledException)
            {
                status.Text = L.T("اتلغى الفحص.", "Scan cancelled.");
            }
            catch (Exception ex)
            {
                status.Text = L.Error + ex.Message;
            }
            finally
            {
                scanning = false;
                cancelButton.IsEnabled = false;
                upButton.IsEnabled = Directory.GetParent(root) != null;
                scanCts.Dispose();
                scanCts = null;
            }
        }

        cancelButton.Click += (_, _) => scanCts?.Cancel();
        upButton.Click += async (_, _) =>
        {
            string? parent = Directory.GetParent(root)?.FullName;
            if (parent != null) await ScanAsync(parent);
        };
        list.MouseDoubleClick += async (_, _) =>
        {
            if (list.SelectedItem is ListBoxItem { Tag: DiskMap.Entry entry }
                && entry.IsFolder)
                await ScanAsync(entry.Path);
        };
        dialog.Loaded += async (_, _) => await ScanAsync(root);
        dialog.Closed += (_, _) => scanCts?.Cancel();
        dialog.ShowDialog();
    }
}
