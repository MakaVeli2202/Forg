# Exercise both public script entry points against a disposable directory.
$ErrorActionPreference = 'Stop'
$root = Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString('N'))
$local = $env:LOCALAPPDATA
$roaming = $env:APPDATA
try {
    $env:LOCALAPPDATA = $env:APPDATA = $root
    $folder = New-Item -ItemType Directory -Path (Join-Path $root 'Forge') -Force
    $sentinel = Join-Path $folder.FullName 'Forge.exe'
    Set-Content -LiteralPath $sentinel -Value 'fixture'
    & "$PSScriptRoot/../install.ps1" -WhatIf
    & "$PSScriptRoot/../install.ps1" -Source -WhatIf
    & "$PSScriptRoot/../uninstall.ps1" -WhatIf
    if ((Get-Content -LiteralPath $sentinel) -ne 'fixture' -or @(Get-ChildItem $root).Count -ne 1) {
        throw 'Preview changed fixture'
    }
    Write-Host 'PASS both previews preserved the fixture'
} finally {
    $env:LOCALAPPDATA = $local
    $env:APPDATA = $roaming
    if (Test-Path -LiteralPath $root) { Remove-Item -LiteralPath $root -Recurse -Force }
}
