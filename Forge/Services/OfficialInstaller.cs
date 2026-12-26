using Forge.Models;
using Microsoft.Win32;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Forge.Services;

internal sealed record OfficialInstaller(string Repo, string FileName, string UninstallId)
{
    internal static OfficialInstaller? For(AppItem app) =>
        !app.IsGitHubSource || !string.IsNullOrEmpty(app.InstallUrl) ? null :
        (app.Name, app.GitHubRepo) switch
        {
            ("Miqat", "MakaVeli2202/Miqat") =>
                new(app.GitHubRepo, "Miqat-Setup.exe", "Miqat.Local_is1"),
            ("SoundFX Studio", "MakaVeli2202/SoundFX-Studio") =>
                new(app.GitHubRepo, "SoundFXStudio-Setup.exe", "{A2B3C4D5-E6F7-4812-9ABC-DEF012345678}_is1"),
            _ => null
        };

    internal bool Installed()
    {
        if (!OperatingSystem.IsWindows()) return false;
        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            using var root = RegistryKey.OpenBaseKey(hive, view);
            using var key = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + UninstallId);
            if (key != null) return true;
        }
        return false;
    }

    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        AllowAutoRedirect = false, UseCookies = false
    });

    internal async Task RunAsync(Action<string> log, CancellationToken token,
        HttpClient? client = null, Func<string, Task>? launch = null)
    {
        client ??= Client;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(15));
        var ct = timeout.Token;
        async Task<byte[]> Fetch(string url, int limit, bool asset, Stream? output = null)
        {
            using var buffer = new MemoryStream();
            for (int i = 0; i < 3; i++)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.UserAgent.ParseAdd("Forge-Desktop/1");
                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
                if (asset && (int)response.StatusCode is 301 or 302 or 307 or 308 &&
                    response.Headers.Location is { IsAbsoluteUri: true, Scheme: "https", IsDefaultPort: true,
                        UserInfo: "", Host: "release-assets.githubusercontent.com" } target)
                {
                    url = target.AbsoluteUri;
                    continue;
                }
                if ((int)response.StatusCode is >= 300 and < 400) throw new InvalidDataException();
                response.EnsureSuccessStatusCode();
                using var stream = await response.Content.ReadAsStreamAsync(ct);
                byte[] chunk = new byte[81920];
                int count, total = 0, last = -1;
                while ((count = await stream.ReadAsync(chunk, ct)) > 0)
                {
                    total += count;
                    if (total > limit) throw new InvalidDataException();
                    await (output ?? buffer).WriteAsync(chunk.AsMemory(0, count), ct);
                    if (output != null && total / 1048576 > last)
                    {
                        last = total / 1048576;
                        log($"{FileName}: {last} MiB downloaded");
                    }
                }
                if (output != null && total != limit) throw new InvalidDataException();
                return buffer.ToArray();
            }
            throw new InvalidDataException();
        }

        log($"Checking {Repo} for a stable release.");
        using var json = JsonDocument.Parse(await Fetch($"https://api.github.com/repos/{Repo}/releases/latest", 2097152, false));
        var release = json.RootElement;
        string tag = release.GetProperty("tag_name").GetString() ?? "";
        if (release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean() ||
            !Regex.IsMatch(tag, @"\Av[0-9]+\.[0-9]+\.[0-9]+\z")) throw new InvalidDataException();
        var assets = release.GetProperty("assets").EnumerateArray().ToArray();
        JsonElement Find(string name) => assets.Single(a => a.GetProperty("name").GetString() == name);
        string Url(JsonElement a)
        {
            string url = $"https://github.com/{Repo}/releases/download/{tag}/{a.GetProperty("name").GetString()}";
            return a.GetProperty("browser_download_url").GetString() == url ? url : throw new InvalidDataException();
        }
        static void Verify(JsonElement a, byte[] hash)
        {
            if (!string.Equals(a.GetProperty("digest").GetString(), "sha256:" + Convert.ToHexString(hash),
                StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
        }
        log($"Latest stable release: {tag}");
        var setup = Find(FileName);
        string source = Url(setup);
        int size = setup.GetProperty("size").GetInt32();
        if (size is <= 0 or > 536870912) throw new InvalidDataException();
        string? expected = null;
        const string sums = "SHA256SUMS.txt";
        if (Repo.EndsWith("/SoundFX-Studio", StringComparison.Ordinal) ||
            assets.Any(a => a.GetProperty("name").GetString() == sums))
        {
            var manifest = Find(sums);
            var bytes = await Fetch(Url(manifest), 65536, true);
            Verify(manifest, SHA256.HashData(bytes));
            expected = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF').Split('\n')
                .Select(line => line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                .Single(parts => parts.Length == 2 && parts[1].TrimStart('*') == FileName)[0];
        }

        var dir = Directory.CreateTempSubdirectory("Forge-");
        string path = Path.Combine(dir.FullName, FileName);
        try
        {
            using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await Fetch(source, size, true, file);
            using var locked = File.OpenRead(path);
            var hash = await SHA256.HashDataAsync(locked, ct);
            Verify(setup, hash);
            if (expected != null && !Convert.ToHexString(hash).Equals(expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException();
            log($"Verified {FileName} {tag}. Cancel in Setup once it opens.");
            ct.ThrowIfCancellationRequested();
            await (launch ?? LaunchAsync)(path);
        }
        finally
        {
            try { File.Delete(path); dir.Delete(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { log("Could not remove temporary installer."); }
        }
    }

    private async Task LaunchAsync(string path)
    {
        using var process = Process.Start(new ProcessStartInfo(path, "/NORESTART")
        {
            UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(path)!
        }) ?? throw new InvalidOperationException();
        await process.WaitForExitAsync();
        if (process.ExitCode is 2 or 5) throw new OperationCanceledException();
        if (process.ExitCode != 0 || !Installed()) throw new InvalidOperationException();
    }
}
