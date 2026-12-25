# Read-only snapshot. No settings are changed, and no process is stopped.
$ErrorActionPreference = 'Stop'

Write-Output 'Active Windows power plan'
& "$env:SystemRoot\System32\powercfg.exe" /getactivescheme
if ($LASTEXITCODE -ne 0) { throw 'Could not read the current power plan.' }

Write-Output 'Detected graphics adapters and driver versions'
Get-CimInstance -ClassName Win32_VideoController |
    Select-Object Name, DriverVersion | Format-Table -AutoSize

Write-Output 'Largest process working sets at this instant'
Get-Process | Sort-Object WorkingSet64 -Descending |
    Select-Object -First 10 ProcessName, @{Name='WorkingSetMiB';Expression={[math]::Round($_.WorkingSet64 / 1MB)}} |
    Format-Table -AutoSize

Write-Output 'Use Windows Advanced display to check per-monitor refresh rates and VRR.'
