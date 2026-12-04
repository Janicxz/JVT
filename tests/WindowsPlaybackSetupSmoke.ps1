param([Parameter(Mandatory=$true)][string]$Portable)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$root = Join-Path $Portable 'ffmpeg/playback-flyleaf-x64'
$app = Join-Path $Portable 'JVTWpf.exe'
$native = @('avcodec-63.dll','avformat-63.dll','avutil-61.dll','avfilter-12.dll','avdevice-63.dll','swresample-7.dll','swscale-10.dll')
if (Test-Path (Join-Path $root 'avcodec-63.dll')) { throw 'Fixture must begin without native playback files.' }
$process = Start-Process $app -WorkingDirectory $env:RUNNER_TEMP -PassThru
try {
    function Find-Control([string]$Property, [string]$Value) {
        $byProcess = [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ProcessIdProperty, [int]$process.Id)
        $windows = [System.Windows.Automation.AutomationElement]::RootElement.FindAll(
            [System.Windows.Automation.TreeScope]::Children, $byProcess)
        $byValue = if ($Property -eq 'Id') { [System.Windows.Automation.AutomationElement]::AutomationIdProperty }
                   else { [System.Windows.Automation.AutomationElement]::NameProperty }
        $wanted = [System.Windows.Automation.PropertyCondition]::new($byValue, $Value)
        foreach ($window in $windows) {
            try {
                $element = $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $wanted)
                if ($null -ne $element -and $element.Current.IsEnabled) { return $element }
            } catch [System.Windows.Automation.ElementNotAvailableException] { }
        }
        return $null
    }
    function Invoke-Control([string]$Property, [string]$Value, [int]$Seconds = 30) {
        $end = (Get-Date).AddSeconds($Seconds)
        do {
            if ($process.HasExited) { throw "Setup exited unexpectedly ($($process.ExitCode))." }
            $control = Find-Control $Property $Value
            if ($null -ne $control) {
                try {
                    $control.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
                    return
                } catch [System.Windows.Automation.ElementNotAvailableException] { }
            }
            Start-Sleep -Milliseconds 250
        } while ((Get-Date) -lt $end)
        throw "Setup control did not appear: $Value."
    }

    Invoke-Control Id 'downloadFlyleafPlayback'
    Invoke-Control Name 'No'
    if (Test-Path (Join-Path $root 'avcodec-63.dll')) { throw 'Declining setup installed files.' }
    Invoke-Control Id 'downloadFlyleafPlayback'
    Invoke-Control Name 'Yes'
    $deadline = (Get-Date).AddMinutes(4)
    do {
        if ($process.HasExited) { throw "Setup exited during install ($($process.ExitCode))." }
        if (Test-Path (Join-Path $root 'JVT-PLAYBACK-SOURCE.txt')) { break }
        Start-Sleep -Milliseconds 250
    } while ((Get-Date) -lt $deadline)
    $expected = $native + @('UPSTREAM-LICENSE.txt','JVT-PLAYBACK-SOURCE.txt')
    if (@(Get-ChildItem -LiteralPath $root -Force).Count -ne $expected.Count) { throw 'Unexpected playback files after setup.' }
    foreach ($file in $expected) {
        if (!(Test-Path (Join-Path $root $file) -PathType Leaf)) { throw "Verified setup did not install $file." }
    }
    if ((Get-FileHash (Join-Path $root 'avcodec-63.dll') -Algorithm SHA256).Hash -ine '853bb9cdc32aac0798e622f764d4cdd974f1b5642fc5c9b6e55ff67c6439fa1a') {
        throw 'Setup installed an unexpected avcodec.dll.'
    }
    Write-Host 'One-click setup preserved files on declined consent and installed only the pinned DLLs and notices after explicit consent.'
} finally {
    if (!$process.HasExited) { [void]$process.CloseMainWindow() }
    if (!$process.WaitForExit(6000)) { Stop-Process -Id $process.Id -Force }
}
