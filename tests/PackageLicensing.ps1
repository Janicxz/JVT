# SPDX-License-Identifier: GPL-3.0-or-later
param(
    [Parameter(Mandatory)][string]$PublishDirectory,
    [Parameter(Mandatory)][string]$Commit
)
$ErrorActionPreference = 'Stop'
if ($Commit -cnotmatch '^[a-f0-9]{40}$') { throw 'Expected an exact Git commit.' }
$root = Split-Path $PSScriptRoot -Parent
$publish = (Resolve-Path -LiteralPath $PublishDirectory).Path
$deps = Get-Content -LiteralPath (Join-Path $publish 'JVTWpf.deps.json') -Raw | ConvertFrom-Json
$packages = @($deps.libraries.PSObject.Properties | Where-Object { $_.Value.type -eq 'package' } | ForEach-Object Name)
$expected = Get-Content -LiteralPath (Join-Path $root 'packaging/reviewed-windows-dependencies.txt')
$differences = Compare-Object ($expected | Sort-Object) ($packages | Sort-Object) -CaseSensitive
if ($differences) { throw "Unreviewed publish dependency graph: $($differences | Out-String)" }
$packs = @($deps.libraries.PSObject.Properties | Where-Object { $_.Value.type -eq 'runtimepack' } | ForEach-Object Name)
$reviewedPacks = @(
    'runtimepack.Microsoft.NETCore.App.Runtime.win-x64/10.0.15',
    'runtimepack.Microsoft.WindowsDesktop.App.Runtime.win-x64/10.0.15'
)
if (Compare-Object ($reviewedPacks | Sort-Object) ($packs | Sort-Object)) { throw "Unreviewed runtime packs: $packs" }

$assets = Get-Content -LiteralPath (Join-Path $root 'JVTWpf/obj/project.assets.json') -Raw | ConvertFrom-Json
$packageRoots = @($assets.packageFolders.PSObject.Properties.Name)
$licenseDirectory = New-Item -ItemType Directory -Force (Join-Path $publish 'licenses/runtime')
$dotnetRevision = '8e0f8ed2312954727f8919d7d1c2f78b483b4ee7'
# The pinned SDK can provide the app host from its installed packs. Its LICENSE and
# THIRD-PARTY-NOTICES are byte-identical to the matching Core runtime pack texts.
foreach ($name in @('microsoft.netcore.app.runtime.win-x64', 'microsoft.windowsdesktop.app.runtime.win-x64')) {
    $id = "$name/10.0.15"
    $dir = $packageRoots | ForEach-Object { Join-Path $_ $id } | Where-Object { Test-Path -LiteralPath $_ -PathType Container } | Select-Object -First 1
    if (!$dir) { throw "Could not locate exact runtime NuGet package $id." }
    [xml]$spec = Get-Content -LiteralPath (Join-Path $dir "$name.nuspec") -Raw
    if ($spec.package.metadata.repository.commit -cne $dotnetRevision) { throw "Unreviewed repository revision for $id." }
    $notices = @(Get-ChildItem -LiteralPath $dir -File | Where-Object { $_.Name -match '^(LICENSE|COPYING|NOTICE|THIRD-PARTY-NOTICES)([._-].*)?$' })
    if (!($notices.Name -match '^LICENSE(\..*)?$')) { throw "Missing runtime license: $id" }
    if ($name.StartsWith('microsoft.netcore.') -and !($notices.Name -match '^THIRD-PARTY-NOTICES(\..*)?$')) { throw "Missing Core runtime third-party notices: $id" }
    foreach ($notice in $notices) {
        Copy-Item -LiteralPath $notice.FullName -Destination (Join-Path $licenseDirectory.FullName "$name-10.0.15-$($notice.Name)")
    }
}

$required = @(
    'LICENSE','LICENSING.md','THIRD-PARTY-NOTICES.md','licenses/Flyleaf-LGPL-3.0.txt','licenses/GPL-3.0.txt',
    'licenses/Flyleaf-FFmpeg-ABI-MIT.txt','licenses/gong-wpf-dragdrop-2.0.6.txt','licenses/Vortice.Windows-MIT.txt',
    'licenses/Vortice.Mathematics-MIT.txt','licenses/SharpGen.Runtime-MIT.txt','licenses/NET-WPF-THIRD-PARTY-NOTICES.txt',
    'licenses/NET-WinForms-THIRD-PARTY-NOTICES.txt','licenses/NSIS-3.13.txt'
)
foreach ($file in $required) {
    $packed = Join-Path $publish $file
    if (!(Test-Path -LiteralPath $packed -PathType Leaf) -or (Get-Item -LiteralPath $packed).Length -eq 0) {
        throw "Missing or empty package notice: $file"
    }
}
if ((Get-FileHash -LiteralPath (Join-Path $publish 'LICENSE')).Hash -ne (Get-FileHash -LiteralPath (Join-Path $root 'LICENSE')).Hash) {
    throw 'Package license differs from the repository copy.'
}
$version = (Get-Content -LiteralPath (Join-Path $root 'packaging/installer/VERSION') -Raw).Trim()
if ($version -cnotmatch '^\d+\.\d+\.\d+$') { throw 'Expected a semantic installer version.' }
$sdk = (& dotnet --version).Trim()
if ($LASTEXITCODE -ne 0 -or $sdk -ne '10.0.404') { throw "Unexpected .NET SDK: $sdk" }
@"
JVT corresponding source
Commit: $Commit
Application license: GPL-3.0-or-later (see LICENSE and LICENSING.md)
Release source archive: https://github.com/Janicxz/JVT/releases/download/v$version/JVT-Source.zip
Exact JVT source tree: https://github.com/Janicxz/JVT/tree/$Commit
Tested SDK: $sdk
Runtime source: https://github.com/dotnet/dotnet/tree/$dotnetRevision
For FlyleafLib corresponding source and the remaining component notices, see THIRD-PARTY-NOTICES.md.
"@ | Set-Content -LiteralPath (Join-Path $publish 'JVT-SOURCE.txt') -Encoding ascii
