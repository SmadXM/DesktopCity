[CmdletBinding()]
param([string]$WixPath)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# Build artifacts only: this script never invokes an MSI, modifies the shell,
# installs tools, writes user settings, or uses an existing publish directory.
$repo = Split-Path -Parent $PSScriptRoot
$csproj = Join-Path $repo 'src\DesktopCity\DesktopCity.csproj'
[xml]$project = Get-Content -LiteralPath $csproj -Raw
$version = [string]$project.Project.PropertyGroup.Version
if ($version -notmatch '^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$') {
    throw 'MSI requires a three-part numeric version in DesktopCity.csproj.'
}
$v = [Version]::Parse($version)
if ($v.Major -gt 255 -or $v.Minor -gt 255 -or $v.Build -gt 65535) {
    throw 'Version exceeds Windows Installer ProductVersion limits.'
}

if ([string]::IsNullOrWhiteSpace($WixPath)) {
    $portable = Join-Path $repo 'Work\ReleaseToolchain\wix\wix.exe'
    if (Test-Path -LiteralPath $portable -PathType Leaf) { $WixPath = $portable }
    else { $WixPath = (Get-Command wix -CommandType Application -ErrorAction Stop).Source }
}
if (Test-Path -LiteralPath $WixPath -PathType Container) {
    $WixPath = Join-Path $WixPath 'wix.exe'
}
$WixPath = (Resolve-Path -LiteralPath $WixPath).Path
$wixVersion = (& $WixPath --version | Out-String).Trim()
if ($LASTEXITCODE -ne 0 -or $wixVersion -notmatch '^4\.0\.6\b') {
    throw "WiX 4.0.6 required; detected '$wixVersion'."
}
$dotnet = (Get-Command dotnet -CommandType Application -ErrorAction Stop).Source

# Every attempt uses a new private workspace. Never erase a previous release.
$runId = 'build-' + [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssZ') + '-' + [Guid]::NewGuid().ToString('N').Substring(0,8)
$work = Join-Path (Join-Path $repo ('Work\ReleasePackaging\' + $version)) $runId
$publish = Join-Path $work 'publish'
New-Item -ItemType Directory -Path $publish -ErrorAction Stop | Out-Null
& $dotnet publish $csproj -c Release -r win-x64 --self-contained true -o $publish '-p:DebugType=None' '-p:DebugSymbols=false' '-p:PublishSingleFile=false'
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }

# Carry the original redistribution notices from the exact published runtime packs.
# The deps manifest identifies the runtime pack versions; project.assets.json gives
# the NuGet package folders restored for this project. Missing notices fail the build.
$deps = Get-Content -LiteralPath (Join-Path $publish 'DesktopCity.deps.json') -Raw | ConvertFrom-Json
$assets = Get-Content -LiteralPath (Join-Path (Split-Path -Parent $csproj) 'obj\project.assets.json') -Raw | ConvertFrom-Json
$packageFolders = @($assets.packageFolders.PSObject.Properties.Name)
$runtimeLibraries = @($deps.libraries.PSObject.Properties.Name)
$licenseDir = Join-Path $publish 'licenses'
New-Item -ItemType Directory -Path $licenseDir -ErrorAction Stop | Out-Null
function Copy-RuntimeNotices([string]$packId,[string]$prefix,[hashtable]$requiredFiles) {
    $escapedPack = [regex]::Escape($packId)
    $matching = @($runtimeLibraries | Where-Object { $_ -match "^runtimepack\.$escapedPack/" })
    if ($matching.Count -ne 1) { throw "Cannot identify one published runtime pack: $packId" }
    $packVersion = $matching[0].Substring($matching[0].IndexOf('/') + 1)
    if ($packVersion -notmatch '^[0-9]+\.[0-9]+\.[0-9]+(?:[-+][A-Za-z0-9.-]+)?$') {
        throw "Unexpected runtime pack version: $packId/$packVersion"
    }
    $packageDir = $null
    foreach ($folder in $packageFolders) {
        $candidate = Join-Path (Join-Path $folder $packId.ToLowerInvariant()) $packVersion.ToLowerInvariant()
        if (Test-Path -LiteralPath $candidate -PathType Container) {
            $packageDir = $candidate
            break
        }
    }
    if ($null -eq $packageDir) { throw "Exact restored runtime pack not found: $packId/$packVersion" }
    foreach ($sourceName in $requiredFiles.Keys) {
        $source = Join-Path $packageDir $sourceName
        if (-not (Test-Path -LiteralPath $source -PathType Leaf)) { throw "Required runtime notice missing: $packId/$packVersion/$sourceName" }
        $dest = Join-Path $licenseDir ($prefix + '-' + $requiredFiles[$sourceName])
        if (Test-Path -LiteralPath $dest) { throw "Unexpected existing license destination: $dest" }
        Copy-Item -LiteralPath $source -Destination $dest -ErrorAction Stop
    }
    # Some WindowsDesktop releases may also carry a separate notices file.
    if (-not $requiredFiles.ContainsKey('THIRD-PARTY-NOTICES.TXT')) {
        $optional = Join-Path $packageDir 'THIRD-PARTY-NOTICES.TXT'
        if (Test-Path -LiteralPath $optional -PathType Leaf) {
            Copy-Item -LiteralPath $optional -Destination (Join-Path $licenseDir ($prefix + '-THIRD-PARTY-NOTICES.txt')) -ErrorAction Stop
        }
    }
    Write-Host "Included runtime notices: $packId/$packVersion"
}
Copy-RuntimeNotices 'Microsoft.NETCore.App.Runtime.win-x64' 'Microsoft.NETCore.App' @{
    'LICENSE.TXT'='LICENSE.txt'; 'THIRD-PARTY-NOTICES.TXT'='THIRD-PARTY-NOTICES.txt'
}
Copy-RuntimeNotices 'Microsoft.WindowsDesktop.App.Runtime.win-x64' 'Microsoft.WindowsDesktop.App' @{
    'LICENSE'='LICENSE.txt'
}

# Only the fresh compiler output; never enumerate or harvest LocalAppData/user saves.
# Reject reparse points, filter debug symbols, and require the embedded runtime.
$publishFull = [IO.Path]::GetFullPath($publish).TrimEnd('\') + '\'
$allEntries = @(Get-ChildItem -LiteralPath $publish -Recurse -Force)
if (@($allEntries | Where-Object { ($_.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0 }).Count -ne 0) {
    throw 'Reparse points are not permitted in publish output.'
}
$files = @($allEntries | Where-Object { -not $_.PSIsContainer -and $_.Extension -notin @('.pdb','.wixpdb') } | Sort-Object FullName)
foreach ($required in @('DesktopCity.exe','DesktopCity.dll','DesktopCity.deps.json','DesktopCity.runtimeconfig.json','hostfxr.dll','hostpolicy.dll','coreclr.dll','WallpaperTemplate\index.html','WallpaperTemplate\city.js')) {
    if (-not (Test-Path -LiteralPath (Join-Path $publish $required) -PathType Leaf)) {
        throw "Self-contained payload missing $required"
    }
}

# Stable across release versions and developer checkout roots; case normalized for Windows.
# Changing the installation location or identity requires a new component identity.
$upgrade = '6F9B8439-352B-4B17-9DA7-8549D6B0E8A6'
function Get-IdentityHash([string]$kind, [string]$relative) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $text = "DesktopCity|$upgrade|$kind|" + $relative.Replace('/','\').ToLowerInvariant()
        $bytes = $sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($text))
        return ([BitConverter]::ToString($bytes)).Replace('-','').ToLowerInvariant()
    }
    finally { $sha.Dispose() }
}
function Get-StableGuid([string]$kind,[string]$relative) {
    $hex = (Get-IdentityHash $kind $relative).Substring(0,32)
    # SHA-256 derived UUIDv8 (custom, deterministic), RFC 4122 variant.
    $hex = $hex.Substring(0,12) + '8' + $hex.Substring(13,3) + 'a' + $hex.Substring(17)
    return [Guid]::ParseExact($hex,'N').ToString('B').ToUpperInvariant()
}

# XmlDocument escapes names and full source paths without handwritten XML substitution.
$ns = 'http://wixtoolset.org/schemas/v4/wxs'
$doc = New-Object System.Xml.XmlDocument
function Add-Node($parent,[string]$name,[hashtable]$attributes) {
    $node = $doc.CreateElement($name,$ns)
    foreach ($key in @($attributes.Keys | Sort-Object)) {
        $node.SetAttribute([string]$key,[string]$attributes[$key])
    }
    [void]$parent.AppendChild($node)
    return ,$node
}
$wix = Add-Node $doc 'Wix' @{}
$package = Add-Node $wix 'Package' @{
    Name='Desktop City'; Manufacturer='SmadXM'; Version=$version; Scope='perUser';
    UpgradeCode="{$upgrade}"; ProductCode=(Get-StableGuid 'product' $version); InstallerVersion='500'
}
[void](Add-Node $package 'MajorUpgrade' @{
    DowngradeErrorMessage='A newer version of Desktop City is already installed.'
    Schedule='afterInstallInitialize'
})
[void](Add-Node $package 'MediaTemplate' @{EmbedCab='yes'})
$iconPath = Join-Path (Split-Path -Parent $csproj) 'Assets\DesktopCity.ico'
if (-not (Test-Path -LiteralPath $iconPath -PathType Leaf)) { throw 'Application icon missing.' }
# The Icon table contains the shared icon for Installed Apps and the Start menu.
[void](Add-Node $package 'Icon' @{Id='DesktopCityIcon.exe';SourceFile=$iconPath})
[void](Add-Node $package 'Property' @{Id='ARPPRODUCTICON';Value='DesktopCityIcon.exe'})
$local = Add-Node $package 'StandardDirectory' @{Id='LocalAppDataFolder'}
$programs = Add-Node $local 'Directory' @{Id='DesktopCityPrograms';Name='Programs'}
$install = Add-Node $programs 'Directory' @{Id='INSTALLFOLDER';Name='Desktop City'}
[void](Add-Node $package 'StandardDirectory' @{Id='ProgramMenuFolder'})
$feature = Add-Node $package 'Feature' @{Id='MainFeature';Title='Desktop City';Level='1'}
$directories = @{' '= $install}
$directories[''] = $install
$cleanup = @{}
$seen = @{}
$manifest = New-Object 'System.Collections.Generic.List[object]'

function Get-DirectoryNode([string]$relativeDir) {
    if ($directories.ContainsKey($relativeDir)) { return ,$directories[$relativeDir] }
    $parent = Split-Path -Parent $relativeDir
    $leaf = Split-Path -Leaf $relativeDir
    $node = Add-Node (Get-DirectoryNode $parent) 'Directory' @{
        Id=('D_' + (Get-IdentityHash 'directory' $relativeDir).Substring(0,32));Name=$leaf
    }
    $directories[$relativeDir] = $node
    return ,$node
}
foreach ($file in $files) {
    if (-not $file.FullName.StartsWith($publishFull,[StringComparison]::OrdinalIgnoreCase)) { throw 'Payload escaped fresh publish root.' }
    $relative = $file.FullName.Substring($publishFull.Length)
    if ($seen.ContainsKey($relative)) { throw "Duplicate Windows target: $relative" }
    $seen[$relative] = $true
    # Compiler-generated app and runtime files only. Reject suspicious user/private artifacts.
    if ($file.Name -match '^(settings\.json|city\.json|.*\.recovery-.*|.*\.bak|\.env.*|.*\.user|.*\.pfx|.*\.pem|.*\.key|.*\.log)$') {
        throw "Unexpected private or generated file in publish output: $relative"
    }
    $relDir = Split-Path -Parent $relative
    $target = Get-DirectoryNode $relDir
    $suffix = (Get-IdentityHash 'file' $relative).Substring(0,32)
    $componentId = "C_$suffix"
    $fileId = "F_$suffix"
    $component = Add-Node $target 'Component' @{Id=$componentId;Guid=(Get-StableGuid 'component' $relative)}
    [void](Add-Node $component 'File' @{Id=$fileId;Source=$file.FullName;Name=$file.Name})
    # ICE38: per-user components use distinct HKCU installer markers, never app preferences.
    # MSI removes only its authored values; no RemoveRegistryKey or runtime writes.
    [void](Add-Node $component 'RegistryValue' @{
        Root='HKCU';Key='Software\DesktopCity\Installer';Name=$componentId
        Type='integer';Value='1';KeyPath='yes'
    })
    if ($relative -eq 'DesktopCity.exe') {
        [void](Add-Node $component 'Shortcut' @{
            Id='DesktopCityStartMenu';Directory='ProgramMenuFolder';Name='Desktop City'
            Description='Desktop City';Icon='DesktopCityIcon.exe';IconIndex='0';Target="[#$fileId]";WorkingDirectory='INSTALLFOLDER';Advertise='no'
        })
    }
    # Empty installed directories only. Shared LocalAppData\Programs is not removed.
    if (-not $cleanup.ContainsKey($relDir)) {
        [void](Add-Node $component 'RemoveFolder' @{
            Id=('R_' + (Get-IdentityHash 'directory' $relDir).Substring(0,32));On='uninstall'
        })
        $cleanup[$relDir] = $true
    }
    [void](Add-Node $feature 'ComponentRef' @{Id=$componentId})
    $manifest.Add([pscustomobject]@{
        Path=$relative;Bytes=$file.Length;SHA256=(Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
    })
}
$wxs = Join-Path $work 'DesktopCity.generated.wxs'
$writerSettings = New-Object System.Xml.XmlWriterSettings
$writerSettings.Indent = $true
$writerSettings.Encoding = New-Object Text.UTF8Encoding($false)
$writer = [Xml.XmlWriter]::Create($wxs,$writerSettings)
try { $doc.Save($writer) } finally { $writer.Dispose() }

$manifestPath = Join-Path $work 'payload-manifest.json'
$manifest.ToArray() | ConvertTo-Json -Depth 3 | Set-Content -LiteralPath $manifestPath -Encoding UTF8
$msi = Join-Path $work "DesktopCity-$version-win-x64.msi"
& $WixPath build -arch x64 -pdbtype none -intermediateFolder (Join-Path $work 'wix-intermediate') -o $msi $wxs
if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $msi -PathType Leaf)) { throw 'WiX MSI build failed.' }

Write-Host "MSI: $msi"
Write-Host "Payload manifest: $manifestPath"
Write-Host "Payload files: $($manifest.Count)"
Get-FileHash -LiteralPath $msi -Algorithm SHA256