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
            $ErrorActionPreference = 'Stop'
            try {
                $security = [IO.Path]::Combine($PSHOME, 'Modules', 'Microsoft.PowerShell.Security', 'Microsoft.PowerShell.Security.psd1')
                Import-Module -Name $security -ErrorAction Stop
                $sig = Microsoft.PowerShell.Security\Get-AuthenticodeSignature -LiteralPath $env:FORGE_ADK_EXECUTABLE
                if ($sig.Status -ne 'Valid') {
                    [Console]::Write("ADK_SIGNATURE_STATUS=$($sig.Status)")
                } elseif (!$sig.SignerCertificate -or
                    $sig.SignerCertificate.Subject -notmatch '(^|,\s*)O=Microsoft Corporation(,|$)') {
                    [Console]::Write('ADK_PUBLISHER_MISMATCH')
                } else {
                    [Console]::Write('FORGE_MICROSOFT_SIGNATURE_VALID')
                }
            } catch {
                [Console]::Write("ADK_SIGNATURE_CHECK_ERROR=$($_.Exception.GetType().Name)")
            }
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
            throw new InvalidOperationException($"Could not verify the Microsoft signature on Oscdimg ({result.Trim()}).");
        return path;
    }
}
