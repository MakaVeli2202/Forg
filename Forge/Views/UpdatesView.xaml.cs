using Forge.Services.PackageManager;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Forge.Views;

public partial class UpdatesView : UserControl
{
    private readonly List<(string Id, string Name, string Source)> _pending = new();
    private bool _busy;
    internal bool IsOperationActive => _busy;

    public UpdatesView()
    {
        InitializeComponent();
    }

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _busy = true;
        BtnCheckUpdates.IsEnabled = false;
        BtnUpdateAll.IsEnabled = false;

        SetStatus("Scanning installed apps with winget...", 0x9A9088);
        BeginActivity();

        _pending.Clear();

        OutdatedList.Items.Clear();
        OutdatedList.Visibility = Visibility.Collapsed;
        try
        {
            ParseOutdated(await WingetPackageManager.QueryAsync(true));
        }
        catch (Exception ex)
        {
            SetStatus($"Scan failed ({ex.GetType().Name}). Check WinGet and its sources.", 0xF87171);
            return;
        }
        finally
        {
            EndActivity();
            OpProgress.Visibility = Visibility.Collapsed;
            BtnCheckUpdates.IsEnabled = true;
            _busy = false;
        }

        if (_pending.Count == 0)
        {
            SetStatus("No recognized updates. Verify in WinGet if the list looks incomplete.", 0x22C55E);
        }
        else
        {
            OutdatedList.Items.Clear();
            foreach (var app in _pending)
            {
                OutdatedList.Items.Add($"{app.Name}  ->  {app.Id}");
            }
            OutdatedList.Visibility = Visibility.Visible;

            SetStatus($"{_pending.Count} app(s) have updates available.", 0xFFB155);
            BtnUpdateAll.IsEnabled = true;
        }

    }

    private async void UpdateAll_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _pending.Count == 0) return;
        if (MessageBox.Show($"Upgrade all {_pending.Count} listed apps and accept WinGet agreements?",
            "Review updates", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)
            != MessageBoxResult.Yes) return;
        _busy = true;
        BtnCheckUpdates.IsEnabled = false;
        BtnUpdateAll.IsEnabled = false;

        BeginActivity();
        OutdatedList.Items.Clear();
        OutdatedList.Visibility = Visibility.Collapsed;

        int total = _pending.Count;
        int ok = 0, failed = 0;

        for (int i = 0; i < total; i++)
        {
            var (id, name, source) = _pending[i];
            int pct = (int)(i * 100.0 / total);

            SetStatus($"Upgrading {name} ({i + 1} of {total})...", 0x9A9088);
            ShowProgress(pct);

            bool success = await UpgradeSingleAsync(id, name, source);

            if (success) ok++; else failed++;
            if (_pending.Count == 0)
            {
                EndActivity();
                OpProgress.Visibility = Visibility.Collapsed;
                SetStatus("Queue stopped after timeout. Check WinGet before retrying.", 0xF87171);
                BtnCheckUpdates.IsEnabled = true;
                _busy = false;
                return;
            }
        }

        ShowProgress(100);
        EndActivity();

        string summary = failed == 0
            ? $"Done. {ok} app(s) upgraded successfully."
            : $"Finished with {failed} failure(s). {ok} upgraded OK.";

        SetStatus(summary + " Re-check for the latest state.",
            failed == 0 ? 0x22C55Eu : 0xF87171u);

        LogLine(summary);
        OpProgress.Visibility = Visibility.Collapsed;
        BtnCheckUpdates.IsEnabled = true;
        _busy = false;
    }

    private void WindowsUpdate_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "ms-settings:windowsupdate",
                UseShellExecute = true
            });
        }
        catch
        {
            SetStatus("Could not open Windows Update.", 0xF87171);
        }
    }

    private static readonly System.Text.RegularExpressions.Regex TableRowPattern =
        new(
            @"^(?<name>.+?)\s+(?<id>[A-Za-z0-9][A-Za-z0-9._+\-]*)\s+" +
            @"\S+\s+\S+\s+(?<source>winget|msstore)$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    private void ParseOutdated(string output)
    {
        var lines = output
            .Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.TrimEnd())
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .ToList();

        int dataStart = lines.FindIndex(line =>
            line.Contains("-----", StringComparison.OrdinalIgnoreCase));

        if (dataStart < 0)
        {
            return;
        }

        foreach (var line in lines.Skip(dataStart + 1))
        {
            var match = TableRowPattern.Match(line.Trim());

            if (!match.Success)
            {
                continue;
            }

            string id = match.Groups["id"].Value;
            string name = match.Groups["name"].Value;

            if (_pending.Any(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            _pending.Add((id, name, match.Groups["source"].Value.ToLowerInvariant()));
            LogLine($"Found update: {name} ({id})");
        }
    }

    private async Task<bool> UpgradeSingleAsync(string id, string name, string source)
    {
        try
        {
            LogLine($"Starting upgrade: {name}...");

            await new WingetPackageManager().UpgradeAsync(id, source);
            LogLine($"Finished: {name}");
            return true;
        }
        catch (TimeoutException)
        {
            _pending.Clear();
            LogLine("Upgrade timed out. Check status before continuing.");
            return false;
        }
        catch (Exception ex)
        {
            LogLine($"Error upgrading {name}: {ex.GetType().Name}");
            return false;
        }
    }

    private void BeginActivity()
    {
        ActivityLog.Items.Clear();
        ActivityBorder.Visibility = Visibility.Visible;
        OpProgress.IsIndeterminate = true;
        OpProgress.Value = 0;
        OpProgress.Visibility = Visibility.Visible;
        ActivityLog.ScrollIntoView(ActivityLog.Items.Count > 0
            ? ActivityLog.Items[^1]
            : null);
    }

    private void EndActivity()
    {
        OpProgress.IsIndeterminate = false;
    }

    private void ShowProgress(int percent)
    {
        OpProgress.IsIndeterminate = false;
        OpProgress.Value = percent;
    }

    private void LogLine(string message)
    {
        ActivityLog.Items.Add($"[{DateTime.Now:HH:mm:ss}]  {message}");

        if (ActivityLog.Items.Count > 400)
        {
            ActivityLog.Items.RemoveAt(0);
        }

        if (ActivityLog.Items.Count > 0)
        {
            ActivityLog.ScrollIntoView(ActivityLog.Items[^1]);
        }
    }

    private void SetStatus(string message, uint rgb)
    {
        StatusText.Text = message;
        StatusText.Foreground = new SolidColorBrush(
            Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
    }
}
