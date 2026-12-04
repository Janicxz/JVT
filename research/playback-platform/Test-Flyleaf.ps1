param(
    [string] $LegacyOutput = 'JVTWpf/bin/Release',
    [string] $Report = 'flyleaf-evaluation'
)
$ErrorActionPreference = 'Stop'
$legacy = (Resolve-Path $LegacyOutput).Path
$out = [IO.Path]::GetFullPath($Report)
New-Item $out -ItemType Directory -Force | Out-Null
$scratch = Join-Path ([IO.Path]::GetTempPath()) ('JVT Flyleaf ' + [Guid]::NewGuid().ToString('N'))
$hostDir = Join-Path $scratch 'Moved x64 editor'
$project = Join-Path $PSScriptRoot 'JVTWpf.PlatformEvaluation.csproj'
$env:JVT_FLYLEAF_SOFTWARE_TEST = '1'
New-Item $scratch -ItemType Directory | Out-Null

function Run-Flyleaf([string[]] $ArgList, [int] $Expected, [string] $Label, [int] $Timeout = 30) {
    $stdout = Join-Path $out "$Label.stdout.txt"
    $stderr = Join-Path $out "$Label.stderr.txt"
    $exe = Join-Path $hostDir 'JVTWpf.exe'
    $p = Start-Process $exe -ArgumentList $ArgList -PassThru -WorkingDirectory $scratch `
        -RedirectStandardOutput $stdout -RedirectStandardError $stderr
    try {
        if (!$p.WaitForExit($Timeout * 1000)) { throw "$Label timed out." }
        if ($p.ExitCode -ne $Expected) {
            Get-Content $stdout,$stderr -Tail 80 -ErrorAction SilentlyContinue
            $result = Join-Path $out 'flyleaf-smoke.txt'
            if (Test-Path $result) { Get-Content $result }
            throw "$Label exited $($p.ExitCode); expected $Expected."
        }
        Write-Host "$Label passed ($Expected)"
    } finally { if (!$p.HasExited) { Stop-Process -Id $p.Id -Force; $p.WaitForExit() } }
}

try {
    & dotnet build $project -c Release -o $hostDir -p:EvaluateX64=true -p:EvaluateFlyleaf=true
    if ($LASTEXITCODE) { throw 'Flyleaf SDK build failed.' }
    $native = New-Item -ItemType Directory -Force (Join-Path $hostDir 'ffmpeg/playback-flyleaf-x64')
    $encoder = New-Item -ItemType Directory -Force (Join-Path $hostDir 'ffmpeg/encoder')
    Copy-Item (Join-Path $legacy 'ffmpeg/encoder/ffmpeg.exe'),(Join-Path $legacy 'ffmpeg/encoder/ffprobe.exe') $encoder.FullName
    Run-Flyleaf @('--check-evaluation-host') 0 'x64-host'
    Run-Flyleaf @('--check-ffmpeg') 2 'missing-flyleaf-runtime'

    # Only the native libraries are used. Do not execute or repackage the
    # upstream player, its plugins, or unrelated binaries.
    $archive = Join-Path $scratch 'upstream.7z'
    Invoke-WebRequest 'https://github.com/SuRGeoNix/Flyleaf/releases/download/v3.11.3/Flyleaf_v3.11.3.7z' -OutFile $archive -MaximumRetryCount 3
    $expectedHash = '1280cb89c6c5bc6d7d776152274167651c92a0b83fc1507e7106c6cdee3b1d18'
    if ((Get-FileHash $archive -Algorithm SHA256).Hash -ine $expectedHash) { throw 'Unexpected upstream Flyleaf archive checksum.' }
    $unpacked = Join-Path $scratch 'upstream'
    & 7z x $archive "-o$unpacked" 'FFmpeg/*.dll' -y | Out-Null
    if ($LASTEXITCODE) { throw 'Failed to extract upstream native FFmpeg libraries.' }
    Copy-Item (Join-Path $unpacked 'FFmpeg/*.dll') $native.FullName
    $guardFile = Join-Path $native 'avcodec-63.dll'
    Rename-Item $guardFile 'real-avcodec.dll'
    Copy-Item (Join-Path $legacy 'ffmpeg/playback/avcodec-58.dll') $guardFile
    Run-Flyleaf @('--check-ffmpeg') 2 'reject-x86-even-with-x64-filename'
    Remove-Item $guardFile
    Rename-Item (Join-Path $native 'real-avcodec.dll') 'avcodec-63.dll'
    Run-Flyleaf @('--check-ffmpeg') 0 'accepted-flyleaf-ffmpeg9'
    Get-ChildItem $native -File | Get-FileHash -Algorithm SHA256 |
        ForEach-Object { "$($_.Hash.ToLowerInvariant())  $([IO.Path]::GetFileName($_.Path))" } |
        Set-Content (Join-Path $out 'native-sha256.txt')

    $frames = Join-Path $scratch 'frames'
    New-Item $frames -ItemType Directory | Out-Null
    @'
from pathlib import Path
import sys
folder = Path(sys.argv[1])
colors = [(225,20,20),(20,225,20),(20,20,225),(225,225,20)]
for i in range(24):
    (folder / f"{i:02}.ppm").write_bytes(b"P6\n320 240\n255\n"+bytes(colors[i % 4])*(320*240))
'@ | python - $frames
    if ($LASTEXITCODE) { throw 'Could not generate independent color-frame samples.' }
    $source = Join-Path $scratch 'Flyleaf colored frames.mp4'
    & (Join-Path $encoder 'ffmpeg.exe') -hide_banner -loglevel error -y -framerate 4 -i (Join-Path $frames '%02d.ppm') `
        -c:v libx264 -pix_fmt yuv420p -g 8 -bf 0 -threads 2 $source
    if ($LASTEXITCODE) { throw 'Failed to encode the frame identity fixture.' }

    Run-Flyleaf @('--smoke-flyleaf', ('"{0}"' -f $source), ('"{0}"' -f $out)) 0 'playback-editor' 100
    $result = Join-Path $out 'flyleaf-smoke.txt'
    if (!(Test-Path $result) -or (Get-Content $result -Raw) -notmatch '^PASS:') { throw 'The experimental editor did not report completed playback assertions.' }
    Get-Content $result
} finally {
    Remove-Item $scratch -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item Env:JVT_FLYLEAF_SOFTWARE_TEST -ErrorAction SilentlyContinue
}
