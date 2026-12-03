param([string]$Portable, [string]$Sample)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$exe = Join-Path $Portable 'JVTWpf.exe'
$copy = Join-Path $Portable 'settings/recovery.jvt.json'
$fixtureName = [IO.Path]::GetFileName($Sample)

function Start-Jvt([switch]$OpenFixture) {
    $log = Join-Path $env:RUNNER_TEMP 'jvt-recovery-smoke.log'
    $errors = Join-Path $env:RUNNER_TEMP 'jvt-recovery-smoke-errors.log'
    $options = @{FilePath=$exe; WorkingDirectory=$env:RUNNER_TEMP; PassThru=$true;
        RedirectStandardOutput=$log; RedirectStandardError=$errors}
    if ($OpenFixture) { $options.ArgumentList = @('--open', ('"{0}"' -f $Sample)) }
    Start-Process @options
}

function Stop-Jvt($process) {
    if ($process -and !$process.HasExited) { Stop-Process -Id $process.Id -Force; $process.WaitForExit() }
}

function WindowFor($process, [string]$name) {
    $condition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, [int]$process.Id)
    $windows = [System.Windows.Automation.AutomationElement]::RootElement.FindAll(
        [System.Windows.Automation.TreeScope]::Children, $condition)
    $nameCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::NameProperty, $name)
    $windowType = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Window)
    $ownedCondition = [System.Windows.Automation.AndCondition]::new($nameCondition, $windowType)
    foreach ($window in $windows) {
        $script:observedWindows[$window.Current.Name] = $true
        if ($window.Current.Name -eq $name) { return $window }
        $owned = $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $ownedCondition)
        if ($owned) { return $owned }
    }
}

function ControlById($window, [string]$id) {
    $condition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
    $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
}

function Invoke-Control($window, [string]$id) {
    $element = ControlById $window $id
    if (!$element -or !$element.Current.IsEnabled) { throw "Recovery test could not invoke $id" }
    $element.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}

function SliderValue($window, [string]$id) {
    $element = ControlById $window $id
    if ($element) { return $element.GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern).Current.Value }
    return -1
}

function Wait-Until($process, [scriptblock]$probe, [string]$failure) {
    $script:observedWindows = @{}
    $deadline = (Get-Date).AddSeconds(26)
    do {
        if ($process.HasExited) { throw "JVT exited ($($process.ExitCode)): $failure" }
        try {
            $result = & $probe
            if ($result) { return $result }
        } catch [System.Windows.Automation.ElementNotAvailableException] { }
        Start-Sleep -Milliseconds 150
    } while ((Get-Date) -lt $deadline)
    throw "$failure Windows seen: $($script:observedWindows.Keys -join ', ')."
}

$windowName = "JVT WPF $([char]183) $fixtureName"
try {
    $first = Start-Jvt -OpenFixture
    $editor = Wait-Until $first {
        $window = WindowFor $first $windowName
        if ($window -and (SliderValue $window 'CurrentSlider') -gt 550) { $window }
    } 'The source did not begin playing before editing.'
    Invoke-Control $editor 'buttonPauseToggle'
    [void](Wait-Until $first {
        $button = ControlById $editor 'buttonPauseToggle'
        $button -and $button.Current.Name -like '*Resume*'
    } 'The editor did not pause after invoking Pause.')
    Invoke-Control $editor 'buttonClipStart'
    $saved = Wait-Until $first {
        if (Test-Path $copy) {
            $value = Get-Content $copy -Raw | ConvertFrom-Json
            if ($value.Selection.StartTicks -gt 0 -and $value.PlayheadTicks -gt 0) { $value }
        }
    } 'The live editor did not autosave the marked range.'
    if ($saved.Selection.Source -ne $Sample) { throw 'Autosave recorded the wrong source.' }
    $digest = (Get-FileHash $copy).Hash
    # This explicitly bypasses MainWindow.Closing and its final save.
    Stop-Jvt $first

    $later = Start-Jvt
    $dialog = Wait-Until $later { WindowFor $later 'JVT recovery' } 'No startup recovery dialog after force-stop.'
    Invoke-Control $dialog 'DeferRecovery'
    [void](Wait-Until $later { WindowFor $later 'JVT WPF' } 'Not now did not return to the editor.')
    Stop-Jvt $later
    if ((Get-FileHash $copy).Hash -ne $digest) { throw 'Not now overwrote the recovery copy.' }

    $restore = Start-Jvt
    $dialog = Wait-Until $restore { WindowFor $restore 'JVT recovery' } 'Deferred recovery did not survive the next restart.'
    Invoke-Control $dialog 'RestoreRecovery'
    $editor = Wait-Until $restore {
        $window = WindowFor $restore $windowName
        if (!$window) { return }
        $button = ControlById $window 'buttonPauseToggle'
        $head = SliderValue $window 'CurrentSlider'
        $mark = SliderValue $window 'StartSlider'
        if ($button -and $button.Current.Name -like '*Resume*' -and
            [Math]::Abs($head - ($saved.PlayheadTicks / 10000)) -lt 240 -and
            [Math]::Abs($mark - ($saved.Selection.StartTicks / 10000)) -lt 60) { $window }
    } 'Restore did not reopen the recording at its saved mark and paused playhead.'
    $at = SliderValue $editor 'CurrentSlider'
    Start-Sleep -Milliseconds 500
    if ([Math]::Abs((SliderValue $editor 'CurrentSlider') - $at) -gt 150) { throw 'Recovered playback did not stay paused.' }
    Stop-Jvt $restore

    $discard = Start-Jvt
    $dialog = Wait-Until $discard { WindowFor $discard 'JVT recovery' } 'No recovery dialog before discard.'
    Invoke-Control $dialog 'DiscardRecovery'
    [void](Wait-Until $discard { !(Test-Path $copy) } 'Discard did not remove the recovery copy.')
    Stop-Jvt $discard

    '{invalid' | Set-Content -Encoding ascii $copy
    $invalid = Start-Jvt
    [void](Wait-Until $invalid { WindowFor $invalid 'JVT WPF' } 'A corrupt copy blocked startup.')
    if (WindowFor $invalid 'JVT recovery') { throw 'A corrupt copy was offered for restore.' }
    Write-Host 'Crash recovery passed in the portable executable: real Mark In, timed autosave, process killed, defer, restore paused, discard and corrupt startup.'
} catch {
    foreach ($path in @("jvt-recovery-smoke.log", "jvt-recovery-smoke-errors.log")) {
        Get-Content (Join-Path $env:RUNNER_TEMP $path) -Tail 35 -ErrorAction SilentlyContinue
    }
    throw
} finally {
    foreach ($process in @($first,$later,$restore,$discard,$invalid)) { Stop-Jvt $process }
    Remove-Item $copy -ErrorAction SilentlyContinue
}
