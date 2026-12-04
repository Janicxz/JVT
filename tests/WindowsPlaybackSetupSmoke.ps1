param(
    [Parameter(Mandatory=$true)][string]$Portable,
    [string]$Sample
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$root = Join-Path $Portable 'ffmpeg/playback-flyleaf-x64'
$app = (Resolve-Path (Join-Path $Portable 'JVTWpf.exe')).Path
$encoder = Join-Path $Portable 'ffmpeg/encoder'
$playbackNote = (Get-FileHash (Join-Path $root 'SETUP.txt')).Hash
$encoderNote = (Get-FileHash (Join-Path $encoder 'SETUP.txt')).Hash
$native = @('avcodec-63.dll','avformat-63.dll','avutil-61.dll','avfilter-12.dll','avdevice-63.dll','swresample-7.dll','swscale-10.dll')
if (Test-Path (Join-Path $root 'avcodec-63.dll')) { throw 'Fixture must begin without native playback files.' }
$setupError = Join-Path $env:RUNNER_TEMP 'jvt-one-click-setup.stderr.log'
$restarted = $null
function Find-Restarted {
    @(Get-Process -Name 'JVTWpf' -ErrorAction SilentlyContinue | Where-Object { $_.Id -ne $process.Id -and $_.Path -ieq $app })
}
if ($Sample) {
    $sampleFile = Get-Item -LiteralPath $Sample
    # Deliberately pass a relative, spaced filename. The relaunched app runs in the
    # portable folder, so leaving the relative argument unchanged would lose the clip.
    if (!$sampleFile.Name.Contains(' ') -or $sampleFile.DirectoryName -ieq (Split-Path $app)) {
        throw 'Restart smoke needs a recording with spaces outside the portable folder.'
    }
    $process = Start-Process $app -ArgumentList @('--open', ('"{0}"' -f $sampleFile.Name)) -WorkingDirectory $sampleFile.DirectoryName -RedirectStandardError $setupError -PassThru
} else {
    $process = Start-Process $app -WorkingDirectory $env:RUNNER_TEMP -RedirectStandardError $setupError -PassThru
}
try {
    # Windows PowerShell's Start-Process with redirection returns a Process that
    # can lose its exit code unless we retain its handle while it is still alive.
    $null = $process.Handle
    function Find-Control([string]$Property, [string]$Value, [int]$ProcessId = $process.Id) {
        $byProcess = [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $ProcessId)
        $windows = [System.Windows.Automation.AutomationElement]::RootElement.FindAll(
            [System.Windows.Automation.TreeScope]::Children, $byProcess)
        $byValue = if ($Property -eq 'Id') { [System.Windows.Automation.AutomationElement]::AutomationIdProperty }
                   else { [System.Windows.Automation.AutomationElement]::NameProperty }
        $wanted = [System.Windows.Automation.PropertyCondition]::new($byValue, $Value)
        foreach ($window in $windows) {
            try {
                $element = $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $wanted)
                if ($null -ne $element -and $element.Current.IsEnabled -and !$element.Current.IsOffscreen) { return $element }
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
    if ((Get-FileHash (Join-Path $root 'avcodec-63.dll') -Algorithm SHA256).Hash -ine 'c762ea7a54e9a066578cde0ee90f18afe3475d1ca827b1c34d187bf588f4b341') {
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

    if ($Sample) {
        $noticeId = 'recordingSetupRestartNotice'
        $ready = (Get-Date).AddSeconds(30)
        do {
            if ($process.HasExited) { throw 'Setup restarted before the optional steps were applied.' }
            $notice = Find-Control Id $noticeId
            $skipButton = Find-Control Id 'skipRecordingSetup'
            if ($null -ne $notice -and $null -ne $skipButton) { break }
            Start-Sleep -Milliseconds 250
        } while ((Get-Date) -lt $ready)
        if ($null -eq $notice -or $notice.Current.Name -notlike '*JVT will restart*') {
            throw 'The verified playback installation did not show an explicit restart notice.'
        }
        if ($null -eq $skipButton -or $skipButton.Current.Name -ne 'Skip optional setup and restart') {
            throw 'The Skip button did not say JVT will restart.'
        }
        if (@(Find-Restarted).Count -ne 0) { throw 'An extra JVT instance started before setup was finished.' }

        Invoke-Control Id 'nextRecordingSetup'
        $until = (Get-Date).AddSeconds(15)
        do {
            $checkBox = Find-Control Name 'OBS Studio'
            if ($null -ne $checkBox) { break }
            Start-Sleep -Milliseconds 200
        } while ((Get-Date) -lt $until)
        if ($null -eq $checkBox) { throw 'The recording app choices were unavailable once playback was installed.' }
        $checkBox.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
        Invoke-Control Id 'nextRecordingSetup'
        $until = (Get-Date).AddSeconds(15)
        do {
            $findFolders = Find-Control Id 'findRecordingSetupFolders'
            if ($null -ne $findFolders) { break }
            Start-Sleep -Milliseconds 200
        } while ((Get-Date) -lt $until)
        if ($null -eq $findFolders) { throw 'The optional folder step did not appear before restart.' }
        Invoke-Control Id 'nextRecordingSetup'
        Invoke-Control Name 'Apply and restart'

        if (!$process.WaitForExit(15000)) {
            $process.Refresh()
            throw "Setup process $($process.Id) did not exit within 15 seconds after Apply (window: '$($process.MainWindowTitle)')."
        }
        $exitCode = $process.ExitCode
        if ($null -eq $exitCode) { throw 'Windows did not report the old setup process exit code.' }
        if ($exitCode -ne 0) {
            throw "Setup process $($process.Id) returned exit code $exitCode after Apply; detected $(@(Find-Restarted).Count) replacement process(es)."
        }
        Write-Host "The original setup process exited cleanly after applying selections: $($process.Id)."
        $until = (Get-Date).AddSeconds(45)
        $confirmedMode = $false
        $opened = $false
        do {
            $copies = @(Find-Restarted)
            if ($copies.Count -gt 1) { throw 'Setup relaunched JVT more than once.' }
            if ($copies.Count -eq 1) {
                $restarted = $copies[0]
                try {
                    $wizard = Find-Control Id 'skipRecordingSetup' $restarted.Id
                    if ($null -ne $wizard) { throw 'The restarted process repeated the first-run wizard.' }
                    $mode = Find-Control Id 'confirmWorkspaceMode' $restarted.Id
                    if ($null -ne $mode -and !$confirmedMode) {
                        $mode.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
                        $confirmedMode = $true
                    }
                    $restarted.Refresh()
                    if ($restarted.MainWindowTitle -like ('*' + $sampleFile.Name + '*')) { $opened = $true; break }
                } catch [System.Windows.Automation.ElementNotAvailableException] { }
            }
            Start-Sleep -Milliseconds 250
        } while ((Get-Date) -lt $until)
        if (!$opened -or !$confirmedMode -or $restarted.WaitForExit(3500) -or @(Find-Restarted).Count -ne 1) {
            throw 'Exactly one restarted JVT should open the original spaced recording and stay open.'
        }
        $saved = Get-Content (Join-Path $Portable 'settings/recording-setup.json') -Raw | ConvertFrom-Json
        if (!$saved.Completed -or $saved.Apps -notcontains 'OBS Studio') { throw 'The optional selection was not saved before restart.' }
        Write-Host 'The wizard saved optional choices, restarted once, and opened the original recording.'
    }
} finally {
    foreach ($child in @(Find-Restarted)) {
        if (!$child.HasExited) {
            [void]$child.CloseMainWindow()
            if (!$child.WaitForExit(6000)) { Stop-Process -Id $child.Id -Force }
        }
    }
    if (!$process.HasExited) { [void]$process.CloseMainWindow() }
    if (!$process.WaitForExit(6000)) { Stop-Process -Id $process.Id -Force }
    if (Test-Path $setupError) { Get-Content $setupError }
}
