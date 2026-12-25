using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Forge.Services;
using Microsoft.Win32;

namespace Forge.Views;

public partial class IsoView : UserControl
{
    private CancellationTokenSource? _work;
    internal bool IsOperationActive => _work != null;

    public IsoView()
    {
        InitializeComponent();
        Unloaded += (_, _) => _work?.Cancel();
        Expected.TextChanged += (_, _) =>
        {
            Status.Text = Actual.Text = "";
            Progress.Value = 0;
        };
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => _work?.Cancel();

    private async void Verify_Click(object sender, RoutedEventArgs e)
    {
        string expected = Expected.Text.Trim();
        if (expected.Length != 64 || !expected.All(Uri.IsHexDigit))
        {
            Status.Text = "Enter all 64 hexadecimal characters.";
            return;
        }

        var dialog = new OpenFileDialog { Filter = "Windows image (*.iso)|*.iso" };
        if (dialog.ShowDialog() != true) return;
        using var cancel = new CancellationTokenSource();
        _work = cancel;
        ShowCreate.IsEnabled = false;
        Choose.IsEnabled = Expected.IsEnabled = false;
        Cancel.IsEnabled = true;
        Actual.Clear();
        Progress.Value = 0;
        Status.Text = $"Reading {dialog.SafeFileName}…";
        try
        {
            await using var file = new FileStream(dialog.FileName, FileMode.Open, FileAccess.Read,
                FileShare.Read, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
            var progress = new Progress<int>(value => Progress.Value = value);
            Actual.Text = await IsoVerifier.HashAsync(file, progress, cancel.Token);
            Status.Text = dialog.SafeFileName + (Actual.Text.Equals(expected, StringComparison.OrdinalIgnoreCase)
                ? " matches the supplied hash." : " does not match. Do not use this image.");
        }
        catch (OperationCanceledException) { Status.Text = "Verification cancelled."; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Status.Text = "Could not read the file. Check its size and permissions.";
        }
        finally
        {
            _work = null;
            ShowCreate.IsEnabled = true;
            Choose.IsEnabled = Expected.IsEnabled = true;
            Cancel.IsEnabled = false;
        }
    }
    private void ShowVerify_Click(object sender, RoutedEventArgs e)
    {
        AuthoringPanel.Visibility = Visibility.Collapsed;
        VerificationPanel.Visibility = Visibility.Visible;
        ShowVerify.IsEnabled = false;
        ShowCreate.IsEnabled = true;
        Expected.Focus();
    }

    private void ShowCreate_Click(object sender, RoutedEventArgs e)
    {
        VerificationPanel.Visibility = Visibility.Collapsed;
        AuthoringPanel.Visibility = Visibility.Visible;
        ShowVerify.IsEnabled = true;
        ShowCreate.IsEnabled = false;
        RefreshAuthoring();
        BrowseSource.Focus();
    }

    private void RefreshAuthoring()
    {
        bool tool = WindowsAdk.FindOscdimg() != null;
        ToolStatus.Text = tool ? "Windows ADK detected. Forge checks the tool’s Microsoft signature before building."
            : "Oscdimg was not found. Install the Deployment Tools feature of Microsoft Windows ADK, then reopen this panel.";
        ReviewBuild.IsEnabled = tool && _work == null && SourcePath.Text.Length > 0 && OutputPath.Text.Length > 0;
    }

    private void OpenAdkGuide_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("https://learn.microsoft.com/windows-hardware/get-started/adk-install")
            { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception)
        {
            BuildStatus.Text = "Could not open the ADK documentation.";
        }
    }

    private void BrowseSource_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Choose the root of the Windows setup media" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        SourcePath.Text = dialog.FolderName;
        ResetBuildResult();
        RefreshAuthoring();
    }

    private void BrowseOutput_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Choose a new ISO filename", Filter = "ISO image (*.iso)|*.iso",
            DefaultExt = ".iso", FileName = "Forge-Windows.iso", OverwritePrompt = false
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        OutputPath.Text = dialog.FileName;
        ResetBuildResult();
        RefreshAuthoring();
    }

    private void ResetBuildResult()
    {
        BuildStatus.Text = BuildDigest.Text = "";
        BuildDigest.Visibility = Visibility.Collapsed;
        BuildProgress.Value = 0;
    }

    private async void ReviewBuild_Click(object sender, RoutedEventArgs e)
    {
        if (_work != null) return;
        using var cancellation = new CancellationTokenSource();
        _work = cancellation;
        var token = cancellation.Token;
        ShowVerify.IsEnabled = BrowseSource.IsEnabled = BrowseOutput.IsEnabled = ReviewBuild.IsEnabled = false;
        CancelBuild.IsEnabled = true;
        ResetBuildResult();
        BuildProgress.IsIndeterminate = true;
        BuildStatus.Text = "Checking the Windows setup files and verifying Oscdimg…";

        string source = SourcePath.Text, output = OutputPath.Text;
        string? cleanup = null;
        string? toolError = null;
        try
        {
            string tool = await WindowsAdk.RequireSignedOscdimgAsync();
            var plan = await Task.Run(() => IsoBuilder.Plan(source, output, token), token);
            token.ThrowIfCancellationRequested();
            string summary = $"Source\n{plan.Source}\n\nNew ISO\n{plan.Output}\n\n" +
                $"{plan.Files.Count:N0} files ({plan.Bytes / (1024d * 1024 * 1024):N2} GiB). " +
                "The source snapshot and image need free space on the destination drive.\n\n" +
                "The output includes BIOS and UEFI boot entries. Continue with media you have permission to use?";
            if (MessageBox.Show(Window.GetWindow(this), summary, "Review ISO build",
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            {
                BuildStatus.Text = "Build cancelled before copying any files.";
                return;
            }

            var progress = new Progress<IsoBuildProgress>(value =>
            {
                if (value.Stage.StartsWith("Temporary files remain", StringComparison.Ordinal))
                    cleanup = value.Stage;
                else if (value.Stage.Contains("ERROR", StringComparison.OrdinalIgnoreCase))
                    toolError = value.Stage;
                BuildStatus.Text = value.Stage;
                BuildProgress.IsIndeterminate = value.Percent == null;
                if (value.Percent is double percent) BuildProgress.Value = percent;
            });
            string digest = await Task.Run(() => IsoBuilder.BuildAsync(plan, tool, progress, token), token);
            BuildDigest.Text = digest;
            BuildDigest.Visibility = Visibility.Visible;
            BuildProgress.Value = 100;
            BuildStatus.Text = $"Created {Path.GetFileName(plan.Output)}. SHA-256 is shown below.";
        }
        catch (OperationCanceledException) { BuildStatus.Text = "ISO build cancelled."; }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
            or InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception or TimeoutException)
        {
            BuildStatus.Text = $"Build stopped. {ex.Message}" + (toolError == null ? "" : $"\\n{toolError}");
        }
        finally
        {
            if (cleanup != null) BuildStatus.Text += $"\\n{cleanup}";
            _work = null;
            ShowVerify.IsEnabled = BrowseSource.IsEnabled = BrowseOutput.IsEnabled = true;
            CancelBuild.IsEnabled = BuildProgress.IsIndeterminate = false;
            RefreshAuthoring();
        }
    }
}
