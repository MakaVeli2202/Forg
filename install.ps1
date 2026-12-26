# Run from a reviewed source checkout as the current user.
[CmdletBinding(SupportsShouldProcess, ConfirmImpact='High')]
param([switch]$Source, [switch]$Silent, [string]$Version = 'latest')
$ErrorActionPreference = 'Stop'
if (!$Source) {
    $repo = 'MakaVeli2202/Forg'
    $stable = '\Av(0|[1-9][0-9]*)(\.(0|[1-9][0-9]*)){2}\z'
    if ($Version -cne 'latest' -and $Version -cnotmatch $stable) { throw 'Invalid version.' }
    if (!$PSCmdlet.ShouldProcess($repo, 'Download and run verified Forge Setup')) { return }
    $route = if ($Version -ceq 'latest') { 'latest' } else { "tags/$Version" }
    $release = Invoke-RestMethod "https://api.github.com/repos/$repo/releases/$route" -TimeoutSec 30 -MaximumRedirection 0
    $tag = $release.tag_name
    if ($release.draft -ne $false -or $release.prerelease -ne $false -or $tag -cnotmatch $stable -or
        ($Version -cne 'latest' -and $Version -cne $tag)) { throw 'Stable release unavailable.' }
    $name = 'Forge-Setup.exe'
    $asset = @($release.assets | Where-Object name -CEQ $name)
    $url = "https://github.com/$repo/releases/download/$tag/$name"
    if ($asset.Count -ne 1 -or $asset[0].browser_download_url -cne $url -or $asset[0].size -le 0 -or
        $asset[0].size -gt 512MB -or $asset[0].digest -cnotmatch '\Asha256:[a-f0-9]{64}\z') { throw 'Invalid setup metadata.' }
    $dir = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString()))
    $path = Join-Path $dir.FullName $name
    try {
        Invoke-WebRequest $url -UseBasicParsing -TimeoutSec 300 -OutFile $path
    } catch {
        Remove-Item -LiteralPath $path -ErrorAction SilentlyContinue
        $dir.Delete()
        throw
    }
    & "$PSScriptRoot/tools/FinishUpdate.ps1" $path $tag.Substring(1) $asset[0].digest.Substring(7) $asset[0].size -Silent:$Silent
    return
}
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
