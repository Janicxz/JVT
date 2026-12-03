param(
    [string] $LegacyOutput = 'JVTWpf/bin/Release',
    [string] $EvaluationDlls,
    [string] $Report = 'playback-platform-results.json'
)
$ErrorActionPreference = 'Stop'
$legacy = (Resolve-Path $LegacyOutput).Path
$reportPath = [IO.Path]::GetFullPath($Report)
$project = Join-Path $PSScriptRoot 'JVTWpf.PlatformEvaluation.csproj'
$scratch = Join-Path ([IO.Path]::GetTempPath()) ('JVT platform evaluation ' + [Guid]::NewGuid().ToString('N'))
New-Item $scratch -ItemType Directory | Out-Null

function Build-Stage([string] $out, [bool] $x64) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    & dotnet build $project -c Release -o $out "-p:EvaluateX64=$($x64.ToString().ToLowerInvariant())"
    if ($LASTEXITCODE -ne 0) { throw "SDK project build failed (EvaluateX64=$x64)." }
    $timer.Stop()
    $script:buildMs = $timer.ElapsedMilliseconds
}

function Install-PrivateTools([string] $out, [string] $dllFolder, [string] $inputDlls) {
    $playback = New-Item -ItemType Directory -Force (Join-Path $out "ffmpeg/$dllFolder")
    $encoder = New-Item -ItemType Directory -Force (Join-Path $out 'ffmpeg/encoder')
    Copy-Item (Join-Path $inputDlls '*.dll') $playback.FullName
    Copy-Item (Join-Path $legacy 'ffmpeg/encoder/ffmpeg.exe') $encoder.FullName
    Copy-Item (Join-Path $legacy 'ffmpeg/encoder/ffprobe.exe') $encoder.FullName
}

function Test-Host([string] $out, [string] $argument, [int] $expected, [string] $what) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $process = Start-Process (Join-Path $out 'JVTWpf.exe') -ArgumentList $argument -PassThru -WorkingDirectory $scratch
    if (!$process.WaitForExit(30000)) {
        Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue
        throw "$what did not exit within 30 seconds."
    }
    $timer.Stop()
    if ($process.ExitCode -ne $expected) {
        throw "$what returned $($process.ExitCode); expected $expected."
    }
    return $timer.ElapsedMilliseconds
}

try {
    $legacySdk = Join-Path $scratch 'Moved SDK x86 net472'
    $modernSdk = Join-Path $scratch 'Moved SDK x64 net10'
    $originalDlls = Join-Path $legacy 'ffmpeg/playback'
    Build-Stage $legacySdk $false
    $legacyBuildMs = $buildMs
    Install-PrivateTools $legacySdk 'playback' $originalDlls
    $legacyCheckMs = Test-Host $legacySdk '--check-ffmpeg' 0 'SDK-style .NET Framework x86 setup'
    Build-Stage $modernSdk $true
    $modernBuildMs = $buildMs
    $modernHostMs = Test-Host $modernSdk '--check-evaluation-host' 0 '.NET 10 x64 process'
    Install-PrivateTools $modernSdk 'playback-x64-evaluation' $originalDlls
    $rejectX86Ms = Test-Host $modernSdk '--check-ffmpeg' 2 '.NET 10 x64 rejects the known x86 playback DLLs'
    $acceptX64 = $null
    if ($EvaluationDlls) {
        $trusted = (Resolve-Path $EvaluationDlls).Path
        Remove-Item -Recurse -Force (Join-Path $modernSdk 'ffmpeg/playback-x64-evaluation')
        Install-PrivateTools $modernSdk 'playback-x64-evaluation' $trusted
        $acceptX64 = Test-Host $modernSdk '--check-ffmpeg' 0 '.NET 10 x64 with local matching playback DLLs'
    }
    $managedFootprint = (Get-ChildItem $modernSdk -File | Measure-Object Length -Sum).Sum
    [ordered]@{
        sdkX86Net472BuildMs = $legacyBuildMs
        sdkX86Net472DependencyCheckMs = $legacyCheckMs
        sdkX64Net10BuildMs = $modernBuildMs
        sdkX64Net10HostStartupMs = $modernHostMs
        sdkX64Net10RejectsX86Ms = $rejectX86Ms
        sdkX64Net10AcceptedMatchingDllCheckMs = $acceptX64
        sdkX64ManagedBuildBytesExcludingRuntimeAndTools = $managedFootprint
        realCaptureEditorGates = 'Not run in this script. See STAGED-EVALUATION.md.'
        productionDefaultChanged = $false
    } | ConvertTo-Json | Tee-Object -FilePath $reportPath
}
finally {
    Remove-Item $scratch -Recurse -Force -ErrorAction SilentlyContinue
}
