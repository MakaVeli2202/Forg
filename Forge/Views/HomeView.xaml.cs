using Forge.Models;
using Forge.Services;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace Forge.Views;

public partial class HomeView : UserControl
{
    private const int MaxListItems = 16;

    public HomeView()
    {
        InitializeComponent();

        Loaded += (_, _) => LoadContent();
    }

    private void LoadContent()
    {
        string configDir = Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory,
            "Config");

        var apps = AppService.LoadApps();

        var recommended = apps
            .Where(app => app.Recommended)
            .ToList();

        RecommendedAppsList.ItemsSource = recommended.Take(MaxListItems).ToList();

        RecommendedSummaryText.Text = recommended.Count == 0
            ? "Nothing picked yet."
            : $"{recommended.Count} hand-picked apps - the essentials for every PC.";

        StatAppsText.Text = $"{apps.Count} apps in catalog";

        List<TweakItem> tweaks = [];

        try
        {
            using var doc = JsonDocument.Parse(
                File.ReadAllText(Path.Combine(configDir, "tweaks.json")));

            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var element in doc.RootElement.EnumerateArray())
                {
                    string? category = element.TryGetProperty("category", out var catEl)
                        ? catEl.GetString()
                        : null;

                    if (!string.Equals(category, "Essential Tweaks", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    tweaks.Add(new TweakItem
                    {
                        Id = element.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? "" : "",
                        Name = element.TryGetProperty("name", out var nameEl) ? nameEl.GetString() ?? "" : ""
                    });
                }
            }
        }
        catch
        {
        }

        EssentialTweaksList.ItemsSource = tweaks.Take(MaxListItems).ToList();

        EssentialSummaryText.Text = tweaks.Count == 0
            ? "Catalog unavailable."
            : $"{tweaks.Count} tweaks to review.";

        StatTweaksText.Text = $"{CountArray(Path.Combine(configDir, "tweaks.json"))} tweaks ready";

        _ = LoadSystemInfoAsync();
    }

    private async Task LoadSystemInfoAsync()
    {
        await Task.Run(() =>
        {
            try
            {
                string version = SystemInfoHelper.GetWindowsVersion();
                Dispatcher.Invoke(() => StatusWindows.Text = version);
            }
            catch
            {
                Dispatcher.Invoke(() => StatusWindows.Text = "Windows version unavailable");
            }

            try
            {
                var (cpuName, cores) = SystemInfoHelper.GetCpuInfo();
                Dispatcher.Invoke(() => StatusCpu.Text = cores > 0 ? $"{cpuName} ({cores} cores)" : cpuName);
            }
            catch
            {
                Dispatcher.Invoke(() => StatusCpu.Text = "Unavailable");
            }

            try
            {
                string gpu = SystemInfoHelper.GetGpuInfo();
                Dispatcher.Invoke(() => StatusGpu.Text = gpu);
            }
            catch
            {
                Dispatcher.Invoke(() => StatusGpu.Text = "Unknown GPU");
            }

            try
            {
                var (totalGB, speedMHz) = SystemInfoHelper.GetMemoryInfo();
                Dispatcher.Invoke(() => StatusMemory.Text = totalGB <= 0 ? "Unavailable" : speedMHz > 0 ? $"{totalGB} GB @ {speedMHz} MHz" : $"{totalGB} GB");
            }
            catch
            {
                Dispatcher.Invoke(() => StatusMemory.Text = "Unavailable");
            }

            try
            {
                var (totalGB, freeGB) = SystemInfoHelper.GetStorageInfo();
                Dispatcher.Invoke(() =>
                {
                    string free = freeGB >= 1024 ? $"{freeGB / 1024.0:F1} TB" : $"{freeGB:F1} GB";
                    string total = totalGB >= 1024 ? $"{totalGB / 1024.0:F1} TB" : $"{totalGB:F1} GB";
                    StatusStorage.Text = totalGB <= 0 ? "Unavailable" : $"{free} free / {total} total";
                });
            }
            catch
            {
                Dispatcher.Invoke(() => StatusStorage.Text = "Unavailable");
            }
        });
    }

    private static int CountArray(string path)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));

            return doc.RootElement.ValueKind == JsonValueKind.Array
                ? doc.RootElement.GetArrayLength()
                : 0;
        }
        catch
        {
            return 0;
        }
    }

    private void HomeGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Primitives.UniformGrid grid) return;
        grid.Columns = grid == FeatureCards ? (e.NewSize.Width < 940 ? 2 : 4)
            : (e.NewSize.Width < 720 ? 1 : 2);
    }

    private void Navigate_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string page)
        {
            (Window.GetWindow(this) as MainWindow)?.NavigateTo(page);
        }
    }

}
