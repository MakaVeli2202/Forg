$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
    throw 'Only run on a disposable GitHub runner.'
}
& ./install.ps1 -Version v1.1.1 -Silent -Confirm:$false
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Forg.MakaVeli2202_is1'
$exe = Join-Path (Get-ItemProperty $key).InstallLocation 'Forge.exe'
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
if (!(Test-Path $run)) { New-Item -Path $run -Force | Out-Null }
$startup = '"' + $exe + '"'
New-ItemProperty -Path $run -Name Forge -Value $startup -Force
$version = ([xml](Get-Content Forge/Forge.csproj -Raw)).Project.PropertyGroup.Version
$dir = New-Item -ItemType Directory -Path "$env:RUNNER_TEMP/upgrade"
$path = Join-Path $dir.FullName 'Forge-Setup.exe'
Copy-Item dist/Forge-Setup.exe $path
& ./tools/FinishUpdate.ps1 $path $version (Get-FileHash $path).Hash (Get-Item $path).Length -Silent
if ((Get-ItemProperty $run).Forge -cne $startup -or (Test-Path $path)) { throw 'Startup or cleanup failed' }
$app = Start-Process $exe -WorkingDirectory (Split-Path $exe) -PassThru
try {
    if (!$app.WaitForInputIdle(30000)) { throw 'Startup timeout' }
    Start-Sleep 5
    $app.Refresh()
    if ($app.HasExited -or !$app.MainWindowHandle.ToInt64()) { throw 'Launch failed' }
    Write-Host "PASS 1.1.1 to $version with startup preference and installed app launch"
} finally {
    if (!$app.HasExited) { [void]$app.CloseMainWindow() }
}
if (!$app.WaitForExit(15000) -or $app.ExitCode) { throw 'Shutdown failed' }
