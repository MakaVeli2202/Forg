using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace Forge.Views;

public partial class DriversView : UserControl
{
    private record DeviceInfo(
        string Name,
        string PnpId,
        string Class,
        int ErrorCode,
        bool Present);

    private readonly List<DeviceInfo> _devices = new();
    private bool _scanning;
    internal bool IsOperationActive => _scanning;

    public DriversView()
    {
        InitializeComponent();
    }

    private async void Scan_Click(object sender, RoutedEventArgs e)
    {
        if (_scanning) return;
        _scanning = true;
        BtnScan.IsEnabled = false;

        await ScanCoreAsync();

        BtnScan.IsEnabled = true;
        _scanning = false;
    }

    private async Task ScanCoreAsync()
    {
        StatusText.Text = "Scanning hardware devices via WMI...";
        StatusText.Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0x90, 0x88));
        DeviceList.Items.Clear();

        _devices.Clear();
        ChipTotal.Text = ChipProblem.Text = ChipOk.Text = "-";
        OemPanel.Visibility = Visibility.Collapsed;

        try
        {
            string json = await RunPowerShellAsync(
                "Get-CimInstance Win32_PnPEntity | Select-Object Name,PNPDeviceID,PNPClass,ConfigManagerErrorCode,Present | ConvertTo-Json -Compress");

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            IEnumerable<JsonElement> items =
                root.ValueKind == JsonValueKind.Array
                    ? root.EnumerateArray()
                    : new[] { root.Clone() };

            foreach (var item in items)
            {
                string name = item.TryGetProperty("Name", out var n) && n.ValueKind == JsonValueKind.String
                    ? n.GetString() ?? ""
                    : "";

                if (string.IsNullOrWhiteSpace(name))
                {
                    name = "(Unknown device)";
                }

                string pnp = item.TryGetProperty("PNPDeviceID", out var p) && p.ValueKind == JsonValueKind.String
                    ? p.GetString() ?? ""
                    : "";

                string cls = item.TryGetProperty("PNPClass", out var c) && c.ValueKind == JsonValueKind.String &&
                             !string.IsNullOrWhiteSpace(c.GetString())
                    ? c.GetString()!
                    : "Other";

                int code = item.TryGetProperty("ConfigManagerErrorCode", out var ec) &&
                           ec.ValueKind == JsonValueKind.Number
                    ? ec.GetInt32()
                    : 0;

                bool present = true;
                if (item.TryGetProperty("Present", out var pr) &&
                    pr.ValueKind == JsonValueKind.False)
                {
                    present = false;
                }

                if (!present)
                {
                    continue;
                }

                _devices.Add(new DeviceInfo(name, pnp, cls, code, present));
            }

            if (_devices.Count == 0) throw new InvalidDataException("No present devices returned.");
            RenderList();
            DetectOemTools();
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Scan failed: {ex.Message}";
            StatusText.Foreground = new SolidColorBrush(Color.FromRgb(0xF8, 0x71, 0x71));
        }
    }

    private void SetMsg(string message, uint rgb)
    {
        StatusText.Text = message;
        StatusText.Foreground = new SolidColorBrush(
            Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
    }

    private void LogRow(string message)
    {
        DeviceList.Items.Add(new TextBlock
        {
            Text = $"[{DateTime.Now:HH:mm:ss}]  {message}",
            FontFamily = new FontFamily("Consolas"),
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0x90, 0x88)),
            Margin = new Thickness(2, 1, 0, 1),
            TextWrapping = TextWrapping.Wrap
        });

        if (DeviceList.Items.Count > 0)
        {
            DeviceList.ScrollIntoView(DeviceList.Items[^1]);
        }
    }

    private static Task<string> RunPowerShellAsync(string command) =>
        Forge.Services.ProcessRunner.ExecuteAsync(new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            ArgumentList = { "-NoProfile", "-NonInteractive", "-Command", "$ErrorActionPreference='Stop'; " + command },
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        }, TimeSpan.FromMinutes(3));

    private void RenderList()
    {
        DeviceList.Items.Clear();

        string filter = (FilterBox.SelectedItem as ComboBoxItem)?.Content as string ?? "All devices";

        var shown = _devices
            .Where(d => DriverFilter.Matches(filter, Classify(d.Class), d.ErrorCode))
            .OrderByDescending(d => d.ErrorCode != 0)
            .ThenBy(d => Classify(d.Class))
            .ThenBy(d => d.Name)
            .ToList();

        int problems = _devices.Count(d => d.ErrorCode != 0);

        foreach (var d in shown)
        {
            bool bad = d.ErrorCode != 0;

            var row = new Border
            {
                Background = new SolidColorBrush(bad
                    ? Color.FromRgb(0x2A, 0x14, 0x15)
                    : Color.FromArgb(0, 0, 0, 0)),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 7, 10, 7),
                Margin = new Thickness(0, 1, 0, 1)
            };

            var grid = new Grid { };

            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(260) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var glyph = new TextBlock
            {
                Text = bad ? "\u26A0" : "\u2713",
                FontSize = 13,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(bad
                    ? Color.FromRgb(0xF8, 0x71, 0x71)
                    : Color.FromRgb(0x22, 0xC5, 0x5E)),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(glyph, 0);

            var nameBlock = new TextBlock
            {
                Text = d.Name,
                Foreground = new SolidColorBrush(bad
                    ? Color.FromRgb(0xFF, 0xF3, 0xE8)
                    : Color.FromRgb(0xE8, 0xE0, 0xD8)),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                ToolTip = $"{d.Name}\n{d.PnpId}"
            };
            Grid.SetColumn(nameBlock, 1);

            var badge = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0x2D, 0x2D, 0x30)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x2A, 0x2A, 0x2A)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 2, 8, 2),
                Child = new TextBlock
                {
                    Text = Classify(d.Class).ToUpperInvariant(),
                    FontSize = 9.5,
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0x90, 0x88)),
                    VerticalAlignment = VerticalAlignment.Center
                },
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(badge, 2);

            var spacer = new TextBlock();
            Grid.SetColumn(spacer, 3);

            var statusBlock = new TextBlock
            {
                Text = DescribeCode(d.ErrorCode),
                FontSize = 11,
                Foreground = new SolidColorBrush(bad
                    ? Color.FromRgb(0xF8, 0x71, 0x71)
                    : Color.FromRgb(0x6E, 0x64, 0x60)),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(statusBlock, 4);

            grid.Children.Add(glyph);
            grid.Children.Add(nameBlock);
            grid.Children.Add(badge);
            grid.Children.Add(spacer);
            grid.Children.Add(statusBlock);

            var uninstallBtn = new Button
            {
                Content = "Uninstall",
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Height = 26,
                Padding = new Thickness(10, 0, 10, 0),
                Margin = new Thickness(10, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = $"Uninstall the driver for this device ({d.PnpId})"
            };
            uninstallBtn.Style = (Style)FindResource("ForgeButtonStyle");
            var captured = d;
            uninstallBtn.Click += async (_, _) => await UninstallDeviceAsync(captured);
            Grid.SetColumn(uninstallBtn, 5);

            grid.Children.Add(uninstallBtn);

            row.Child = grid;
            DeviceList.Items.Add(row);
        }

        ChipTotal.Text = _devices.Count.ToString();
        ChipProblem.Text = problems.ToString();
        ChipOk.Text = (_devices.Count - problems).ToString();

        StatusText.Text = problems > 0
            ? $"{shown.Count} device(s) shown - {problems} need attention (yellow warning in Device Manager)."
            : $"All {_devices.Count} present devices report healthy driver state.";

        StatusText.Foreground = new SolidColorBrush(problems > 0
            ? Color.FromRgb(0xFF, 0xB1, 0x55)
            : Color.FromRgb(0x22, 0xC5, 0x5E));
    }

    private static string Classify(string pnpClass)
    {
        switch ((pnpClass ?? "").ToLowerInvariant())
        {
            case "display":
                return "Display";
            case "media":
            case "audioendpoint":
            case "audioprocessor":
                return "Audio";
            case "bluetooth":
                return "Bluetooth";
            case "net":
                return "Network";
            case "usb":
                return "USB";
            case "diskdrive":
            case "hdc":
            case "scsiadapter":
            case "volume":
                return "Storage";
            case "mouse":
            case "keyboard":
            case "hidclass":
                return "Input";
            default:
                return "Other";
        }
    }

    private static string DescribeCode(int code)
    {
        return code switch
        {
            0 => "Working correctly",
            1 => "Not configured correctly",
            3 => "Driver is corrupted",
            10 => "Device cannot start",
            12 => "Not enough resources",
            14 => "Restart required",
            18 => "Drivers must be reinstalled",
            19 => "Registry configuration corrupted",
            21 => "Windows is removing this device",
            22 => "Device is disabled",
            24 => "Device is not working",
            28 => "DRIVERS NOT INSTALLED",
            31 => "Not working properly",
            37 => "Driver initialization failed",
            39 => "Driver files corrupted",
            43 => "Stopped due to a problem",
            45 => "Device not connected",
            _ => $"Problem (code {code})"
        };
    }

    private void Filter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_devices.Count > 0)
        {
            RenderList();
        }
    }

    private void WindowsUpdate_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "ms-settings:windowsupdate-optionalupdates",
                UseShellExecute = true
            });
        }
        catch
        {
            SetMsg("Could not open the Windows tool.", 0xF87171);
        }
    }

    private async void RestorePoint_Click(object sender, RoutedEventArgs e)
    {
        if (_scanning || MessageBox.Show("Create a Windows restore point?", "Forge",
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        _scanning = true;
        try
        {
            StatusText.Text = "Creating restore point...";
            await RunPowerShellAsync(
                "Checkpoint-Computer -Description 'Forge Driver Work' -RestorePointType MODIFY_SETTINGS -WarningAction Stop");
            StatusText.Text = "Restore point created.";
            StatusText.Foreground = new SolidColorBrush(Color.FromRgb(0x22, 0xC5, 0x5E));
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Restore point unconfirmed. Check System Protection and administrator access. {ex.Message}";
            StatusText.Foreground = new SolidColorBrush(Color.FromRgb(0xF8, 0x71, 0x71));
        }
        finally { _scanning = false; }
    }

    private void DeviceManager_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "devmgmt.msc"),
                UseShellExecute = true
            });
        }
        catch
        {
            SetMsg("Could not open the Windows tool.", 0xF87171);
        }
    }

    private async Task UninstallDeviceAsync(DeviceInfo device)
    {
        if (_scanning || string.IsNullOrWhiteSpace(device.PnpId)) return;
        var confirm = MessageBox.Show(
            $"Remove the driver for:\n\n{device.Name}\n\n{device.PnpId}\n\n" +
            "This removes the device instance. The driver package may remain installed. " +
            "Windows may reinstall it automatically, or you can reinstall it manually afterwards.\n\n" +
            "Continue?",
            "Uninstall Driver",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning, MessageBoxResult.No);

        if (confirm != MessageBoxResult.Yes) return;

        _scanning = true;
        SetMsg($"Removing driver: {device.Name}...", 0xFFB155);
        LogRow($"Removing device: {device.Name}");

        try
        {
            bool ok = await Task.Run(() =>
            {
                var psi = new ProcessStartInfo
                {
                    FileName = Path.Combine(Environment.SystemDirectory, "pnputil.exe"),
                    ArgumentList = { "/remove-device", device.PnpId },
                    UseShellExecute = true,
                    Verb = "runas",
                    CreateNoWindow = true
                };

                try
                {
                    using var p = Process.Start(psi);
                    if (p == null) return false;
                    if (!p.WaitForExit(60000)) throw new TimeoutException("Device removal still pending.");
                    return p.ExitCode == 0;
                }
                catch (System.ComponentModel.Win32Exception)
                {
                    return false; // user cancelled UAC / not elevated
                }
            });

            if (ok)
            {
                SetMsg("Driver removed. Re-scanning devices...", 0x22C55E);
                await ScanCoreAsync();
            }
            else
            {
                SetMsg("Could not remove the driver (permission denied or operation cancelled).", 0xF87171);
                LogRow("! Failed to remove device - it may require administrator approval.");
            }
        }
        catch (Exception ex)
        {
            SetMsg($"Uninstall failed: {ex.Message}", 0xF87171);
            LogRow("! " + ex.Message);
        }

        finally { _scanning = false; }
    }

    private void DetectOemTools()
    {
        var candidates = new (string Match, string Label)[]
        {
            ("Lenovo Vantage", "Lenovo Vantage"),
            ("Commercial Vantage", "Lenovo Vantage"),
            ("Dell Command Update", "Dell Command Update"),
            ("SupportAssist", "Dell SupportAssist"),
            ("HP Support Assistant", "HP Support Assistant"),
            ("Intel Driver & Support Assistant", "Intel DSA"),
            ("NVIDIA App", "NVIDIA App"),
            ("GeForce Experience", "GeForce Experience"),
            ("AMD Software", "AMD Adrenalin")
        };

        var found = new List<(string Label, string ExePath)>();

        string[] roots =
        {
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
            @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
        };

        foreach (var root in roots)
        {
            using var key = Registry.LocalMachine.OpenSubKey(root);
            if (key == null) continue;

            foreach (var sub in key.GetSubKeyNames())
            {
                using var item = key.OpenSubKey(sub);
                if (item == null) continue;

                string name = item.GetValue("DisplayName") as string ?? "";
                if (string.IsNullOrWhiteSpace(name)) continue;

                foreach (var (matchPart, label) in candidates)
                {
                    if (!name.Contains(matchPart, StringComparison.OrdinalIgnoreCase)) continue;

                    string rawIcon = item.GetValue("DisplayIcon") as string ?? "";
                    string exe = rawIcon.Split(',')[0].Trim().Trim('"');

                    if (exe.Length > 0 && File.Exists(exe))
                    {
                        if (!found.Any(f => f.Label == label))
                        {
                            found.Add((label, exe));
                        }
                    }

                    break;
                }
            }
        }

        OemTools.Children.Clear();

        if (found.Count == 0)
        {
            OemPanel.Visibility = Visibility.Collapsed;
            return;
        }

        foreach (var (label, exe) in found.Take(6))
        {
            var btn = new Button
            {
                Content = $"Open {label}",
                Style = (Style)FindResource("ForgeButtonStyle"),
                Margin = new Thickness(0, 0, 10, 0)
            };
            btn.Click += (_, _) =>
            {
                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = exe,
                        UseShellExecute = true
                    });
                }
                catch
                {
                }
            };
            OemTools.Children.Add(btn);
        }

        OemPanel.Visibility = Visibility.Visible;
    }
}
