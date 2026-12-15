param([Parameter(Mandatory)][string]$ManifestDirectory)

$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -cne 'true' -or -not $env:RUNNER_TEMP) {
    throw 'Run this lifecycle check only on a disposable GitHub-hosted Windows runner.'
}
$keyPath = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\Janicxz.JVT'
$registry = [Microsoft.Win32.RegistryKey]::OpenBaseKey('CurrentUser', 'Registry64')
$installRoot = Join-Path $env:LOCALAPPDATA 'Programs\JVT'
$settingsRoot = Join-Path $env:LOCALAPPDATA 'JVT'
$sentinel = Join-Path $settingsRoot 'winget-lifecycle-test.txt'
$existing = $registry.OpenSubKey($keyPath)
if ($existing -or (Test-Path $installRoot) -or (Test-Path $settingsRoot)) {
    if ($existing) { $existing.Dispose() }
    throw 'Expected a clean Windows profile.'
}

function Invoke-Setup($Path, $Arguments) {
    $result = Start-Process -FilePath $Path -ArgumentList $Arguments -Wait -PassThru
    if ($result.ExitCode -ne 0) { throw "Setup failed: $($result.ExitCode)" }
}

function Assert-Registration($Version) {
    $key = $registry.OpenSubKey($keyPath)
    if (-not $key) { throw "Missing HKCU uninstall registration: $keyPath" }
    try {
        $product = $key.Name.Split('\')[-1]
        $manifest = Get-Content (Join-Path $ManifestDirectory 'Janiczx.JVT.installer.yaml') -Raw
        $entry = [regex]::Match($manifest, '(?m)^AppsAndFeaturesEntries: (.+)$').Groups[1].Value | ConvertFrom-Json
        $actual = [ordered]@{
            ProductCode = $product
            DisplayName = $key.GetValue('DisplayName')
            Publisher = $key.GetValue('Publisher')
            DisplayVersion = $key.GetValue('DisplayVersion')
        }
        foreach ($name in $actual.Keys) {
            $expected = if ($name -eq 'DisplayVersion') { $Version } else { $entry.$name }
            if ($actual[$name] -cne $expected) { throw "Unexpected registry ${name}: $($actual[$name])" }
        }
        if ($Version -eq '2.2.1' -and $entry.DisplayVersion -cne $actual.DisplayVersion) {
            throw 'Manifest DisplayVersion differs from the installed release.'
        }
        Write-Host ($actual | ConvertTo-Json -Compress)
        if ($key.GetValue('InstallLocation') -cne $installRoot -or
            $key.GetValue('QuietUninstallString') -cne ('"' + (Join-Path $installRoot 'Uninstall.exe') + '" /S') -or
            -not (Test-Path (Join-Path $installRoot 'JVTWpf.exe'))) { throw 'Invalid install registration or payload.' }
    } finally { $key.Dispose() }
}

function Remove-JVT {
    Invoke-Setup (Join-Path $installRoot 'Uninstall.exe') '/S'
    for ($i = 0; $i -lt 30; $i++) {
        $entry = $registry.OpenSubKey($keyPath)
        if ($entry) { $entry.Dispose() }
        if (-not $entry -and -not (Test-Path (Join-Path $installRoot 'JVTWpf.exe'))) { return }
        Start-Sleep -Seconds 1
    }
    throw 'Uninstall did not remove the app and registration.'
}

# Verify the actual public prior release, not a local version-number fixture.
$prior = Join-Path $env:RUNNER_TEMP 'jvt-2.2.0.exe'
Invoke-WebRequest 'https://github.com/Janicxz/JVT/releases/download/v2.2.0/JVT-Windows-Setup.exe' -OutFile $prior
if ((Get-FileHash $prior).Hash -cne '093157E9C6F1398B0EB85AAAC6442602795DBE38657521168DFD3FE49AB0E15C') {
    throw 'Unexpected v2.2.0 installer hash.'
}
$installer = Join-Path $env:RUNNER_TEMP 'jvt-2.2.1.exe'
$manifest = Get-Content (Join-Path $ManifestDirectory 'Janiczx.JVT.installer.yaml') -Raw
$item = [regex]::Match($manifest, '(?m)^Installers: (.+)$').Groups[1].Value | ConvertFrom-Json
Invoke-WebRequest $item.InstallerUrl -OutFile $installer
if ((Get-FileHash $installer).Hash -cne $item.InstallerSha256) { throw 'Manifest installer hash mismatch.' }
try {
    Invoke-Setup $installer '/S'
    Assert-Registration '2.2.1'
    Remove-JVT
    Invoke-Setup $prior '/S'
    Assert-Registration '2.2.0'
    New-Item -ItemType Directory -Force $settingsRoot | Out-Null
    Set-Content -LiteralPath $sentinel 'keep'
    Invoke-Setup $installer '/S'
    Assert-Registration '2.2.1'
    if ((Get-Content -LiteralPath $sentinel) -cne 'keep') { throw 'Upgrade changed user data.' }
    Remove-JVT
    if ((Get-Content -LiteralPath $sentinel) -cne 'keep') { throw 'Uninstall changed user data.' }
    Write-Host 'PASS: fresh install, v2.2.0 upgrade, registry metadata, quiet removal and user data preservation.'
} finally { $registry.Dispose() }
