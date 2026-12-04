param([Parameter(Mandatory=$true)][string]$Portable)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$root = Join-Path $Portable 'ffmpeg/playback-flyleaf-x64'
$app = Join-Path $Portable 'JVTWpf.exe'
$encoder = Join-Path $Portable 'ffmpeg/encoder'
$playbackNote = (Get-FileHash (Join-Path $root 'SETUP.txt')).Hash
$encoderNote = (Get-FileHash (Join-Path $encoder 'SETUP.txt')).Hash
$native = @('avcodec-63.dll','avformat-63.dll','avutil-61.dll','avfilter-12.dll','avdevice-63.dll','swresample-7.dll','swscale-10.dll')
if (Test-Path (Join-Path $root 'avcodec-63.dll')) { throw 'Fixture must begin without native playback files.' }
$setupError = Join-Path $env:RUNNER_TEMP 'jvt-one-click-setup.stderr.log'
$process = Start-Process $app -WorkingDirectory $env:RUNNER_TEMP -RedirectStandardError $setupError -PassThru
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
    Write-Host 'Declined the download on the first attempt.'
    if (Test-Path (Join-Path $root 'avcodec-63.dll')) { throw 'Declining setup installed files.' }
    Invoke-Control Id 'downloadFlyleafPlayback'
    Invoke-Control Name 'Yes'
    Write-Host 'Confirmed the playback download.'
    $deadline = (Get-Date).AddMinutes(4)
    do {
        if ($process.HasExited) { throw "Setup exited during install ($($process.ExitCode))." }
        if (Test-Path (Join-Path $root 'JVT-PLAYBACK-SOURCE.txt')) { break }
        $report = Find-Control Name 'Setup results'
        if ($null -ne $report) {
            $detail = $report.Current.HelpText
            if ($detail -like 'Automatic playback setup failed*') { throw $detail }
        }
        Start-Sleep -Milliseconds 250
    } while ((Get-Date) -lt $deadline)
    $expected = $native + @('UPSTREAM-LICENSE.txt','JVT-PLAYBACK-SOURCE.txt','SETUP.txt')
    $entries = @(Get-ChildItem -LiteralPath $root -Force)
    if ($entries.Count -ne $expected.Count) { throw "Unexpected playback files after setup: $($entries.Name -join ', ')." }
    foreach ($file in $expected) {
        if (!(Test-Path (Join-Path $root $file) -PathType Leaf)) { throw "Verified setup did not install $file." }
    }
    if ((Get-FileHash (Join-Path $root 'avcodec-63.dll') -Algorithm SHA256).Hash -ine '853bb9cdc32aac0798e622f764d4cdd974f1b5642fc5c9b6e55ff67c6439fa1a') {
        throw 'Setup installed an unexpected avcodec.dll.'
    }
    if ((Get-FileHash (Join-Path $root 'SETUP.txt')).Hash -ne $playbackNote) { throw 'Playback help file changed during setup.' }
    Write-Host 'Playback setup installed only the pinned DLLs and notices after explicit consent.'

    Invoke-Control Id 'downloadFfmpegTools'
    Invoke-Control Name 'Yes'
    Write-Host 'Confirmed the separate encoder download.'
    $deadline = (Get-Date).AddMinutes(4)
    do {
        if ($process.HasExited) { throw "Setup exited during encoder install ($($process.ExitCode))." }
        if (Test-Path (Join-Path $encoder 'JVT-ENCODER-SOURCE.txt')) { break }
        $report = Find-Control Name 'Setup results'
        if ($null -ne $report) {
            $detail = $report.Current.HelpText
            if ($detail -like 'Automatic encoder setup failed*') { throw $detail }
        }
        Start-Sleep -Milliseconds 250
    } while ((Get-Date) -lt $deadline)
    foreach ($file in @('ffmpeg.exe','ffprobe.exe','UPSTREAM-LICENSE.txt','UPSTREAM-README.txt','JVT-ENCODER-SOURCE.txt','SETUP.txt')) {
        if (!(Test-Path (Join-Path $encoder $file) -PathType Leaf)) { throw "Verified setup did not install $file." }
    }
    if ((Get-FileHash (Join-Path $encoder 'SETUP.txt')).Hash -ne $encoderNote) { throw 'Encoder help file changed during setup.' }
    Write-Host 'Both installers work in the clean portable ZIP and preserve their setup notes.'
} finally {
    if (!$process.HasExited) { [void]$process.CloseMainWindow() }
    if (!$process.WaitForExit(6000)) { Stop-Process -Id $process.Id -Force }
    if (Test-Path $setupError) { Get-Content $setupError }
}
