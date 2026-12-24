using System.IO;
using System.Windows;
using System.Windows.Controls;
using Forge.Services;
using Microsoft.Win32;

namespace Forge.Views;

public partial class IsoView : UserControl
{
    private CancellationTokenSource? _work;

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
            Choose.IsEnabled = Expected.IsEnabled = true;
            Cancel.IsEnabled = false;
        }
    }
}
