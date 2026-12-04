param(
    [string] $Package = 'package',
    [string] $Report = 'flyleaf-playback'
)
$ErrorActionPreference = 'Stop'
$out = [IO.Path]::GetFullPath($Report)
New-Item $out -ItemType Directory -Force | Out-Null
$scratch = Join-Path ([IO.Path]::GetTempPath()) ('JVT Flyleaf ' + [Guid]::NewGuid().ToString('N'))
$hostDir = (Resolve-Path $Package).Path
$encoder = Get-Item (Join-Path $hostDir 'ffmpeg/encoder')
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
    if (!(Test-Path $result) -or (Get-Content $result -Raw) -notmatch '^PASS:') { throw 'The packaged editor did not report completed playback assertions.' }
    Get-Content $result
} finally {
    Remove-Item $scratch -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item Env:JVT_FLYLEAF_SOFTWARE_TEST -ErrorAction SilentlyContinue
}
