[CmdletBinding(SupportsShouldProcess, ConfirmImpact='High')]
param()
$ErrorActionPreference = 'Stop'
$target = Join-Path $env:LOCALAPPDATA 'Forge'
$exe = Join-Path $target 'Forge.exe'
$shortcut = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\Forge.lnk'
$backup = "$target.removed-$([guid]::NewGuid().ToString('N'))"
if (!(Test-Path -LiteralPath $exe -PathType Leaf)) { throw 'Forge installation not found.' }
if ((Get-Item -LiteralPath $target).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Unexpected installation link.' }
if (Get-Process -Name Forge -ErrorAction SilentlyContinue) { throw 'Close Forge first.' }
if (!$PSCmdlet.ShouldProcess($target, "Move Forge to $backup and remove its shortcut and startup entry")) { return }
Move-Item -LiteralPath $target -Destination $backup
Write-Host "Files retained at $backup. Move back to $target to restore."
if (Test-Path -LiteralPath $shortcut) {
    $link = (New-Object -ComObject WScript.Shell).CreateShortcut($shortcut)
    if ($link.TargetPath -eq $exe) { Remove-Item -LiteralPath $shortcut }
}
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
if ((Get-ItemPropertyValue -LiteralPath $run -Name Forge -ErrorAction SilentlyContinue) -eq ('"' + $exe + '"')) {
    Remove-ItemProperty -LiteralPath $run -Name Forge
}
