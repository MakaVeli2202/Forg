using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Forge.Services;
using Microsoft.Win32;

namespace Forge.Views;

public partial class GamingView : UserControl
{
    private readonly GamingPower _power = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Forge", "power-recovery.json"),
        GamingPower.RunPowerCfgAsync);
    private PowerChange? _reviewed;
    private bool _busy;
    internal bool IsOperationActive => _busy;

    public GamingView()
    {
        InitializeComponent();
        Profile.ItemsSource = GamingPower.Profiles;
        Profile.SelectedIndex = 0;
    }

    private GamingProfile Selected => (GamingProfile)Profile.SelectedItem;

    private void Profile_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Profile.SelectedItem is not GamingProfile selected) return;
        Tradeoff.Text = selected.Tradeoff;
        _reviewed = null;
        Apply.IsEnabled = false;
        GamingStatus.Text = "";
    }

    private void OpenSettings_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string uri } || uri is not ("ms-settings:gaming-gamemode" or
            "ms-settings:gaming-gamedvr" or "ms-settings:display-advancedgraphics" or "ms-settings:display"
            or "ms-settings:display-advanced")) return;
        try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { GamingStatus.Text = "Windows could not open this settings page."; }
    }

    private async void Review_Click(object sender, RoutedEventArgs e) => await BusyAsync(async () =>
    {
        _reviewed = null;
        var plan = await _power.PreviewAsync(Selected);
        if (plan.Original == plan.Target)
        {
            GamingStatus.Text = $"{Selected.Name} is already active.";
            return;
        }
        _reviewed = plan;
        GamingStatus.Text = $"Reviewed {Selected.Name}. Current plan: {plan.Original:D}. Proposed plan: {plan.Target:D}. " + Selected.Tradeoff;
    });

    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (_reviewed is not { } plan || _busy) return;
        if (!Confirm($"Activate {Selected.Name}?\n\n{Selected.Tradeoff}\n\nForge records your current plan before applying."))
            return;
        await BusyAsync(async () =>
        {
            _reviewed = null;
            await _power.ApplyAsync(plan);
            GamingStatus.Text = "Power plan changed and verified. Restore previous plan is available here.";
        });
    }

    private async void Restore_Click(object sender, RoutedEventArgs e) => await BusyAsync(async () =>
    {
        var record = _power.Pending();
        if (record == null)
        {
            GamingStatus.Text = "No Forge power change is recorded.";
            return;
        }
        if (!Confirm($"Restore the power plan recorded before the Forge change?\n\n{record.Original:D}")) return;
        _reviewed = null;
        await _power.RestoreAsync(record);
        GamingStatus.Text = "Previous power plan restored and verified.";
    });

    private async void Baseline_Click(object sender, RoutedEventArgs e) => await BusyAsync(async () =>
    {
        var activeTask = _power.ActiveAsync();
        string report = await Task.Run(ReadBaseline);
        var active = await activeTask;
        BaselineOutput.Text = $"Active power plan: {active:D}\n" + report;
        BaselineOutput.Visibility = Visibility.Visible;
        GamingStatus.Text = "Baseline read. No settings changed.";
    });

    private static string ReadBaseline()
    {
        var (cpu, cores) = SystemInfoHelper.GetCpuInfo();
        var (ram, _) = SystemInfoHelper.GetMemoryInfo();
        List<(string Name, long Bytes)> workloads = [];
        foreach (Process process in Process.GetProcesses())
        {
            using (process)
            {
                try { workloads.Add((process.ProcessName, process.WorkingSet64)); }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            }
        }
        var modes = DisplayModeDiagnostics.ReadDesktopModes();
        string display = modes.Count > 0 ? string.Join("\n", modes) : "Desktop display modes unavailable.";
        return $"CPU: {cpu} ({cores} cores)\nGPU: {SystemInfoHelper.GetGpuInfo()}\nRAM: {ram:N1} GiB\n{display}\n\n" +
            "Largest process working sets (instantaneous snapshot)\n" +
            string.Join("\n", workloads.OrderByDescending(item => item.Bytes).Take(8)
                .Select(item => $"{item.Name}  {item.Bytes / (1024d * 1024):N0} MiB"));
    }

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog { Filter = "Forge power profile (*.json)|*.json" };
        if (picker.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            Profile.SelectedItem = GamingPower.Import(picker.FileName);
            _reviewed = null;
            Apply.IsEnabled = false;
            GamingStatus.Text = "Profile selected. Preview it before applying.";
        }
        catch (Exception ex) when (IsExpected(ex)) { GamingStatus.Text = "Could not read this Forge profile."; }
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        var picker = new SaveFileDialog { Filter = "Forge power profile (*.json)|*.json", FileName = "forge-power.json" };
        if (picker.ShowDialog(Window.GetWindow(this)) != true) return;
        try { GamingPower.Export(picker.FileName, Selected); GamingStatus.Text = "Selected profile exported."; }
        catch (Exception ex) when (IsExpected(ex)) { GamingStatus.Text = "Could not save the profile."; }
    }

    private bool Confirm(string message) => MessageBox.Show(Window.GetWindow(this), message, "Power plan",
        MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    private async Task BusyAsync(Func<Task> action)
    {
        if (_busy) return;
        _busy = true;
        Profile.IsEnabled = Review.IsEnabled = Apply.IsEnabled = Restore.IsEnabled =
            Import.IsEnabled = Export.IsEnabled = Baseline.IsEnabled = false;
        try { await action(); }
        catch (Exception ex) when (IsExpected(ex)) { GamingStatus.Text = ex.Message; }
        finally
        {
            _busy = false;
            Profile.IsEnabled = Review.IsEnabled = Restore.IsEnabled =
                Import.IsEnabled = Export.IsEnabled = Baseline.IsEnabled = true;
            Apply.IsEnabled = _reviewed != null;
        }
    }

    private static bool IsExpected(Exception ex) => ex is IOException or UnauthorizedAccessException or InvalidDataException
        or JsonException or InvalidOperationException or TimeoutException or System.ComponentModel.Win32Exception;
}
