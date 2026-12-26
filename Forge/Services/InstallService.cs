using Forge.Models;
using Forge.Services.PackageManager;

namespace Forge.Services;

public class InstallService
{
    private readonly IPackageManager _packageManager;

    public event EventHandler<InstallProgressEventArgs>? ProgressChanged;

    public event EventHandler<string>? OutputLine;

    public InstallService(IPackageManager? manager = null)
    {
        _packageManager = manager ?? new WingetPackageManager();

        if (_packageManager is WingetPackageManager winget)
        {
            winget.OutputLine += (_, line) =>
                OutputLine?.Invoke(this, line);
        }
    }

    public async Task InstallAppsAsync(
        IEnumerable<AppItem> apps)
    {
        StopRequested = false;
        var appList = apps.ToList();

        int total = appList.Count;
        int current = 0;

        foreach (var app in appList)
        {
            if (StopRequested) break;
            current++;

            try
            {
                app.Status = AppStatus.Installing;

                ProgressChanged?.Invoke(
                    this,
                    new InstallProgressEventArgs(
                        current,
                        total,
                        app.Name));

                if (await TryOfficialAsync(app)) continue;

                if (RequiresManualInstall(app))
                {
                    ManualInstall(app);
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(app.DependsOn))
                {
                    await InstallDependencyIfNeeded(app);
                    if (StopRequested)
                    {
                        app.Status = AppStatus.Available;
                        break;
                    }
                }

                await _packageManager.InstallAsync(
                    app.WingetId,
                    app.Source);

                app.Status = AppStatus.Installed;
                app.IsInstalled = true;

                if (!string.IsNullOrWhiteSpace(app.PostInstallAction))
                    OutputLine?.Invoke(this, "Choose default apps in Windows Settings.");
            }
            catch (Exception ex)
            {
                if (ex is TimeoutException) StopRequested = true;
                OutputLine?.Invoke(this, ex is TimeoutException
                    ? $"{app.Name} timed out. Check its state before retrying."
                    : $"{app.Name} failed ({ex.GetType().Name}).");
                app.Status = AppStatus.Failed;
            }
        }
    }

    private async Task InstallDependencyIfNeeded(AppItem app)
    {
        var allApps = AppService.LoadApps();
        var dep = allApps.FirstOrDefault(a =>
            string.Equals(a.WingetId, app.DependsOn, StringComparison.OrdinalIgnoreCase));

        if (dep is null)
        {
            return;
        }

        if (dep.IsInstalled)
        {
            return;
        }

        OutputLine?.Invoke(this,
            $"Installing dependency: {dep.Name} for {app.Name}...");

        dep.Status = AppStatus.Installing;

        await _packageManager.InstallAsync(
            dep.WingetId,
            dep.Source);

        dep.Status = AppStatus.Installed;
        dep.IsInstalled = true;

        OutputLine?.Invoke(this,
            $"Dependency {dep.Name} installed successfully.");
    }

    public async Task UpgradeAppsAsync(
        IEnumerable<AppItem> apps)
    {
        StopRequested = false;
        var appList = apps.ToList();

        int total = appList.Count;
        int current = 0;

        foreach (var app in appList)
        {
            if (StopRequested) break;
            current++;

            try
            {
                app.Status = AppStatus.Upgrading;

                ProgressChanged?.Invoke(
                    this,
                    new InstallProgressEventArgs(
                        current,
                        total,
                        app.Name));

                if (await TryOfficialAsync(app)) continue;

                if (RequiresManualInstall(app))
                {
                    ManualInstall(app);
                    continue;
                }

                await _packageManager.UpgradeAsync(
                    app.WingetId,
                    app.Source);

                app.Status = AppStatus.Installed;
            }
            catch (Exception ex)
            {
                if (ex is TimeoutException) StopRequested = true;
                OutputLine?.Invoke(this, ex is TimeoutException
                    ? $"{app.Name} timed out. Check its state before retrying."
                    : $"{app.Name} failed ({ex.GetType().Name}).");
                app.Status = AppStatus.Failed;
            }
        }
    }

    public async Task UninstallAppsAsync(
        IEnumerable<AppItem> apps)
    {
        StopRequested = false;
        var appList = apps.ToList();

        int total = appList.Count;
        int current = 0;

        foreach (var app in appList)
        {
            if (StopRequested) break;
            current++;

            try
            {
                app.Status = AppStatus.Uninstalling;

                ProgressChanged?.Invoke(
                    this,
                    new InstallProgressEventArgs(
                        current,
                        total,
                        app.Name));

                if (RequiresManualInstall(app))
                {
                    ManualInstall(app);
                    continue;
                }

                await _packageManager.UninstallAsync(
                    app.WingetId,
                    app.Source);

                app.IsInstalled = false;
                app.IsSelected = false;

                app.Status = AppStatus.Available;
            }
            catch (Exception ex)
            {
                if (ex is TimeoutException) StopRequested = true;
                OutputLine?.Invoke(this, ex is TimeoutException
                    ? $"{app.Name} timed out. Check its state before retrying."
                    : $"{app.Name} failed ({ex.GetType().Name}).");
                app.Status = AppStatus.Failed;
            }
        }
    }

    // Stop at a package boundary. Killing an installer mid-write can leave partial changes.
    public bool StopRequested { get; private set; }
    private CancellationTokenSource? _download;
    public void Cancel()
    {
        StopRequested = true;
        _download?.Cancel();
    }

    private async Task<bool> TryOfficialAsync(AppItem app)
    {
        if (OfficialInstaller.For(app) is not { } installer) return false;
        if (StopRequested)
        {
            app.Status = app.IsInstalled ? AppStatus.Installed : AppStatus.Available;
            return true;
        }
        using var download = new CancellationTokenSource();
        _download = download;
        try
        {
            await installer.RunAsync(line => OutputLine?.Invoke(this, line), download.Token);
            app.IsInstalled = true;
            app.Status = AppStatus.Installed;
        }
        catch (OperationCanceledException)
        {
            StopRequested = true;
            app.Status = app.IsInstalled ? AppStatus.Installed : AppStatus.Available;
            OutputLine?.Invoke(this, $"{app.Name} canceled or timed out.");
        }
        catch (System.IO.InvalidDataException)
        {
            app.Status = AppStatus.Failed;
            OutputLine?.Invoke(this, $"{app.Name} release verification failed. Setup blocked.");
        }
        finally { _download = null; }
        return true;
    }

    private static bool RequiresManualInstall(AppItem app) =>
        app.IsGitHubSource || !string.IsNullOrWhiteSpace(app.InstallUrl);

    private void ManualInstall(AppItem app)
    {
        app.Status = AppStatus.Failed;
        OutputLine?.Invoke(this, $"{app.Name} requires manual action via Steam or the publisher's release page.");
    }
}

public class InstallProgressEventArgs : EventArgs
{
    public int Current { get; }

    public int Total { get; }

    public string AppName { get; }

    public InstallProgressEventArgs(
        int current,
        int total,
        string appName)
    {
        Current = current;
        Total = total;
        AppName = appName;
    }
}