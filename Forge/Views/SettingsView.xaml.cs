using Forge.Services;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Forge.Views;

public partial class SettingsView : UserControl
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "Forge";

    private bool _loading = true;

    public SettingsView()
    {
        InitializeComponent();
        AutoUpdate.IsChecked = AutoEnabled;

        Loaded += (_, _) =>
        {
            VersionText.Text =
                $"Version {Current}";

            bool elevated = new WindowsPrincipal(WindowsIdentity.GetCurrent())
                .IsInRole(WindowsBuiltInRole.Administrator);

            ElevationText.Text = elevated ? "Running elevated" : "Not elevated";
            ElevationText.Foreground = elevated
                ? System.Windows.Media.Brushes.LightGreen
                : System.Windows.Media.Brushes.OrangeRed;

            _loading = true;
            try { StartupCheck.IsChecked = IsStartupEnabled(); }
            catch { StartupCheck.IsEnabled = false; StartupCheck.ToolTip = "Cannot read sign-in settings."; }
            _loading = false;
        };
    }

    internal static readonly Version Current = Version.Parse(typeof(SettingsView).Assembly.GetName().Version!.ToString(3));
    private const string Preferences = @"HKEY_CURRENT_USER\Software\Forg.MakaVeli2202";
    internal static bool AutoEnabled
    {
        get { try { return Registry.GetValue(Preferences, "CheckUpdates", 0) is 1; } catch { return false; } }
    }

    private void AutoUpdate_Click(object sender, RoutedEventArgs e)
    {
        try { Registry.SetValue(Preferences, "CheckUpdates", AutoUpdate.IsChecked == true ? 1 : 0); }
        catch { AutoUpdate.IsChecked = AutoEnabled; UpdateStatus.Text = "Could not save preference."; }
    }

    private CancellationTokenSource? active;
    public bool IsOperationActive => active != null;
    private Version? offered;

    private void CancelUpdate_Click(object sender, RoutedEventArgs e) => active?.Cancel();

    private async void Update_Click(object sender, RoutedEventArgs e)
    {
        if (active != null) return;
        using var cancel = new CancellationTokenSource();
        active = cancel;
        UpdateButton.IsEnabled = AutoUpdate.IsEnabled = false;
        CancelUpdate.Visibility = Visibility.Visible;
        UpdateStatus.Text = "Checking stable releases…";
        var requested = offered;
        offered = null;
        UpdateButton.Content = "Check for updates";
        try
        {
            await OfficialInstaller.ForgeSetup.RunAsync(_ => { }, cancel.Token,
                proceed: version =>
                {
                    cancel.Token.ThrowIfCancellationRequested();
                    if (version <= Current)
                    {
                        UpdateStatus.Text = $"Up to date · Forge {Current}";
                        return false;
                    }
                    if (requested != version)
                    {
                        offered = version;
                        UpdateStatus.Text = $"Forge {version} available";
                        UpdateButton.Content = "Download update";
                        return false;
                    }
                    UpdateStatus.Text = $"Downloading Forge {version}…";
                    return true;
                },
                progress: percent => UpdateStatus.Text = $"Downloading Forge {requested} · {percent}%",
                handoff: StartUpdate);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            UpdateStatus.Text = "Update cancelled.";
        }
        catch (Exception)
        {
            UpdateStatus.Text = "Update unavailable or verification failed. Please retry.";
            UpdateButton.Content = "Retry";
        }
        finally
        {
            active = null;
            UpdateButton.IsEnabled = AutoUpdate.IsEnabled = true;
            CancelUpdate.Visibility = Visibility.Collapsed;
        }
    }

    private bool StartUpdate(string path, Version version, string digest, int size)
    {
        CancelUpdate.Visibility = Visibility.Collapsed;
        UpdateStatus.Text = $"Verified Forge {version} · SHA-256";
        if (MessageBox.Show(Window.GetWindow(this), $"Forge {version} verified. Close Forge and run Setup now?",
            "Forge update", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
        {
            UpdateStatus.Text = "Installation cancelled.";
            return false;
        }
        using var reader = new StreamReader(typeof(SettingsView).Assembly.GetManifestResourceStream("FinishUpdate.ps1")!);
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory,
            ArgumentList = { "-NoProfile", "-NonInteractive", "-Command",
                "& {\n" + reader.ReadToEnd() + "\n} $env:FORGE_SETUP $env:FORGE_TARGET $env:FORGE_HASH $env:FORGE_SIZE $env:FORGE_PID" }
        };
        start.Environment["FORGE_SETUP"] = path;
        start.Environment["FORGE_TARGET"] = version.ToString();
        start.Environment["FORGE_HASH"] = digest;
        start.Environment["FORGE_SIZE"] = size.ToString();
        start.Environment["FORGE_PID"] = Environment.ProcessId.ToString();
        using var helper = Process.Start(start) ?? throw new InvalidOperationException();
        UpdateStatus.Text = "Closing Forge for installation…";
        active = null;
        Application.Current.Shutdown();
        return true;
    }

    private static string ConfigPath =>
        Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Config");

    private static bool IsStartupEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);

        return key?.GetValue(RunValueName) != null;
    }

    private void OpenConfig_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = ConfigPath,
                UseShellExecute = true
            });
        }
        catch
        {
            MessageBox.Show("Could not open the configuration folder.", "Forge");
        }
    }

    private void ReloadCatalogs_Click(object sender, RoutedEventArgs e)
    {
        MessageBox.Show(
            "Reopen Apps to reload apps.json. Tweak commands are built into Forge.",
            "Forge",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void ClearCache_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show("Clear cached app detection results?", "Forge", MessageBoxButton.YesNo,
            MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        bool cleared = Services.AppCacheService.Clear();

        MessageBox.Show(
            cleared ? "App cache cleared. Reopen Apps for a fresh scan." : "Could not delete the cache.",
            "Forge",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void Startup_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath);

            if (StartupCheck.IsChecked == true)
            {
                string exe = Environment.ProcessPath ?? string.Empty;

                if (!string.IsNullOrEmpty(exe))
                {
                    key.SetValue(RunValueName, $"\"{exe}\"");
                }
            }
            else
            {
                key.DeleteValue(RunValueName, throwOnMissingValue: false);
            }
        }
        catch
        {
            _loading = true;
            StartupCheck.IsChecked = !StartupCheck.IsChecked;
            _loading = false;
            MessageBox.Show("Could not change sign-in settings.", "Forge");
        }
    }
}
