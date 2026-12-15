[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$Installer,
    [Parameter(Mandatory=$true)][string]$PreviousInstaller,
    [Parameter(Mandatory=$true)][string]$PortableDirectory,
    [Parameter(Mandatory=$true)][string]$Version,
    [Parameter(Mandatory=$true)][ValidatePattern('^[0-9a-f]{40}$')][string]$Commit
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ($env:GITHUB_ACTIONS -cne 'true' -or !$env:RUNNER_TEMP) {
    throw 'This smoke test requires the disposable Windows GitHub Actions profile.'
}

$installerPath = (Resolve-Path -LiteralPath $Installer).Path
$previousPath = (Resolve-Path -LiteralPath $PreviousInstaller).Path
$portable = (Resolve-Path -LiteralPath $PortableDirectory).Path
$versionInfo = [Diagnostics.FileVersionInfo]::GetVersionInfo($installerPath)
if ($versionInfo.ProductVersion -notin @($Version, "$Version.0") -or
    $versionInfo.FileVersion -notin @($Version, "$Version.0")) {
    throw "Installer PE metadata does not match $Version. Product=$($versionInfo.ProductVersion), File=$($versionInfo.FileVersion)."
}
if (Test-Path -LiteralPath (Join-Path $portable 'installer')) { throw 'Installer sources leaked into the portable ZIP.' }
if (!(Test-Path -LiteralPath (Join-Path $portable 'JVT.portable') -PathType Leaf)) { throw 'The portable ZIP has lost its marker.' }

$defaultPath = Join-Path $env:LOCALAPPDATA 'Programs\JVT'
$settingsRoot = Join-Path $env:LOCALAPPDATA 'JVT'
$testId = [Guid]::NewGuid().ToString('N')
$scratch = Join-Path $env:RUNNER_TEMP "JVT Installer Smoke $testId"
$customPath = Join-Path $scratch 'Absent Parent\Custom JVT'
$conflictPath = Join-Path $scratch 'Existing Portable Folder'
$startLink = Join-Path ([Environment]::GetFolderPath('Programs')) 'JVT\JVT.lnk'
$desktopLink = Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'JVT.lnk'
$keyName = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\Janicxz.JVT'
$reg = [Microsoft.Win32.RegistryKey]::OpenBaseKey([Microsoft.Win32.RegistryHive]::CurrentUser, [Microsoft.Win32.RegistryView]::Registry64)
$app = $null
$nsisTrace = Join-Path $env:RUNNER_TEMP 'jvt-nsis-lifecycle.log'
$script:installerFailure = ''
$oldTrace = $env:JVT_INSTALLER_SMOKE_TRACE
$sentinels = [ordered]@{}
$createdUserDirs = [System.Collections.Generic.List[string]]::new()

function Assert-Equal($actual, $expected, [string]$context) {
    if ($actual -cne $expected) { throw "$context - expected '$expected', got '$actual'." }
}

function Read-InstallerTrace([string]$Label) {
    $script:installerFailure = ''
    if (Test-Path -LiteralPath $nsisTrace -PathType Leaf) {
        $script:installerFailure = Get-Content -LiteralPath $nsisTrace -Raw
        if ($script:installerFailure) {
            foreach ($line in ($script:installerFailure.TrimEnd() -split '\r?\n')) {
                Write-Host "NSIS trace ($Label): $line"
            }
        }
    }
}

function Invoke-CheckedProcess([string]$File, [string]$Arguments, [string]$Label, [int]$Seconds = 55) {
    $script:installerFailure = ''
    Remove-Item -LiteralPath $nsisTrace -Force -ErrorAction SilentlyContinue
    $proc = Start-Process -FilePath $File -ArgumentList $Arguments -PassThru -WorkingDirectory $scratch
    try {
        if (!$proc.WaitForExit($Seconds * 1000)) {
            Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
            Read-InstallerTrace $Label
            throw "$Label timed out."
        }
        $proc.Refresh()
        Write-Host "$Label exited $($proc.ExitCode)."
        if ($proc.ExitCode -ne 0) { Read-InstallerTrace $Label }
        return $proc.ExitCode
    } finally { $proc.Dispose() }
}

function Assert-InstallerRefuses([string]$Arguments, [string]$Label, [string]$Reason, [int]$Seconds = 55) {
    Assert-Equal (Invoke-CheckedProcess $installerPath $Arguments $Label $Seconds) 2 $Label
    if ($script:installerFailure -notmatch [regex]::Escape($Reason)) {
        throw "$Label must fail for this reason: $Reason. Actual trace: $script:installerFailure"
    }
}

function Assert-AppRegistration([string]$Root, [string]$ExpectedVersion, [bool]$ExpectDesktop) {
    $key = $reg.OpenSubKey($keyName)
    if (!$key) { throw 'Per-user Installed apps entry missing.' }
    try {
        Assert-Equal ($key.GetValue('DisplayName')) 'JVT' 'Installed apps display name'
        Assert-Equal ($key.GetValue('DisplayVersion')) $ExpectedVersion 'Installed apps version'
        Assert-Equal ($key.GetValue('InstallLocation')) $Root 'Installed apps location'
        $uninstaller = '"' + (Join-Path $Root 'Uninstall.exe') + '"'
        Assert-Equal ($key.GetValue('UninstallString')) $uninstaller 'Registered uninstall command'
        Assert-Equal ($key.GetValue('QuietUninstallString')) ($uninstaller + ' /S') 'Registered quiet uninstall command'
    } finally { $key.Dispose() }
    if (!(Test-Path -LiteralPath $startLink -PathType Leaf)) { throw 'Start menu shortcut absent.' }
    Assert-Equal (Test-Path -LiteralPath $desktopLink -PathType Leaf) $ExpectDesktop 'Optional desktop shortcut presence'
    $shell = New-Object -ComObject WScript.Shell
    try {
        foreach ($link in @($startLink, $desktopLink)) {
            if (!(Test-Path -LiteralPath $link -PathType Leaf)) { continue }
            $shortcut = $shell.CreateShortcut($link)
            try {
                Assert-Equal $shortcut.TargetPath (Join-Path $Root 'JVTWpf.exe') 'Shortcut executable'
                if ($shortcut.WorkingDirectory) { Assert-Equal $shortcut.WorkingDirectory $Root 'Shortcut working directory' }
            } finally { [void][Runtime.InteropServices.Marshal]::ReleaseComObject($shortcut) }
        }
    } finally { [void][Runtime.InteropServices.Marshal]::ReleaseComObject($shell) }
}

function Assert-Installed([string]$Root, [string]$ExpectedVersion, [string]$Build, [bool]$ExpectDesktop = $false) {
    foreach ($name in @('JVTWpf.exe','JVTWpf.dll','hostfxr.dll','coreclr.dll','FlyleafLib.dll','Flyleaf.FFmpeg.ABI.dll','LICENSE','LICENSING.md','JVT-SOURCE.txt','THIRD-PARTY-NOTICES.md')) {
        $installed = Join-Path $Root $name
        if (!(Test-Path -LiteralPath $installed -PathType Leaf)) { throw "Installed payload missing $name." }
        $left = (Get-FileHash -LiteralPath $installed -Algorithm SHA256).Hash
        $right = (Get-FileHash -LiteralPath (Join-Path $portable $name) -Algorithm SHA256).Hash
        Assert-Equal $left $right "Installer must use the exact portable build bytes for $name"
    }
    $portableLicenses = Join-Path $portable 'licenses'
    foreach ($notice in Get-ChildItem -LiteralPath $portableLicenses -File -Recurse) {
        $relative = $notice.FullName.Substring($portableLicenses.Length + 1)
        $installed = Join-Path (Join-Path $Root 'licenses') $relative
        if (!(Test-Path -LiteralPath $installed -PathType Leaf)) { throw "Installed notices missing $relative." }
        Assert-Equal (Get-FileHash -LiteralPath $installed).Hash (Get-FileHash -LiteralPath $notice.FullName).Hash "Installed notice differs: $relative"
    }
    foreach ($name in @('JVT.portable','ffme.win.dll','installer')) {
        if (Test-Path -LiteralPath (Join-Path $Root $name)) { throw "Disallowed installed file/directory: $name." }
    }
    foreach ($name in @('JVT.install','Uninstall.exe','ffmpeg\playback-flyleaf-x64\SETUP.txt','ffmpeg\encoder\SETUP.txt')) {
        if (!(Test-Path -LiteralPath (Join-Path $Root $name) -PathType Leaf)) { throw "Installer-owned file absent: $name." }
    }
    Assert-Equal ((Get-Content (Join-Path $Root 'JVT-BUILD.txt') -Raw).Trim()) $Build 'Installed commit marker'
    Assert-AppRegistration $Root $ExpectedVersion $ExpectDesktop
}

function Assert-NoNativeDependencies([string]$Root) {
    $native = @(Get-ChildItem (Join-Path $Root 'ffmpeg') -Recurse -File | Where-Object { $_.Extension -in @('.dll','.exe') })
    Assert-Equal $native.Count 0 'Fresh installer must not bundle FFmpeg tools or native libraries'
}

function Start-WizardAndCheck([string]$Root) {
    Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
    $script:app = Start-Process -FilePath (Join-Path $Root 'JVTWpf.exe') -PassThru -WorkingDirectory $scratch
    $condition = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::ProcessIdProperty, [int]$script:app.Id)
    $selectEnglish = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::AutomationIdProperty, 'setupLanguage-en')
    $continueLanguage = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::AutomationIdProperty, 'continueSetupLanguage')
    $stop = [Diagnostics.Stopwatch]::StartNew()
    do {
        $script:app.Refresh()
        if ($script:app.HasExited) { throw "Installed application exited before the setup wizard: $($script:app.ExitCode)." }
        $nodes = [Windows.Automation.AutomationElement]::RootElement.FindAll(
            [Windows.Automation.TreeScope]::Children, $condition)
        foreach ($node in $nodes) {
            try {
                if ($node.Current.Name -ceq 'Setup wizard') {
                    Write-Host 'Fresh installed app opened the dependency setup wizard with no native FFmpeg.'
                    return
                }
                $english = $node.FindFirst([Windows.Automation.TreeScope]::Descendants, $selectEnglish)
                $continue = $node.FindFirst([Windows.Automation.TreeScope]::Descendants, $continueLanguage)
                if ($null -ne $english -and $null -ne $continue -and $continue.Current.IsEnabled) {
                    $english.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
                    $continue.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
                }
            } catch [Windows.Automation.ElementNotAvailableException] { }
        }
        Start-Sleep -Milliseconds 250
    } while ($stop.Elapsed.TotalSeconds -lt 30)
    throw 'No dependency setup wizard was visible for the installed app.'
}

function Stop-SmokeApp {
    if ($script:app) {
        try {
            $script:app.Refresh()
            if (!$script:app.HasExited) {
                Stop-Process -Id $script:app.Id -Force
                if (!$script:app.WaitForExit(5000)) { throw 'Could not close the smoke-test app.' }
            }
        } finally {
            $script:app.Dispose()
            $script:app = $null
        }
    }
}

function Test-InstallerStopped {
    try { $mutex = [Threading.Mutex]::OpenExisting('Local\Janicxz.JVT.Setup') }
    catch [Threading.WaitHandleCannotBeOpenedException] { return $true }
    $mutex.Dispose()
    return $false
}

function Wait-Uninstalled([string]$Root) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        $key = $reg.OpenSubKey($keyName)
        if ($key) { $key.Dispose() }
        if (!$key -and !(Test-Path -LiteralPath (Join-Path $Root 'JVTWpf.exe')) -and
            !(Test-Path -LiteralPath $startLink) -and !(Test-Path -LiteralPath $desktopLink) -and
            (Test-InstallerStopped)) { return }
        Start-Sleep -Milliseconds 200
    } while ($timer.Elapsed.TotalSeconds -lt 25)
    Read-InstallerTrace 'Uninstall completion'
    $remaining = @()
    $key = $reg.OpenSubKey($keyName)
    if ($key) {
        try { $remaining += 'Installed Apps registration' } finally { $key.Dispose() }
    }
    if (Test-Path -LiteralPath (Join-Path $Root 'JVTWpf.exe')) { $remaining += 'JVTWpf.exe' }
    if (Test-Path -LiteralPath $startLink) { $remaining += 'Start menu shortcut' }
    if (Test-Path -LiteralPath $desktopLink) { $remaining += 'desktop shortcut' }
    if (!(Test-InstallerStopped)) { $remaining += 'installer mutex' }
    throw "Uninstall did not finish in time. Remaining footprint: $($remaining -join ', ')."
}

function Add-PreservationFixture([string]$Path) {
    $parent = Split-Path -LiteralPath $Path
    if (!(Test-Path -LiteralPath $parent)) {
        New-Item -ItemType Directory -Force -Path $parent | Out-Null
        $createdUserDirs.Add($parent)
    }
    if (Test-Path -LiteralPath $Path) { throw "Test fixture would overwrite a real file: $Path" }
    $content = "preservation-fixture:$testId" + [Environment]::NewLine
    [IO.File]::WriteAllText($Path,$content)
    $sentinels[$Path] = $content
}

function Assert-Preserved {
    foreach ($pair in $sentinels.GetEnumerator()) {
        if (!(Test-Path -LiteralPath $pair.Key -PathType Leaf)) { throw "User-owned fixture was removed: $($pair.Key)" }
        Assert-Equal ([IO.File]::ReadAllText($pair.Key)) $pair.Value 'User-owned bytes changed'
    }
}

try {
    if ($env:GITHUB_ACTIONS -cne 'true') { throw 'The lifecycle smoke test requires an isolated GitHub Actions Windows runner.' }
    $env:JVT_INSTALLER_SMOKE_TRACE = '1'
    $existing = $reg.OpenSubKey($keyName)
    if ($existing) {
        $existing.Dispose()
        throw 'Refusing to run over an existing registered JVT install.'
    }
    foreach ($path in @($defaultPath,$startLink,$desktopLink)) {
        if (Test-Path -LiteralPath $path) { throw "Unexpected preexisting installation footprint: $path" }
    }
    New-Item -ItemType Directory -Path $scratch,$conflictPath | Out-Null
    Add-PreservationFixture (Join-Path $conflictPath 'JVT.portable')
    Add-PreservationFixture (Join-Path $conflictPath 'JVTWpf.exe')
    Assert-InstallerRefuses "/S /D=$conflictPath" 'Reject occupied portable folder' 'This is a portable JVT folder.'
    Assert-Preserved
    $conflictRegistration = $reg.OpenSubKey($keyName)
    if ($conflictRegistration) { $conflictRegistration.Dispose(); throw 'Rejected install registered an application.' }

    $realJunctionTarget = Join-Path $scratch 'Unrelated Files'
    $junction = Join-Path $scratch 'Redirected Folder'
    New-Item -ItemType Directory -Path $realJunctionTarget | Out-Null
    Add-PreservationFixture (Join-Path $realJunctionTarget 'Personal notes.txt')
    New-Item -ItemType Junction -Path $junction -Value $realJunctionTarget | Out-Null
    try {
        $redirectedPath = Join-Path $junction 'Missing Parent\JVT'
        Assert-InstallerRefuses "/S /D=$redirectedPath" 'Reject install through a directory junction' 'symbolic link or junction'
        if (Test-Path -LiteralPath (Join-Path $realJunctionTarget 'Missing Parent')) {
            throw 'Rejected install created files through a junction.'
        }
        Assert-Preserved
    } finally {
        # Windows PowerShell 5.1 Remove-Item can throw on a junction.
        # Nonrecursive RemoveDirectory semantics unlink just this scratch fixture.
        if ([IO.Directory]::Exists($junction)) { [IO.Directory]::Delete($junction, $false) }
    }

    Assert-Equal (Invoke-CheckedProcess $installerPath '/S' 'Fresh default per-user install') 0 'Silent install'
    Assert-Installed $defaultPath $Version $Commit
    Assert-NoNativeDependencies $defaultPath
    Assert-Equal (Invoke-CheckedProcess (Join-Path $defaultPath 'JVTWpf.exe') '--check-ffmpeg' 'Report missing FFmpeg gracefully' 25) 2 'Missing FFmpeg status'
    Start-WizardAndCheck $defaultPath
    Stop-SmokeApp
    Assert-Equal (Invoke-CheckedProcess (Join-Path $defaultPath 'Uninstall.exe') '/S' 'Remove default installed copy') 0 'Silent uninstall'
    Wait-Uninstalled $defaultPath

    Assert-Equal (Invoke-CheckedProcess $previousPath "/S /D=$customPath" 'Install prior-version fixture in spaced custom directory') 0 'Silent custom install'
    Assert-Installed $customPath '2.1.0' ('0'*40)
    Assert-NoNativeDependencies $customPath

    # These are data fixtures only; the working runtime is the earlier Windows CI job.
    Add-PreservationFixture (Join-Path $settingsRoot "installer-test-$testId.json")
    $videos = [Environment]::GetFolderPath('MyVideos')
    $outputRoot = if ($videos) { Join-Path $videos 'JVT' } else { Join-Path $settingsRoot 'videos' }
    Add-PreservationFixture (Join-Path $outputRoot "installer-test-$testId.mp4")
    Add-PreservationFixture (Join-Path $customPath 'videos\User exported clip.mp4')
    Add-PreservationFixture (Join-Path $customPath 'User project.jvt')
    Add-PreservationFixture (Join-Path $customPath 'ffmpeg\encoder\ffmpeg.exe')
    Add-PreservationFixture (Join-Path $customPath 'ffmpeg\encoder\ffprobe.exe')
    Add-PreservationFixture (Join-Path $customPath 'ffmpeg\playback-flyleaf-x64\avcodec-63.dll')

    Start-WizardAndCheck $customPath
    Assert-InstallerRefuses '/S' 'Refuse update while registered JVT is running' 'Close all JVT windows before installing or uninstalling.' 25
    $app.Refresh()
    if ($app.HasExited) { throw 'Upgrade killed the running copy instead of refusing safely.' }
    Assert-Installed $customPath '2.1.0' ('0'*40)
    Assert-Preserved
    Stop-SmokeApp

    $lock = [IO.File]::Open((Join-Path $customPath 'JVTWpf.dll'), [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::None)
    try {
        Assert-InstallerRefuses '/S' 'Refuse update while a managed payload file is locked' 'The installer cannot replace or remove this file.' 25
    } finally { $lock.Dispose() }
    Assert-Installed $customPath '2.1.0' ('0'*40)
    Assert-Preserved

    # Simulate a user who enabled the optional desktop shortcut on their earlier install.
    $key = $reg.OpenSubKey($keyName,$true)
    try { $key.SetValue('DesktopShortcut',1,[Microsoft.Win32.RegistryValueKind]::DWord) }
    finally { $key.Dispose() }
    Assert-Equal (Invoke-CheckedProcess $installerPath '/S' 'Upgrade the existing custom installation') 0 'Silent in-place upgrade'
    Assert-Installed $customPath $Version $Commit $true
    Assert-Preserved

    Assert-Equal (Invoke-CheckedProcess (Join-Path $customPath 'Uninstall.exe') '/S' 'Uninstall only owned files and shortcuts') 0 'Targeted quiet uninstall'
    Wait-Uninstalled $customPath
    foreach ($name in @('JVTWpf.exe','JVTWpf.dll','hostfxr.dll','coreclr.dll','FlyleafLib.dll','JVT-BUILD.txt','JVT.install','ffmpeg\encoder\SETUP.txt')) {
        if (Test-Path -LiteralPath (Join-Path $customPath $name)) { throw "Installer-owned file survived uninstall: $name." }
    }
    Assert-Preserved
    Write-Host 'PASS: fresh per-user app and wizard, portable conflict guard, running-app guard, in-place upgrade, and data-preserving uninstall.'
} finally {
    Stop-SmokeApp
    if (Test-Path -LiteralPath $scratch) {
        # Only clean the installer footprint if it is one that this test itself registered.
        $key = $reg.OpenSubKey($keyName)
        if ($key) {
            try { $ownedRoot = $key.GetValue('InstallLocation') } finally { $key.Dispose() }
            if ($ownedRoot -in @($customPath,$defaultPath)) {
                $uninstaller = Join-Path $ownedRoot 'Uninstall.exe'
                if (Test-Path -LiteralPath $uninstaller -PathType Leaf) {
                    try {
                        [void](Invoke-CheckedProcess $uninstaller '/S' 'Cleanup of test-owned installation')
                        Wait-Uninstalled $ownedRoot
                    } catch { Write-Warning $_ }
                }
            }
        }
        foreach ($pair in $sentinels.GetEnumerator()) {
            if (Test-Path -LiteralPath $pair.Key -PathType Leaf) {
                if ([IO.File]::ReadAllText($pair.Key) -ceq $pair.Value) { Remove-Item -LiteralPath $pair.Key -Force }
            }
        }
        foreach ($path in $createdUserDirs) {
            if ((Test-Path -LiteralPath $path -PathType Container) -and
                !(Get-ChildItem -LiteralPath $path -Force | Select-Object -First 1)) {
                Remove-Item -LiteralPath $path
            }
        }
        Remove-Item -LiteralPath $scratch -Recurse -Force -ErrorAction SilentlyContinue
    }
    $env:JVT_INSTALLER_SMOKE_TRACE = $oldTrace
    $reg.Dispose()
}
