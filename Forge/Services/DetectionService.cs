using Forge.Models;
using Forge.Services.PackageManager;

namespace Forge.Services;

public class DetectionService
{
    public async Task DetectInstalledAppsAsync(
        List<AppItem> apps,
        bool forceRefresh = false)
    {
        foreach (var app in apps)
            if (OfficialInstaller.For(app) is { } installer)
                app.IsInstalled = installer.Installed();
        apps = apps.Where(app => OfficialInstaller.For(app) == null).ToList();
        if (apps.Count == 0) return;

        if (!forceRefresh)
        {
            var cachedIds = AppCacheService.GetInstalledIds();

            if (cachedIds is not null)
            {
                foreach (var app in apps)
                {
                    app.IsInstalled = cachedIds.Contains(
                        app.WingetId,
                        StringComparer.OrdinalIgnoreCase);
                }

                return;
            }
        }

        var output = await WingetPackageManager.QueryAsync(false);
        var lines = output
            .Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.TrimStart())
            .ToList();

        var installedIds = new List<string>();

        foreach (var app in apps)
        {
            bool found = lines.Any(line => LineMatchesApp(line, app));
            app.IsInstalled = found;

            if (found && !string.IsNullOrWhiteSpace(app.WingetId))
            {
                installedIds.Add(app.WingetId);
            }
        }

        AppCacheService.SetInstalledIds(installedIds);
    }

    internal static bool LineMatchesApp(
        string line,
        AppItem app)
    {
        var columns = System.Text.RegularExpressions.Regex
            .Split(line.Trim(), @"\s{2,}");

        if (columns.Length < 2)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(app.WingetId) &&
            columns[1].Split(' ')[0].Equals(app.WingetId, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(app.WingetId) && !string.IsNullOrWhiteSpace(app.Name) &&
            columns[0].Equals(app.Name, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

}