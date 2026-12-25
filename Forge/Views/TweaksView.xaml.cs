using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Forge.Models;
using Forge.Services;

namespace Forge.Views;

public partial class TweaksView : UserControl
{
    private const string UltimatePerfId = "AddUltPerf";

    private readonly TweakService _tweakService = new();
    private ICollectionView? _view;
    private bool _isBusy;
    internal bool IsOperationActive => _isBusy;
    private bool _suppressComboEvents;

    public TweaksView()
    {
        InitializeComponent();

        Loaded += TweaksView_Loaded;
        _tweakService.Log += TweakService_Log;
    }

    private void TweaksView_Loaded(
        object sender,
        RoutedEventArgs e)
    {
        if (_view != null)
        {
            return;
        }

        var tweaks = _tweakService.LoadTweaks();

        foreach (var tweak in tweaks)
        {
            tweak.IsApplied = SafeState(tweak);
        }

        TweaksList.ItemsSource = tweaks;

        _view = CollectionViewSource.GetDefaultView(tweaks);

        _view.GroupDescriptions.Add(
            new PropertyGroupDescription(nameof(TweakItem.Group)));

        _view.Filter = FilterTweak;

        SearchBox.TextChanged += SearchBox_TextChanged;
    }

    private bool? SafeState(TweakItem tweak)
    {
        try
        {
            if (tweak.Id == UltimatePerfId)
            {
                return _tweakService.GetUltimatePerformanceActive();
            }

            return _tweakService.GetAppliedState(tweak);
        }
        catch
        {
            return null;
        }
    }

    private bool FilterTweak(object item)
    {
        if (item is not TweakItem tweak)
        {
            return false;
        }

        string group = SelectedGroupName();

        if (group.Length > 0 &&
            !string.Equals(tweak.Group, group, StringComparison.Ordinal))
        {
            return false;
        }

        string query = SearchBox.Text.Trim();

        if (query.Length == 0)
        {
            return true;
        }

        return tweak.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               (tweak.Description?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
               tweak.Group.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private string SelectedGroupName() =>
        GroupFilterList.SelectedItem is ListBoxItem item &&
        item.Tag is string tag
            ? tag
            : string.Empty;

    private void GroupFilterList_SelectionChanged(
        object sender,
        SelectionChangedEventArgs e)
    {
        _view?.Refresh();
    }

    private void SearchBox_TextChanged(
        object sender,
        TextChangedEventArgs e)
    {
        SearchPlaceholder.Visibility =
            SearchBox.Text.Length == 0
                ? Visibility.Visible
                : Visibility.Collapsed;

        _view?.Refresh();
    }

    private void ComboSelector_Loaded(
        object sender,
        RoutedEventArgs e)
    {
        if (sender is not ComboBox combo ||
            combo.Tag is not TweakItem tweak ||
            tweak.ComboItems == null)
        {
            return;
        }

        _suppressComboEvents = true;

        try
        {
            string? current = null;

            if (tweak.Registry is { Count: > 0 })
            {
                try
                {
                    current = _tweakService.GetComboState(tweak);
                }
                catch
                {
                    current = null;
                }
            }

            combo.SelectedItem = current ?? tweak.ComboItems[0];
        }
        finally
        {
            _suppressComboEvents = false;
        }
    }

    private async void ComboSelector_SelectionChanged(
        object sender,
        SelectionChangedEventArgs e)
    {
        if (_suppressComboEvents ||
            _isBusy ||
            sender is not ComboBox combo ||
            combo.Tag is not TweakItem tweak ||
            combo.SelectedItem is not string state)
        {
            return;
        }

        if (!Confirm(tweak, tweak.Id == "changedns" ? $"Set DNS on all active adapters to {state}" : $"Set to {state}"))
        {
            _suppressComboEvents = true;
            try { combo.SelectedItem = e.RemovedItems.Cast<object>().FirstOrDefault(); }
            finally { _suppressComboEvents = false; }
            return;
        }

        await RunExclusiveAsync(
            $"Setting {tweak.Name}: {state}",
            ct => _tweakService.ApplyComboAsync(tweak, state, ct),
            () => tweak.IsApplied = SafeState(tweak));
    }

    private async void RunTweakButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (_isBusy ||
            sender is not Button button ||
            button.Tag is not TweakItem tweak)
        {
            return;
        }

        if (!Confirm(tweak, "Run")) return;
        switch (tweak.Id)
        {
            case "OOSUbutton":
                await RunExclusiveAsync(
                    "Opening O&O website...",
                    ct => _tweakService.RunOosuAsync(ct));
                break;

            default:
                await RunExclusiveAsync(
                    $"Running {tweak.Name}...",
                    ct => _tweakService.ApplyAsync(tweak, ct),
                    () => tweak.IsApplied = SafeState(tweak));
                break;
        }
    }

    private void ApplyToggle_Loaded(
        object sender,
        RoutedEventArgs e)
    {
        if (sender is not Button button ||
            button.Tag is not TweakItem tweak)
        {
            return;
        }

        RefreshToggleLabel(button, tweak);
    }

    private async void ApplyToggle_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (_isBusy ||
            sender is not Button button ||
            button.Tag is not TweakItem tweak)
        {
            return;
        }

        if (tweak.IsApplied == true && tweak.Id != UltimatePerfId && !TweakRecovery.CanRestoreCatalogDefaults(tweak))
        {
            MessageBox.Show(Window.GetWindow(this), TweakRecovery.Describe(tweak),
                "Recovery information", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (!Confirm(tweak, tweak.IsApplied == true
            ? (tweak.Id == UltimatePerfId ? "Switch to Balanced" : "Restore defaults") : "Apply")) return;

        if (tweak.Id == UltimatePerfId)
        {
            bool enable = tweak.IsApplied != true;

            await RunExclusiveAsync(
                enable
                    ? "Enabling Ultimate Performance plan..."
                    : "Switching to Balanced...",
                ct => _tweakService.SetUltimatePerformanceAsync(enable, ct),
                () => RefreshToggleLabel(button, tweak));

            return;
        }

        bool undo = tweak.IsApplied == true;

        await RunExclusiveAsync(
            undo
                ? $"Restoring defaults: {tweak.Name}"
                : $"Applying: {tweak.Name}",
            ct => undo
                ? _tweakService.UndoAsync(tweak, ct)
                : _tweakService.ApplyAsync(tweak, ct),
            () =>
            {
                tweak.IsApplied = SafeState(tweak);
                RefreshToggleLabel(button, tweak);
            });
    }

    private void RefreshToggleLabel(
        Button button,
        TweakItem tweak)
    {
        bool applied = tweak.Id == UltimatePerfId
            ? SafeState(tweak) == true
            : tweak.IsApplied == true;

        button.Content = !applied ? "Apply"
            : tweak.Id == UltimatePerfId ? "Balanced"
            : TweakRecovery.CanRestoreCatalogDefaults(tweak) ? "Restore defaults" : "Recovery info";
        button.Background = new System.Windows.Media.SolidColorBrush(applied
            ? System.Windows.Media.Color.FromRgb(0x82, 0x4A, 0x23)
            : System.Windows.Media.Color.FromRgb(0xFF, 0x7A, 0x00));
    }

    private static bool Confirm(TweakItem tweak, string action) =>
        MessageBox.Show($"{action}: {tweak.Name}?\n\n{tweak.Description}\n\n" +
            $"Registry entries: {tweak.Registry?.Count ?? 0}   Services: {tweak.Services?.Count ?? 0}\n" +
            TweakRecovery.Describe(tweak) + "\\n\\nSome actions require administrator rights.",
            "Review tweak", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)
            == MessageBoxResult.Yes;

    private CancellationTokenSource? _operation;

    private async Task RunExclusiveAsync(
        string statusMessage,
        Func<CancellationToken, Task> action,
        Action? onComplete = null)
    {
        BeginBusy(statusMessage);

        try
        {
            await action(_operation!.Token);
        }
        catch (OperationCanceledException)
        {
            LogLine("Cancelled.");
        }
        catch (Exception ex)
        {
            LogLine($"Error: {ex.Message}");
        }
        finally
        {
            onComplete?.Invoke();
            EndBusy();
        }
    }

    private void BeginBusy(string message)
    {
        _operation = new();
        _isBusy = true;
        SetStatus(message);
        SetButtonsEnabled(false);
    }

    private void EndBusy()
    {
        _operation?.Dispose();
        _operation = null;
        _isBusy = false;
        SetButtonsEnabled(true);
        SetStatus("Ready");
    }

    private void SetButtonsEnabled(bool enabled)
    {
        BtnCancel.IsEnabled = !enabled;
    }

    private void SetStatus(string message) =>
        StatusText.Text = message;

    private void LogLine(string message)
    {
        ActivityLog.AppendText(message + Environment.NewLine);
        ActivityLog.ScrollToEnd();
    }

    private void TweakService_Log(
        object? sender,
        string message)
    {
        Dispatcher.BeginInvoke(() => LogLine(message));
    }

    private void BtnCancel_Click(
        object sender,
        RoutedEventArgs e)
    {
        _operation?.Cancel();
        _tweakService.Cancel();
    }

    private async void BtnGamingPreset_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (_isBusy)
        {
            return;
        }

        string[] gamingTweakIds =
        [
            "GameMode",
            "AddUltPerf",
            "Hiber",
            "DisableBGapps",
            "DeliveryOptimization",
            "Services",
            "Display"
        ];

        var tweaks = _tweakService.LoadTweaks();

        var selected = tweaks
            .Where(t => gamingTweakIds.Contains(t.Id))
            .ToList();

        if (selected.Count != gamingTweakIds.Length)
        {
            MessageBox.Show("The built-in Gaming Preset is incomplete.", "Gaming Preset",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        string plan = string.Join("\n", selected.Select(tweak =>
            $"- {tweak.Name}" + (tweak.IsApplied == true ? " (already applied)" : "")));
        if (MessageBox.Show(Window.GetWindow(this),
            $"Review the Gaming Preset changes:\n\n{plan}\n\n" +
            "Windows settings and service startup may change. Back up before continuing.",
            "Gaming Preset", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)
            != MessageBoxResult.Yes) return;

        BeginBusy($"Applying Gaming Preset ({selected.Count} tweaks)...");

        try
        {
            foreach (var tweak in selected)
            {
                _operation!.Token.ThrowIfCancellationRequested();
                if (tweak.Id == "AddUltPerf")
                {
                    bool active = _tweakService.GetUltimatePerformanceActive();
                    if (!active)
                    {
                        LogLine($"Applying: {tweak.Name}");
                        await _tweakService.SetUltimatePerformanceAsync(true, _operation!.Token);
                    }
                    continue;
                }

                if (tweak.IsApplied == true)
                {
                    LogLine($"Already applied: {tweak.Name}");
                    continue;
                }

                LogLine($"Applying: {tweak.Name}");
                await _tweakService.ApplyAsync(tweak, _operation!.Token);
                tweak.IsApplied = SafeState(tweak);
            }

            LogLine("Gaming Preset applied successfully.");
        }
        catch (OperationCanceledException)
        {
            LogLine("Cancelled.");
        }
        catch (Exception ex)
        {
            LogLine($"Error: {ex.Message}");
        }
        finally
        {
            TweaksList.ItemsSource = null;
            TweaksList.ItemsSource = tweaks;
            EndBusy();
        }
    }
}
