param(
    [string] $SPTPath,
    [switch] $NoInstall
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$project = Join-Path $root 'Flogger\Flogger.csproj'

if (-not $SPTPath) {
    $pathFile = Join-Path $root 'spt-path.txt'
    if (-not (Test-Path $pathFile)) { throw "Pass -SPTPath or put your SPT folder in $pathFile." }
    $SPTPath = (Get-Content $pathFile -Raw).Trim()
}

if (-not (Test-Path (Join-Path $SPTPath 'BepInEx\core\BepInEx.Unity.IL2CPP.dll'))) {
    throw "$SPTPath doesn't look like an SPT 5.0 folder (no BepInEx\core\BepInEx.Unity.IL2CPP.dll)."
}
if (-not (Test-Path (Join-Path $SPTPath 'BepInEx\interop\Assembly-CSharp.dll'))) {
    throw "$SPTPath has no BepInEx\interop yet. Start the game once so BepInEx can make it."
}

$version = ([xml](Get-Content $project)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$pluginVersion = Select-String -Path (Join-Path $root 'Flogger\Plugin.cs') -Pattern 'Version = "(.+)"' | ForEach-Object { $_.Matches[0].Groups[1].Value }
if ($pluginVersion -ne $version) {
    throw "Version mismatch: Flogger.csproj $version, Plugin.cs $pluginVersion."
}

$userDotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
$dotnet = if (Test-Path $userDotnet) { $userDotnet } else { 'dotnet' }

& $dotnet build $project -c Release "-p:SPTPath=$SPTPath" --nologo
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }

$dll = Join-Path $root 'Flogger\bin\Release\Flogger.dll'

$dist = Join-Path $root 'dist'
$stage = Join-Path $dist "Flogger-$version"
$plugins = Join-Path $stage 'BepInEx\plugins\Flogger'
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force $plugins | Out-Null
Copy-Item $dll $plugins
Copy-Item (Join-Path $root 'LICENSE') $plugins

$zip = Join-Path $dist "Flogger-$version.zip"
if (Test-Path $zip) { Remove-Item $zip }
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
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
Write-Host "SHA-256 Flogger.dll: $((Get-FileHash $dll -Algorithm SHA256).Hash)"

if (-not $NoInstall) {
    $dest = Join-Path $SPTPath 'BepInEx\plugins\Flogger'
    New-Item -ItemType Directory -Force $dest | Out-Null
    Copy-Item $dll $dest -Force
    Write-Host "Installed to $dest"
}
