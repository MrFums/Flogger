# Builds Flogger for SPT 5.0 and 4.1, packs the release zips in dist\5.0 and dist\4.1 and copies each DLL into its SPT folder.
#   .\build.ps1                          (both; SPT folders from spt-path.txt for 5.0 and spt41-path.txt for 4.1)
#   .\build.ps1 -Spt 4.1                 (only that one)
#   .\build.ps1 -Spt 5.0 -SPTPath D:\SPT
#   .\build.ps1 -NoInstall               (build + zip only)
param(
    [ValidateSet('5.0', '4.1')] [string[]] $Spt = @('5.0', '4.1'),
    [string] $SPTPath,
    [switch] $NoInstall
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$project = Join-Path $root 'Flogger\Flogger.csproj'
if ($SPTPath -and $Spt.Count -ne 1) { throw '-SPTPath is one SPT folder, so say which version it is with -Spt 5.0 or -Spt 4.1.' }

# one version number for both SPT versions, in Flogger.csproj and in Plugin.cs
$version = ([regex]::Match((Get-Content $project -Raw), '<Version>([^<]+)</Version>')).Groups[1].Value
$pluginVersion = ([regex]::Match((Get-Content (Join-Path $root 'Flogger\Plugin.cs') -Raw), 'public const string Version = "([^"]+)"')).Groups[1].Value
if (-not $version -or $pluginVersion -ne $version) { throw "Version mismatch: Flogger.csproj '$version', Plugin.cs '$pluginVersion'." }

# where each SPT folder is, checked before anything is built
$folders = @{}
foreach ($v in $Spt) {
    $pathFile = Join-Path $root $(if ($v -eq '5.0') { 'spt-path.txt' } else { 'spt41-path.txt' })
    $folder = $SPTPath
    if (-not $folder -and (Test-Path $pathFile)) { $folder = (Get-Content $pathFile -TotalCount 1).Trim() }
    $needs = if ($v -eq '5.0') { 'BepInEx\interop\Assembly-CSharp.dll' } else { 'EscapeFromTarkov_Data\Managed\Assembly-CSharp.dll' }
    if (-not $folder -or -not (Test-Path (Join-Path $folder $needs))) {
        $hint = if ($v -eq '5.0') { ' Start the game once first, so BepInEx can make BepInEx\interop.' } else { '' }
        throw "Point the script at your SPT $v folder: -Spt $v -SPTPath D:\SPT, or put the path in $(Split-Path $pathFile -Leaf).$hint"
    }
    $folders[$v] = $folder
}

$userDotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
$dotnet = if (Test-Path $userDotnet) { $userDotnet } else { 'dotnet' }
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem

foreach ($v in $Spt) {
    & $dotnet build $project -c Release "-p:Spt=$v" "-p:SPTPath=$($folders[$v])" --nologo
    if ($LASTEXITCODE -ne 0) { throw "The build for SPT $v failed." }
    $dll = Join-Path $root "Flogger\bin\$v\Flogger.dll"

    $dist = Join-Path $root "dist\$v"
    $stage = Join-Path $dist "Flogger-$version$(if ($v -eq '5.0') { '-spt5' })"
    $plugins = Join-Path $stage 'BepInEx\plugins\Flogger'
    if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
    New-Item -ItemType Directory -Force $plugins | Out-Null
    Copy-Item $dll $plugins
    Copy-Item (Join-Path $root 'LICENSE') $plugins

    $zip = "$stage.zip"
    if (Test-Path $zip) { Remove-Item $zip }
    # forward slashes so every unzip tool sees folders
    $archive = [System.IO.Compression.ZipFile]::Open($zip, 'Create')
    try {
        Get-ChildItem $stage -Recurse -File | ForEach-Object {
            $entry = $_.FullName.Substring($stage.Length + 1).Replace('\', '/')
            [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $_.FullName, $entry) | Out-Null
        }
    }
    finally {
        $archive.Dispose()
    }
    Write-Host "Packed $zip"
    Write-Host "SHA-256 Flogger.dll for SPT ${v}: $((Get-FileHash $dll -Algorithm SHA256).Hash)"
}

if (-not $NoInstall) {
    foreach ($v in $Spt) {
        $dest = Join-Path $folders[$v] 'BepInEx\plugins\Flogger'
        New-Item -ItemType Directory -Force $dest | Out-Null
        Copy-Item (Join-Path $root "Flogger\bin\$v\Flogger.dll") $dest -Force
        Write-Host "Installed to $dest"
    }
}
