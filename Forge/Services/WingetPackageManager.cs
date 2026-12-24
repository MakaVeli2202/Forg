using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace Forge.Services.PackageManager;

public sealed class WingetPackageManager : IPackageManager
{
    public event EventHandler<string>? OutputLine;

    public Task InstallAsync(string packageId, string? source = null) =>
        RunAsync("install", packageId, source);

    public Task UpgradeAsync(string packageId, string? source = null) =>
        RunAsync("upgrade", packageId, source);

    public Task UninstallAsync(string packageId, string? source = null) =>
        RunAsync("uninstall", packageId, source);

    internal static ProcessStartInfo Plan(string action, string id, string? source)
    {
        source ??= "winget";
        if (action is not ("install" or "upgrade" or "uninstall") ||
            source is not ("winget" or "msstore") ||
            !Regex.IsMatch(id, @"\A[A-Za-z0-9][A-Za-z0-9._+-]*\z"))
            throw new ArgumentException("Unsupported package, source or operation.");

        var start = StartInfo(action);
        foreach (var arg in new[] { "--id", id, "--exact", "--source", source,
                                     "--disable-interactivity", "--accept-source-agreements" })
            start.ArgumentList.Add(arg);
        if (action != "uninstall")
        {
            start.ArgumentList.Add("--accept-package-agreements");
            start.ArgumentList.Add("--silent");
        }
        return start;
    }

    private static ProcessStartInfo StartInfo(string action) => new()
    {
        FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "WindowsApps", "winget.exe"),
        ArgumentList = { action },
        UseShellExecute = false,
        CreateNoWindow = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true
    };

    private async Task RunAsync(string action, string id, string? source)
    {
        var start = Plan(action, id, source);
        OutputLine?.Invoke(this, $"WinGet {action}: {id}");
        await ProcessRunner.ExecuteAsync(start);
    }

    internal static Task<string> QueryAsync(bool upgrades)
    {
        var start = StartInfo(upgrades ? "upgrade" : "list");
        start.ArgumentList.Add("--disable-interactivity");
        return ProcessRunner.ExecuteAsync(start, TimeSpan.FromMinutes(2));
    }
}
