using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Forge.Services;

internal static class WindowsAdk
{
    internal static string? FindOscdimg()
    {
        string architecture = RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : "amd64";
        string prefix = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        if (string.IsNullOrEmpty(prefix))
            prefix = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string deployment = Path.Combine(prefix, "Windows Kits", "10", "Assessment and Deployment Kit", "Deployment Tools");
        foreach (string arch in new[] { architecture, "amd64", "x86" }.Distinct())
        {
            string path = Path.Combine(deployment, arch, "Oscdimg", "oscdimg.exe");
            if (File.Exists(path)) return path;
        }
        return null;
    }

    internal static async Task<string> RequireSignedOscdimgAsync()
    {
        string path = FindOscdimg() ?? throw new InvalidOperationException(
            "Install the Deployment Tools feature of Microsoft Windows ADK, then try again.");

        const string script = """
            $sig = Get-AuthenticodeSignature -LiteralPath $env:FORGE_ADK_EXECUTABLE
            if ($sig.Status -eq 'Valid' -and $sig.SignerCertificate -and
                $sig.SignerCertificate.GetNameInfo('SimpleName', $false) -cin @('Microsoft Corporation', 'Microsoft Windows') -and
                $sig.SignerCertificate.Subject -match '(^|,\s*)O=Microsoft Corporation(,|$)') {
                [Console]::Write('FORGE_MICROSOFT_SIGNATURE_VALID')
                exit 0
            }
            exit 1
            """;
        var start = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            ArgumentList = { "-NoProfile", "-NonInteractive", "-EncodedCommand",
                Convert.ToBase64String(Encoding.Unicode.GetBytes(script)) }
        };
        start.Environment["FORGE_ADK_EXECUTABLE"] = path;
        string result;
        try { result = await ProcessRunner.ExecuteAsync(start, TimeSpan.FromSeconds(30)).ConfigureAwait(false); }
        catch (InvalidOperationException)
        {
            throw new InvalidOperationException("The installed Oscdimg executable did not pass Microsoft signature verification.");
        }
        if (result.Trim() != "FORGE_MICROSOFT_SIGNATURE_VALID")
            throw new InvalidOperationException("Could not verify the Microsoft signature on Oscdimg.");
        return path;
    }
}
