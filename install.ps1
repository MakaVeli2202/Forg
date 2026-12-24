# Run from a reviewed source checkout as the current user.
[CmdletBinding(SupportsShouldProcess, ConfirmImpact='High')]
param()
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'Forge\Forge.csproj'
$target = Join-Path $env:LOCALAPPDATA 'Forge'
$shortcut = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\Forge.lnk'
$id = [guid]::NewGuid().ToString('N')
$stage = "$target.stage-$id"
$backup = "$target.backup-$id"
if (!(Test-Path -LiteralPath $project)) { throw 'Run this script from the reviewed checkout.' }
if (Get-Process -Name Forge -ErrorAction SilentlyContinue) { throw 'Close Forge before installing.' }
if (!$PSCmdlet.ShouldProcess($target, 'Build and install Forge and create a Start menu shortcut')) { return }

Push-Location $PSScriptRoot
try {
    & dotnet publish $project -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:RestoreLockedMode=true -o $stage
    if ($LASTEXITCODE -ne 0) { throw 'Publish failed. Existing install unchanged.' }
    foreach ($item in 'Forge.exe','Config\apps.json','Config\tweaks.json','Config\dns.json') {
        if (!(Test-Path -LiteralPath (Join-Path $stage $item) -PathType Leaf)) { throw "Missing $item" }
    }
    if (Test-Path -LiteralPath $target) {
        if ((Get-Item -LiteralPath $target).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Unexpected installation link.' }
        Move-Item -LiteralPath $target -Destination $backup
        Write-Host "Previous directory retained at $backup"
    }
    try {
        Move-Item -LiteralPath $stage -Destination $target
        $link = (New-Object -ComObject WScript.Shell).CreateShortcut($shortcut)
        $link.TargetPath = Join-Path $target 'Forge.exe'
        $link.WorkingDirectory = $target
        $link.Save()
    } catch {
        if (Test-Path -LiteralPath $target) { Move-Item -LiteralPath $target -Destination $stage }
        if (Test-Path -LiteralPath $backup) { Move-Item -LiteralPath $backup -Destination $target }
        throw
    }
    Write-Host 'Installed. Open Forge from the Start menu.'
} finally {
    Pop-Location
}
