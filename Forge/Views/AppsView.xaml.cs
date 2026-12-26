using System.IO;
using System.Text.Json;
using Microsoft.Win32;
using Forge.Models;
using Forge.Services;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Forge.Views;

public partial class AppsView : UserControl
{
    private List<AppItem> _apps = [];
    private List<AppItem> _visibleApps = [];
    private string _selectedCategory = "All";
    private string _currentOperation = string.Empty;
    private bool _isBusy;
    private bool _isLoaded;

    private readonly InstallService _installService = new();
    private readonly DetectionService _detectionService = new();
    private readonly DispatcherTimer _spinnerTimer = new();
    private int _spinnerIndex;
    private string _statusBase = string.Empty;
    private static readonly string[] SpinnerFrames = ["-", "\\", "|", "/"];

    public AppsView()
    {
        InitializeComponent();

        _spinnerTimer.Interval = TimeSpan.FromMilliseconds(150);
        _spinnerTimer.Tick += SpinnerTimer_Tick;

        SearchBox.TextChanged += SearchBox_TextChanged;
        CategoriesList.SelectionChanged += CategoriesList_SelectionChanged;
        SortComboBox.SelectionChanged += SortComboBox_SelectionChanged;
        Loaded += AppsView_Loaded;
        _installService.ProgressChanged += InstallService_ProgressChanged;
        _installService.OutputLine += InstallService_OutputLine;
    }

    private void SpinnerTimer_Tick(object? sender, EventArgs e)
    {
        _spinnerIndex = (_spinnerIndex + 1) % SpinnerFrames.Length;
        StatusText.Text = $"  {(SpinnerFrames[_spinnerIndex])}  {_statusBase}";
    }

    private async void AppsView_Loaded(
        object sender,
        RoutedEventArgs e)
    {
        if (_isLoaded)
        {
            return;
        }

        _isLoaded = true;

        try
        {
            LogInfo("Loading apps catalog.");

            _apps = AppService.LoadApps();

            if (_apps.Count == 0)
            {
                LogError("No apps available. Check Config/apps.json and reopen Apps.");
                return;
            }
            LogInfo($"Loaded {_apps.Count} applications from the catalog.");

            foreach (var app in _apps)
            {
                if (app.Recommended)
                {
                    app.IsSelected = true;
                }
            }

            try
            {
                await _detectionService.DetectInstalledAppsAsync(_apps);
                LogInfo("Installed apps scan completed.");
            }
            catch (Exception ex)
            {
                LogWarning($"Installed state unavailable ({ex.GetType().Name}). Check App Installer.");
            }

            foreach (var app in _apps)
            {
                if (app.IsInstalled)
                {
                    app.Status = AppStatus.Installed;
                }
            }

            LoadApplications();
            UpdateStatistics();

            CategoriesList.SelectedIndex = 0;
        }
        finally
        {
            SkeletonGrid.Visibility = Visibility.Collapsed;
            AppsContent.Visibility = Visibility.Visible;
        }
    }

    private void LoadApplications(
    IEnumerable<AppItem>? apps = null)
    {
        if (AppsList is null)
        {
            return;
        }

        _visibleApps = (apps ?? GetFilteredApps()).ToList();

        AppsList.ItemsSource = _visibleApps;
        AppsHeaderText.Text = $"Apps ({_visibleApps.Count})";

        if (EmptyState != null)
        {
            EmptyState.Visibility =
                _visibleApps.Count == 0
                    ? Visibility.Visible
                    : Visibility.Collapsed;
        }
    }

    private List<AppItem> GetFilteredApps()
    {
        IEnumerable<AppItem> filtered = _apps;

        switch (_selectedCategory)
        {
            case "Installed":
                filtered = filtered.Where(a => a.IsInstalled);
                break;

            case "Not Installed":
                filtered = filtered.Where(a => !a.IsInstalled);
                break;

            case "Recommended":
                filtered = filtered.Where(a => a.Recommended);
                break;

            case "All":
                break;

            default:
                filtered = filtered.Where(a =>
                    a.Category.Equals(
                        _selectedCategory,
                        StringComparison.OrdinalIgnoreCase));
                break;
        }

        if (!string.IsNullOrWhiteSpace(SearchBox.Text))
        {
            filtered = filtered.Where(a =>
                a.Name.Contains(
                    SearchBox.Text,
                    StringComparison.OrdinalIgnoreCase) ||
                a.Tags.Any(tag => tag.Contains(SearchBox.Text, StringComparison.OrdinalIgnoreCase)));
        }

        return GetSortedApps(filtered.ToList());
    }

    private void SearchBox_TextChanged(
        object sender,
        TextChangedEventArgs e)
    {
        PlaceholderText.Visibility =
            string.IsNullOrWhiteSpace(SearchBox.Text)
                ? Visibility.Visible
                : Visibility.Collapsed;

        FilterApps();
    }

    private void CategoriesList_SelectionChanged(
        object sender,
        SelectionChangedEventArgs e)
    {
        if (CategoriesList.SelectedItem is ListBoxItem item)
        {
            _selectedCategory =
                item.Content?.ToString() ?? "All";
            FilterApps();
        }
    }

    private void FilterApps()
    {
        LoadApplications(GetFilteredApps());
        UpdateStatistics();
    }

    private void SortComboBox_SelectionChanged(
        object sender,
        SelectionChangedEventArgs e)
    {
        FilterApps();
    }

    private List<AppItem> GetSortedApps(List<AppItem> apps)
    {
        if (SortComboBox is null)
        {
            return apps;
        }

        return SortComboBox.SelectedIndex switch
        {
            0 => [.. apps.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase)],
            1 => [.. apps.OrderByDescending(a => a.Name, StringComparer.OrdinalIgnoreCase)],
            2 => [.. apps.OrderBy(a => a.Category, StringComparer.OrdinalIgnoreCase)
                          .ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase)],
            3 => [.. apps.OrderBy(a => a.Publisher, StringComparer.OrdinalIgnoreCase)
                          .ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase)],
            4 => [.. apps.OrderByDescending(a => a.IsInstalled)
                          .ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase)],
            5 => [.. apps.OrderByDescending(a => a.Recommended)
                          .ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase)],
            _ => apps
        };
    }

    private async Task DetectInstalledAppsAsync(bool forceRefresh = false)
    {
        LogInfo(forceRefresh ? "Starting forced installed apps scan." : "Starting installed apps scan (using cache if available).");
        await _detectionService
            .DetectInstalledAppsAsync(_apps, forceRefresh);
        LogInfo("Installed apps scan completed.");

        foreach (var app in _apps)
        {
            if (app.IsInstalled)
            {
                app.Status = AppStatus.Installed;
            }
            else if (app.Status != AppStatus.Available)
            {
                app.Status = AppStatus.Available;
            }
        }

        LoadApplications();
        UpdateStatistics();
    }

    internal bool IsOperationActive => _isBusy;

    private async Task RefreshAfterBatchAsync(List<AppItem> selected, List<AppItem> failed)
    {
        try { await DetectInstalledAppsAsync(forceRefresh: true); }
        catch (Exception ex) { LogWarning($"Rescan failed ({ex.GetType().Name}). Verify installed apps manually."); }
        foreach (var app in selected)
        {
            if (failed.Contains(app)) app.Status = AppStatus.Failed;
            else if (!_installService.StopRequested) app.IsSelected = false;
        }
    }

    private async void BtnDetectInstalled_Click(
        object sender,
        RoutedEventArgs e)
    {
        AppsContent.Visibility = Visibility.Collapsed;
        SkeletonGrid.Visibility = Visibility.Visible;

        try
        {
            await DetectInstalledAppsAsync(forceRefresh: true);
        }
        catch (Exception ex)
        {
            LogError($"Scan failed ({ex.GetType().Name}). Check WinGet.");
        }
        finally
        {
            SkeletonGrid.Visibility = Visibility.Collapsed;
            AppsContent.Visibility = Visibility.Visible;
        }
    }

    private async void BtnInstall_Click(
        object sender,
        RoutedEventArgs e)
    {
        var selectedApps = _apps
            .Where(a => a.IsSelected && !a.IsInstalled)
            .ToList();

        if (!selectedApps.Any())
        {
            LogWarning("Install requested with no applications selected.");

            MessageBox.Show(
                "Please select at least one application.");

            return;
        }

        var chrome = selectedApps
            .FirstOrDefault(a => a.Name.Contains("Chrome", StringComparison.OrdinalIgnoreCase));

        if (chrome is not null)
        {
            selectedApps.Remove(chrome);
            selectedApps.Insert(0, chrome);
        }

        if (MessageBox.Show(
            $"Installing {selectedApps.Count} apps including dependencies. GitHub installers open interactively. WinGet agreements apply to WinGet packages.\n\n{FormatAppList(selectedApps)}\n\nContinue?",
            "Review changes", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)
            != MessageBoxResult.Yes) return;

        try
        {
            _currentOperation = "Installing";

            LogInfo($"Install requested for {selectedApps.Count} app(s): {FormatAppList(selectedApps)}");

            SetBusy(true);

            UpdateStatus(
                "Installing applications...",
                0);

            await _installService
                .InstallAppsAsync(selectedApps);

            var failedApps = selectedApps
                .Where(a => a.Status == AppStatus.Failed)
                .ToList();

            if (_installService.StopRequested) LogWarning("Queue stopped.");
            else if (failedApps.Any())
            {
                LogWarning($"Install completed with failures: {FormatAppList(failedApps)}");
            }
            else
            {
                LogInfo($"Install completed for {FormatAppList(selectedApps)}");
            }

            await RefreshAfterBatchAsync(selectedApps, failedApps);
            UpdateStatistics();
            UpdateStatus(
                _installService.StopRequested ? "Queue stopped." :
                failedApps.Count > 0 ? $"{failedApps.Count} app(s) need attention." : "Installation completed.",
                100,
                true);
            
        }
        catch (Exception ex)
        {
            LogError($"Install failed: {ex.Message}");

            UpdateStatus(
                "Installation failed.",
                0);

            MessageBox.Show(
                ex.Message,
                "Installation Error");
        }
        finally
        {
            StopSpinner();
            InstallProgressBar.IsIndeterminate = false;
            SetBusy(false);
            _currentOperation = string.Empty;
        }
    }

    private void BtnCancel_Click(
     object sender,
     RoutedEventArgs e)
    {
        LogWarning("Cancel requested for the current operation.");

        _installService.Cancel();

        UpdateStatus("Stopping after the current package...", 0);
    }

    private int _statusVersion;

    private async void UpdateStatus(
        string text,
        double progress,
        bool autoReset = false)
    {
        int version = ++_statusVersion;
        _statusBase = text;
        _spinnerIndex = 0;
        StatusText.Text = $"  -  {text}";

        if (progress > 0)
        {
            StopSpinner();
            InstallProgressBar.IsIndeterminate = false;
            InstallProgressBar.Value = progress;
        }
        else
        {
            InstallProgressBar.IsIndeterminate = true;
        }

        InstallProgressBar.Visibility =
            text.Equals("Ready", StringComparison.OrdinalIgnoreCase)
                ? Visibility.Collapsed
                : Visibility.Visible;

        if (progress >= 100 || text.Equals("Ready", StringComparison.OrdinalIgnoreCase))
        {
            StopSpinner();
        }
        else
        {
            StartSpinner();
        }

        if (autoReset)
        {
            await Task.Delay(1500);
            if (version != _statusVersion) return;

            StatusText.Text = "Status: Ready";
            InstallProgressBar.Value = 0;
            InstallProgressBar.Visibility = Visibility.Collapsed;
            StopSpinner();
        }
    }

    private void StartSpinner()
    {
        _spinnerIndex = 0;
        if (!_spinnerTimer.IsEnabled)
        {
            _spinnerTimer.Start();
        }
    }

    private void StopSpinner()
    {
        _spinnerTimer.Stop();
    }

    private async void BtnUpgrade_Click(
        object sender,
        RoutedEventArgs e)
    {
        var selectedApps = _apps
            .Where(a => a.IsSelected && a.IsInstalled)
            .ToList();

        if (!selectedApps.Any())
        {
            LogWarning("Upgrade requested with no installed applications selected.");

            MessageBox.Show(
                "Please select at least one installed application.");

            return;
        }

        if (MessageBox.Show(
            $"Upgrading {selectedApps.Count} apps including dependencies. GitHub installers open interactively. WinGet agreements apply to WinGet packages.\n\n{FormatAppList(selectedApps)}\n\nContinue?",
            "Review changes", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)
            != MessageBoxResult.Yes) return;

        try
        {
            _currentOperation = "Upgrading";

            LogInfo($"Upgrade requested for {selectedApps.Count} app(s): {FormatAppList(selectedApps)}");

            SetBusy(true);

            UpdateStatus(
                "Upgrading applications...",
                0);

            await _installService
                .UpgradeAppsAsync(selectedApps);

            var failedApps = selectedApps
                .Where(a => a.Status == AppStatus.Failed)
                .ToList();

            if (_installService.StopRequested) LogWarning("Queue stopped.");
            else if (failedApps.Any())
            {
                LogWarning($"Upgrade completed with failures: {FormatAppList(failedApps)}");
            }
            else
            {
                LogInfo($"Upgrade completed for {FormatAppList(selectedApps)}");
            }

            await RefreshAfterBatchAsync(selectedApps, failedApps);
            UpdateStatistics();
            UpdateStatus(
                _installService.StopRequested ? "Queue stopped." :
                failedApps.Count > 0 ? $"{failedApps.Count} app(s) need attention." : "Upgrade completed.",
                100,
                true);
            
        }
        catch (Exception ex)
        {
            LogError($"Upgrade failed: {ex.Message}");

            UpdateStatus(
                "Upgrade failed.",
                0);

            MessageBox.Show(
                ex.Message,
                "Upgrade Error");
        }
        finally
        {
            StopSpinner();
            InstallProgressBar.IsIndeterminate = false;
            SetBusy(false);
            _currentOperation = string.Empty;
        }
    }

    private async void BtnUninstall_Click(
        object sender,
        RoutedEventArgs e)
    {
        var selectedApps = _apps
            .Where(a => a.IsSelected && a.IsInstalled)
            .ToList();

        if (!selectedApps.Any())
        {
            LogWarning("Uninstall requested with no installed applications selected.");

            MessageBox.Show(
                "Please select at least one installed application.");

            return;
        }

        string appList = string.Join(
            Environment.NewLine,
            selectedApps.Select(a => $"- {a.Name}"));

        var result = MessageBox.Show(
            $"The following applications will be removed:\n\n{appList}\n\nContinue?",
            "Confirm Uninstall",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning, MessageBoxResult.No);

        if (result != MessageBoxResult.Yes)
        {
            LogInfo($"Uninstall cancelled by user for {FormatAppList(selectedApps)}");

            return;
        }

        try
        {
            _currentOperation = "Uninstalling";

            LogInfo($"Uninstall confirmed for {FormatAppList(selectedApps)}");

            SetBusy(true);

            UpdateStatus(
                "Uninstalling applications...",
                0);

            await _installService
                .UninstallAppsAsync(selectedApps);

            var failedApps = selectedApps
                .Where(a => a.Status == AppStatus.Failed)
                .ToList();

            if (_installService.StopRequested) LogWarning("Queue stopped.");
            else if (failedApps.Any())
            {
                LogWarning($"Uninstall completed with failures: {FormatAppList(failedApps)}");
            }
            else
            {
                LogInfo($"Uninstall completed for {FormatAppList(selectedApps)}");
            }

            await RefreshAfterBatchAsync(selectedApps, failedApps);
            UpdateStatistics();
            UpdateStatus(
                _installService.StopRequested ? "Queue stopped." :
                failedApps.Count > 0 ? $"{failedApps.Count} app(s) need attention." : "Uninstall completed.",
                100,
                true);
            
        }
        catch (Exception ex)
        {
            LogError($"Uninstall failed: {ex.Message}");

            UpdateStatus(
                "Uninstall failed.",
                0);

            MessageBox.Show(
                ex.Message,
                "Uninstall Error");
        }
        finally
        {
            StopSpinner();
            InstallProgressBar.IsIndeterminate = false;
            SetBusy(false);
            _currentOperation = string.Empty;
        }
    }

    private void AppCard_KeyDown(object sender, KeyEventArgs e)
    {
        if (!e.IsRepeat && e.Key is Key.Space or Key.Enter) ToggleCard(sender, e);
    }

    private void AppCard_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) =>
        ToggleCard(sender, e);

    private void ToggleCard(object sender, RoutedEventArgs e)
    {
        if (_isBusy)
        {
            return;
        }

        if (sender is not Border border)
        {
            return;
        }

        if (border.DataContext is not AppItem app)
        {
            return;
        }

        app.IsSelected = !app.IsSelected;

        UpdateStatistics();

        e.Handled = true;
    }

    private void InstallService_ProgressChanged(
       object? sender,
       InstallProgressEventArgs e)
    {
        Dispatcher.Invoke(() =>
        {
            var percent =
                (double)e.Current / e.Total * 100;

            StatusText.Text =
                $"Status: {_currentOperation} {e.AppName} ({e.Current} of {e.Total})";

            LogInfo($"{_currentOperation} {e.AppName} ({e.Current} of {e.Total})");

            InstallProgressBar.IsIndeterminate = false;
            InstallProgressBar.Value = percent;
            InstallProgressBar.Visibility = Visibility.Visible;
        });
    }

    private void InstallService_OutputLine(
        object? sender,
        string line)
    {
        Dispatcher.Invoke(() =>
        {
            if (string.IsNullOrWhiteSpace(_currentOperation))
            {
                return;
            }

            InstallProgressBar.IsIndeterminate = true;

            Log($"      {line}");
        });
    }

    private void UpdateStatistics()
    {
        TotalAppsText.Text =
            _apps.Count.ToString();

        InstalledAppsText.Text =
            _apps.Count(a => a.IsInstalled)
                 .ToString();

        SelectedAppsText.Text =
            _apps.Count(a => a.IsSelected)
                 .ToString();

        RecommendedAppsText.Text =
            _apps.Count(a => a.Recommended)
                 .ToString();

        UpdateSelectionButtons();
    }

    private const string SelectionFileFilter = "Forge app selection (*.json)|*.json";

    private void ImportSelection_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _apps.Count == 0) return;
        var owner = Window.GetWindow(this);
        var dialog = new OpenFileDialog { Filter = SelectionFileFilter };
        if (dialog.ShowDialog(owner) != true) return;

        try
        {
            var ids = AppSelectionFile.Read(dialog.FileName);
            var matched = _apps.Where(app => ids.Contains(AppSelectionFile.Key(app))).ToList();
            var missing = ids.Count - matched.Select(AppSelectionFile.Key)
                .Distinct(StringComparer.OrdinalIgnoreCase).Count();
            if (matched.Count == 0 && ids.Count > 0)
            {
                MessageBox.Show(owner, "None of the saved apps exist in this catalog.", "Import selection");
                return;
            }
            string summary = $"Replace the current selection with {matched.Count} catalog entries?";
            if (missing > 0) summary += $"\n\nUnavailable entries: {missing}";
            summary += "\n\nYou can review your selection before installing.";
            if (MessageBox.Show(owner, summary, "Import selection", MessageBoxButton.YesNo,
                MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            foreach (var app in _apps) app.IsSelected = ids.Contains(AppSelectionFile.Key(app));
            UpdateStatistics();
            LogInfo($"Imported {matched.Count} app selections. Unavailable entries: {missing}.");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {
            MessageBox.Show(owner, "Could not read a valid Forge app selection file.", "Import selection",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ExportSelection_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _apps.Count == 0) return;
        var owner = Window.GetWindow(this);
        var dialog = new SaveFileDialog { Filter = SelectionFileFilter, FileName = "forge-apps.json" };
        if (dialog.ShowDialog(owner) != true) return;

        try
        {
            AppSelectionFile.Save(dialog.FileName, _apps);
            LogInfo("Saved app selections.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(owner, "Could not save the Forge app selection file.", "Export selection",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void BtnSelectAll_Click(
    object sender,
    RoutedEventArgs e)
    {
        foreach (var app in _apps)
        {
            app.IsSelected = true;
        }

        UpdateStatistics();
    }

    private void BtnSelectRecommended_Click(
     object sender,
     RoutedEventArgs e)
    {
        foreach (var app in _apps)
        {
            app.IsSelected = app.Recommended;
        }

        UpdateStatistics();
    }

    private void BtnClearSelection_Click(
     object sender,
     RoutedEventArgs e)
    {
        foreach (var app in _apps)
        {
            app.IsSelected = false;
        }

        UpdateStatistics();
    }

    private void SetBusy(bool busy)
    {
        _isBusy = busy;
        BtnInstall.IsEnabled = !busy;
        BtnUpgrade.IsEnabled = !busy;
        BtnUninstall.IsEnabled = !busy;
        BtnDetectInstalled.IsEnabled = !busy;
        BtnCancel.IsEnabled = busy;
        BtnImportSelection.IsEnabled = !busy;
        BtnExportSelection.IsEnabled = !busy;
        BtnSelectAll.IsEnabled = !busy;
        BtnSelectRecommended.IsEnabled = !busy;
        BtnClearSelection.IsEnabled = !busy;
    }

    public void SetSectionVisibility(string sectionName, bool isVisible)
    {
        if (FindName(sectionName) is not FrameworkElement target)
        {
            return;
        }

        target.Visibility = isVisible
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void Log(string message)
    {
        var entry = $"[{DateTime.Now:HH:mm:ss}] {message}";

        System.Diagnostics.Debug.WriteLine(entry);

        if (ActivityLog is null)
        {
            return;
        }

        Dispatcher.Invoke(() =>
        {
            ActivityLog.AppendText(entry + Environment.NewLine);
            ActivityLog.ScrollToEnd();
        });
    }

    private void LogInfo(string message) => Log($"INFO  {message}");

    private void LogWarning(string message) => Log($"WARN  {message}");

    private void LogError(string message) => Log($"ERROR {message}");

    private static string FormatAppList(IEnumerable<AppItem> apps)
    {
        var names = apps
            .Select(app => OfficialInstaller.For(app) != null ? $"{app.Name} (verified GitHub setup)" : app.IsGitHubSource || !string.IsNullOrEmpty(app.InstallUrl)
                ? $"{app.Name} (manual only)" : app.Name)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .ToList();

        return names.Count == 0
            ? "<none>"
            : string.Join(", ", names);
    }

    private void UpdateSelectionButtons()
    {
        // Null check for controls that may not be initialized yet
        if (BtnSelectAll == null || BtnSelectRecommended == null || BtnClearSelection == null)
        {
            return;
        }

        bool allSelected =
            _apps.Any() &&
            _apps.All(a => a.IsSelected);

        var recommendedApps = _apps.Where(a => a.Recommended).ToList();

        bool recommendedSelected =
            recommendedApps.Any() &&
            _apps.All(a => a.IsSelected == a.Recommended);

        BtnSelectAll.Background = CreateButtonBrush(
            allSelected ? "#FF7A00" : "#252526");
        BtnSelectAll.BorderBrush = CreateButtonBrush(
            allSelected ? "#FF9A2F" : "#3A3A3A");
        BtnSelectAll.Foreground = allSelected
            ? Brushes.White
            : new SolidColorBrush((Color)ColorConverter.ConvertFromString("#E8E0D8"));

        BtnSelectRecommended.Background = CreateButtonBrush(
            recommendedSelected ? "#FF7A00" : "#252526");
        BtnSelectRecommended.BorderBrush = CreateButtonBrush(
            recommendedSelected ? "#FF9A2F" : "#3A3A3A");
        BtnSelectRecommended.Foreground = recommendedSelected
            ? Brushes.White
            : new SolidColorBrush((Color)ColorConverter.ConvertFromString("#E8E0D8"));

        BtnClearSelection.Background = CreateButtonBrush("#252526");
        BtnClearSelection.BorderBrush = CreateButtonBrush("#3A3A3A");
        BtnClearSelection.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#E8E0D8"));
    }

    private static SolidColorBrush CreateButtonBrush(string color)
    {
        var brush = new SolidColorBrush(
            (Color)ColorConverter.ConvertFromString(color));

        brush.Freeze();
        return brush;
    }

}