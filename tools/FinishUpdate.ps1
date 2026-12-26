param($Path,$Target,$Digest,[int]$Size,[int]$ParentId=0,[switch]$Silent)
$ErrorActionPreference = 'Stop'
$process = $lock = $null
try {
    if ($ParentId) {
        $parent = Get-Process -Id $ParentId -ErrorAction SilentlyContinue
        if ($parent -and !$parent.WaitForExit(60000)) { throw 'Forge did not close in time.' }
    }
    if (Get-Process Forge -ErrorAction SilentlyContinue) { throw 'Close all Forge windows and retry.' }
    $lock = [IO.File]::OpenRead($Path)
    if ($lock.Length -ne $Size -or (Get-FileHash -InputStream $lock -Algorithm SHA256).Hash -ne $Digest) {
        throw 'Installer verification failed.'
    }
    $options = '/NORESTART'
    if ($Silent) { $options += ' /VERYSILENT /SUPPRESSMSGBOXES' }
    $process = Start-Process -FilePath $Path -ArgumentList $options -PassThru
    if (!$process.WaitForExit(900000)) { throw 'Setup timed out. Check Setup before retrying.' }
    if ($process.ExitCode -in 2,5) { throw 'Setup cancelled.' }
    if ($process.ExitCode -ne 0) { throw ('Setup failed with exit code ' + $process.ExitCode) }
    $key = Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Forg.MakaVeli2202_is1'
    $exe = Join-Path $key.InstallLocation 'Forge.exe'
    if ($key.DisplayVersion -cne $Target -or (Get-Item -LiteralPath $exe).VersionInfo.FileVersion -ne ($Target + '.0')) {
        throw 'Setup did not install the requested version. Check Settings and retry.'
    }
    if ($ParentId) { Start-Process -FilePath $exe -WorkingDirectory $key.InstallLocation }
} catch {
    if (!$ParentId) { throw }
    Add-Type -AssemblyName PresentationFramework
    [void][Windows.MessageBox]::Show($_.Exception.Message, 'Forge update')
    exit 1
} finally {
    if ($lock) { $lock.Dispose() }
    if (!$process -or $process.HasExited) {
        Remove-Item -LiteralPath $Path -Force -ErrorAction SilentlyContinue
        [IO.Directory]::Delete([IO.Path]::GetDirectoryName($Path))
    }
}
