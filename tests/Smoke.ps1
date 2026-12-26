# Only for the disposable GitHub Windows runner. Invoke navigation buttons only.
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
    throw 'Requires a disposable GitHub-hosted runner.'
}
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Drawing
$shots = New-Item -ItemType Directory -Force -Path screenshots
function Save-Screen($name) {
    $rect = $root.Current.BoundingRectangle
    $image = [Drawing.Bitmap]::new([int]$rect.Width,[int]$rect.Height)
    $graphics = [Drawing.Graphics]::FromImage($image)
    try {
        $graphics.CopyFromScreen([int]$rect.Left,[int]$rect.Top,0,0,$image.Size)
        $image.Save((Join-Path $shots.FullName "$name.png"),[Drawing.Imaging.ImageFormat]::Png)
    } finally { $graphics.Dispose(); $image.Dispose() }
}
$process = Start-Process -FilePath (Resolve-Path 'publish\Forge.exe').Path -PassThru
try {
    if (!$process.WaitForInputIdle(30000)) { throw 'Startup timed out.' }
    $startup = [DateTime]::UtcNow.AddSeconds(40)
    do {
        Start-Sleep -Milliseconds 250
        $process.Refresh()
        if ($process.HasExited) { throw "Exited on launch ($($process.ExitCode))" }
    } until ($process.MainWindowHandle -ne [IntPtr]::Zero -or [DateTime]::UtcNow -gt $startup)
    if ($process.MainWindowHandle -eq [IntPtr]::Zero) { throw 'No window after 40 seconds' }
    $root = [Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
    function Find-Control([string]$id) {
        $condition = [Windows.Automation.PropertyCondition]::new(
            [Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
        $root.FindFirst([Windows.Automation.TreeScope]::Descendants, $condition)
    }
    foreach ($page in 'Apps','Tweaks','System','Gaming','Updates','Drivers','Iso','Settings','Home') {
        $button = Find-Control "Btn$page"
        if (!$button.Current.IsKeyboardFocusable -or !$button.Current.Name) { throw "Navigation is not keyboard-accessible: $page" }
        $button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
        $title = if ($page -eq 'Iso') { 'ISO WORKSHOP' } else { $page.ToUpperInvariant() }
        $deadline = [DateTime]::UtcNow.AddSeconds(15)
        do {
            Start-Sleep -Milliseconds 200
            if ($process.HasExited) { throw "Exited on $page" }
            $actual = (Find-Control 'PageTitle').Current.Name
        } until ($actual -eq $title -or [DateTime]::UtcNow -gt $deadline)
        if ($actual -ne $title) { throw "Failed navigation to $page" }
        if ($page -eq 'Iso') {
            # An empty digest exercises the actual validation path before a picker can open.
            $choose = Find-Control 'Choose'
            $choose.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
            $deadline = [DateTime]::UtcNow.AddSeconds(10)
            do {
                Start-Sleep -Milliseconds 200
                $detail = (Find-Control 'Status').Current.Name
            } until ($detail -like '*64 hexadecimal*' -or [DateTime]::UtcNow -gt $deadline)
            if ($detail -notlike '*64 hexadecimal*') { throw 'Invalid ISO digest feedback missing.' }
            Write-Host 'PASS invalid ISO digest handled without opening a file'
            $create = Find-Control 'ShowCreate'
            $create.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
            $deadline = [DateTime]::UtcNow.AddSeconds(10)
            do {
                Start-Sleep -Milliseconds 200
                $review = Find-Control 'ReviewBuild'
            } until ($review -or [DateTime]::UtcNow -gt $deadline)
            if (!$review -or $review.Current.IsEnabled) { throw 'ISO authoring must require reviewed input.' }
            Write-Host 'PASS ISO authoring opens with build disabled until paths are selected'
        }
        Save-Screen $page
        if ($page -eq 'Settings') {
            $check = Find-Control 'UpdateButton'
            $check.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
            Start-Sleep -Milliseconds 100
            Save-Screen 'UpdateCheck'
            $deadline = [DateTime]::UtcNow.AddSeconds(50)
            do {
                Start-Sleep -Milliseconds 200
                $status = (Find-Control 'UpdateStatus').Current.Name
            } until ($check.Current.IsEnabled -or [DateTime]::UtcNow -gt $deadline)
            Save-Screen 'UpdateResult'
            if ($status -notlike 'Up to date*') { throw "Update check failed $status" }
        }
        Write-Host "PASS $page"
    }
} finally {
    if (!$process.HasExited) { [void]$process.CloseMainWindow() }
}
if (!$process.WaitForExit(10000) -or $process.ExitCode -ne 0) { throw 'Unclean shutdown.' }
