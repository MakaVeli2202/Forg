# Only for the disposable GitHub Windows runner. Invoke navigation buttons only.
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
    throw 'Requires a disposable GitHub-hosted runner.'
}
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$process = Start-Process -FilePath (Resolve-Path 'publish\Forge.exe').Path -PassThru
try {
    if (!$process.WaitForInputIdle(30000)) { throw 'Startup timed out.' }
    $process.Refresh()
    $root = [Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
    function Find-Control([string]$id) {
        $condition = [Windows.Automation.PropertyCondition]::new(
            [Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
        $root.FindFirst([Windows.Automation.TreeScope]::Descendants, $condition)
    }
    foreach ($page in 'Apps','Tweaks','System','Updates','Drivers','Iso','Settings','Home') {
        $button = Find-Control "Btn$page"
        $button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
        $title = if ($page -eq 'Iso') { 'VERIFY ISO' } else { $page.ToUpperInvariant() }
        $deadline = [DateTime]::UtcNow.AddSeconds(15)
        do {
            Start-Sleep -Milliseconds 200
            if ($process.HasExited) { throw "Exited on $page" }
            $actual = (Find-Control 'PageTitle').Current.Name
        } until ($actual -eq $title -or [DateTime]::UtcNow -gt $deadline)
        if ($actual -ne $title) { throw "Failed navigation to $page" }
        Write-Host "PASS $page"
    }
} finally {
    if (!$process.HasExited) { [void]$process.CloseMainWindow() }
}
if (!$process.WaitForExit(10000) -or $process.ExitCode -ne 0) { throw 'Unclean shutdown.' }
