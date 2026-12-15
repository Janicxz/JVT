# Build an NSIS installer from the exact published Windows x64 portable payload.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $PublishDir,
    [Parameter(Mandatory)][string] $OutputFile,
    [Parameter(Mandatory)][string] $Version,
    [Parameter(Mandatory)][string] $MakeNsisPath
)

$ErrorActionPreference = 'Stop'
if ($Version -cnotmatch '^(0|[1-9]\d{0,4})\.(0|[1-9]\d{0,4})\.(0|[1-9]\d{0,4})$' -or
    @($Version.Split('.') | Where-Object { [int]$_ -gt 65535 }).Count) {
    throw 'Version must be three stable numeric components (each 0–65535), without v.'
}
$root = (Get-Item -LiteralPath $PublishDir).FullName
$output = [System.IO.Path]::GetFullPath($OutputFile)
$nsis = (Get-Item -LiteralPath $MakeNsisPath).FullName
if ([IO.Path]::GetExtension($output) -ine '.exe') { throw 'OutputFile must name an EXE.' }
$relativeOutput = [IO.Path]::GetRelativePath($root, $output)
if (!([IO.Path]::IsPathRooted($relativeOutput)) -and $relativeOutput -notmatch '^\.\.(?:[\\/]|$)') {
    throw 'OutputFile must be outside the input publish directory.'
}

function Assert-PlainPath($item) {
    if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw 'Publish payload contains a symbolic link or junction.'
    }
}
Assert-PlainPath (Get-Item -LiteralPath $root)
foreach ($name in @('JVTWpf.exe','JVTWpf.dll','JVT-BUILD.txt','JVT.portable','hostfxr.dll','coreclr.dll','FlyleafLib.dll','LICENSE','LICENSING.md','JVT-SOURCE.txt','THIRD-PARTY-NOTICES.md')) {
    if (!(Test-Path -LiteralPath (Join-Path $root $name) -PathType Leaf)) { throw "Missing publish file: $name" }
}
$marker = (Get-Content -LiteralPath (Join-Path $root 'JVT-BUILD.txt') -Raw).Trim()
if ($marker -cnotmatch '^[a-f0-9]{40}$') { throw 'JVT-BUILD.txt must contain the tested source commit SHA.' }
$pe = [IO.File]::ReadAllBytes((Join-Path $root 'JVTWpf.exe'))
if ($pe.Length -lt 64 -or [BitConverter]::ToUInt16($pe,0) -ne 0x5a4d) { throw 'The input JVT executable is not a PE file.' }
$peOffset = [BitConverter]::ToInt32($pe,60)
if ($peOffset -lt 0 -or $peOffset -gt $pe.Length - 6 -or
    [BitConverter]::ToUInt32($pe,$peOffset) -ne 0x00004550 -or
    [BitConverter]::ToUInt16($pe,$peOffset+4) -ne 0x8664) { throw 'The input JVT executable is not Windows x64.' }

# Do not follow junctions before validating them. Reject unexpected packaging data rather
# than making it uninstall-owned. Only the known FFmpeg setup text is allowed there.
$files = [System.Collections.Generic.List[string]]::new()
$pending = [System.Collections.Generic.Stack[string]]::new()
$pending.Push($root)
while ($pending.Count) {
    foreach ($item in Get-ChildItem -LiteralPath ($pending.Pop()) -Force) {
        Assert-PlainPath $item
        $rel = [IO.Path]::GetRelativePath($root, $item.FullName).Replace('/', '\')
        if ($rel -imatch '^(installer|settings|videos)(?:\\|$)') {
            if ($rel -imatch '^installer(?:\\|$)') { continue } # Older workflow's copied packaging sources.
            throw "User data must not be in the installer input: $rel"
        }
        if ($rel -split '\\' | Where-Object { $_ -cnotmatch '^[A-Za-z0-9_.-][A-Za-z0-9_. -]*$' -or $_ -match '[. ]$' -or $_ -imatch '^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)' }) {
            throw "Unsafe publish path: $rel"
        }
        if ($item.PSIsContainer) {
            $pending.Push($item.FullName)
            continue
        }
        if ($rel -ieq 'JVT.portable') { continue }
        if ($rel -imatch '\.(mp4|mkv|mov|avi|m4v|webm|ts|mp3|wav|flac|jvt)$') {
            throw "Recordings, projects and exports are not installer inputs: $rel"
        }
        if ($rel -imatch '^ffmpeg\\' -and $rel -inotmatch '^ffmpeg\\(?:encoder|playback-flyleaf-x64)\\SETUP\.txt$') {
            throw "Only FFmpeg setup text may be packaged; unexpected file: $rel"
        }
        if ($rel -imatch '(?:^|\\)(?:Uninstall\.exe|JVT\.install|ffme\.win\.dll|ffmpeg\.exe|ffprobe\.exe|(?:avcodec|avdevice|avfilter|avformat|avutil|swresample|swscale|postproc)-[0-9]+\.dll)$') {
            throw "Reserved or unsupported installer file: $rel"
        }
        $files.Add($rel)
    }
}
$files.Sort([StringComparer]::OrdinalIgnoreCase)
foreach ($name in @('ffmpeg\encoder\SETUP.txt','ffmpeg\playback-flyleaf-x64\SETUP.txt')) {
    if (!$files.Exists([System.Predicate[string]] { param($entry) $entry -ieq $name })) {
        throw "Missing setup guidance: $name"
    }
}

$previous = [Environment]::GetEnvironmentVariable('SOURCE_DATE_EPOCH')
$staging = Join-Path ([IO.Path]::GetTempPath()) ('jvt-nsis-' + [Guid]::NewGuid().ToString('N'))
try {
    New-Item -ItemType Directory -Path $staging | Out-Null
    $payload = Join-Path $staging 'payload'
    New-Item -ItemType Directory -Path $payload | Out-Null
    $extract = @()
    $inspect = @()
    $remove = @()
    $dirs = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($file in $files) {
        $segments = $file.Split('\')
        $target = [IO.Path]::Combine($payload, ($file.Replace('\',[IO.Path]::DirectorySeparatorChar)))
        $source = [IO.Path]::Combine($root, ($file.Replace('\',[IO.Path]::DirectorySeparatorChar)))
        [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target)) | Out-Null
        # NSIS preserves file times; use a fixed timestamp for stable packaging.
        [IO.File]::Copy($source, $target, $false)
        [IO.File]::SetLastWriteTimeUtc($target, [DateTime]::new(2000,1,1,0,0,0,[DateTimeKind]::Utc))
        $parent = ''
        foreach ($segment in $segments | Select-Object -First ($segments.Length-1)) {
            $parent = if ($parent) { $parent+'\'+$segment } else { $segment }
            [void]$dirs.Add($parent)
        }
        $destination = if ($parent) { '$INSTDIR\' + $parent } else { '$INSTDIR' }
        $installFile = '$INSTDIR\' + $file
        # File uses makensis's host filesystem matcher at compile time. Windows
        # makensis needs backslash separators; POSIX makensis needs forward slashes.
        $extracted = [IO.Path]::GetRelativePath($staging, $target)
        $extract += ('  SetOutPath "' + $destination + '"')
        $extract += '  IfErrors jvt_install_io'
        $extract += ('  !insertmacro JvtDeleteIfPresent "' + $installFile + '" jvt_install_io')
        $extract += ('  File "/oname=' + $segments[-1] + '" "' + $extracted + '"')
        $extract += '  IfErrors jvt_install_io'
        $inspect += ('  StrCpy $TargetPath "' + $installFile + '"')
        $inspect += '  Call ${PREFIX}JvtProbeFile'
        $remove += ('  !insertmacro JvtDeleteIfPresent "' + $installFile + '" jvt_uninstall_io')
    }
    foreach ($directory in $dirs | Sort-Object { $_.Length } -Descending) {
        $remove += ('  RMDir "$INSTDIR\' + $directory + '"')
    }
    $maxLength = ($files | Measure-Object -Property Length -Maximum).Maximum
    @(
        ('!define JVT_MAX_PAYLOAD_PATH ' + [Math]::Max(20, $maxLength))
        '!macro JvtInspectPayload PREFIX'
        $inspect
        '!macroend'
        '!macro JvtInstallPayload'
        $extract
        '!macroend'
        '!macro JvtUninstallPayload'
        $remove
        '!macroend'
    ) | Set-Content -LiteralPath (Join-Path $staging 'payload.nsh') -Encoding ascii
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'JVT.nsi') -Destination $staging
    $repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
    Copy-Item -LiteralPath (Join-Path $repo 'JVTWpf/Assets/JVT.ico') -Destination (Join-Path $staging 'JVT.ico')
    $env:SOURCE_DATE_EPOCH = '946684800'
    Push-Location $staging
    try {
        # The Windows executable uses '/', POSIX makensis uses '-'.
        $flag = if ($IsWindows) { '/' } else { '-' }
        & $nsis "${flag}V3" "${flag}DJVT_VERSION=$Version" (Join-Path $staging 'JVT.nsi')
        if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath 'JVT-Windows-Setup.exe' -PathType Leaf)) {
            throw 'NSIS did not produce the installer.'
        }
    }
    finally { Pop-Location }
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($output)) | Out-Null
    [IO.File]::Copy((Join-Path $staging 'JVT-Windows-Setup.exe'), $output, $true)
    Get-Item -LiteralPath $output
}
finally {
    [Environment]::SetEnvironmentVariable('SOURCE_DATE_EPOCH',$previous)
    if (Test-Path -LiteralPath $staging) { Remove-Item -LiteralPath $staging -Recurse -Force }
}
