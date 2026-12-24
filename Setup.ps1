[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$GameDir,
    [switch]$Uninstall
)
$ErrorActionPreference = 'Stop'
$game = (Resolve-Path -LiteralPath $GameDir).Path
if (!(Test-Path -LiteralPath (Join-Path $game 'MaydayAirways.exe') -PathType Leaf)) { throw 'Invalid game folder. Use -GameDir.' }
if (Get-Process -Name MaydayAirways -ErrorAction SilentlyContinue) { throw 'Close Mayday Airways first.' }
if (Get-Process -Name 'ExtendedCrew.Updater','ExtendedCrew.UpdateWorker' -ErrorAction SilentlyContinue) { throw 'Wait for the updater to finish first.' }
$payload = Join-Path $PSScriptRoot 'payload'
$plugin = 'MaydayMods\ExtendedCrew.dll'
$files = @($plugin,'ExtendedCrew.Updater.exe','.doorstop_version','doorstop_config.ini','MaydayModLoader.dll','winhttp.dll')
$mods = Join-Path $game 'MaydayMods'
if ((Test-Path -LiteralPath $mods) -and ((Get-Item -LiteralPath $mods -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
    throw 'Linked mod directory. No changes made.'
}
function Get-CrewHash([string]$path) {
    (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
}
foreach ($file in $files) {
    if (!(Test-Path -LiteralPath (Join-Path $payload $file) -PathType Leaf)) { throw "Incomplete package: $file" }
}
if ($Uninstall) {
    if (!(Test-Path -LiteralPath (Join-Path $game $plugin))) { throw 'ExtendedCrew.dll not installed.' }
    $other = @(Get-ChildItem -LiteralPath $mods -File -Filter '*.dll' -Force | Where-Object Name -ne 'ExtendedCrew.dll')
    if ($other.Count -gt 0) { $files = @($plugin,'ExtendedCrew.Updater.exe'); Write-Host 'Other plugins found. Keeping shared loader.' }
    foreach ($file in $files) {
        $target = Join-Path $game $file
        if ((Get-CrewHash $target) -ne (Get-CrewHash (Join-Path $payload $file))) {
            throw "Modified file detected. Uninstall cancelled: $file"
        }
    }
    $backup = Join-Path $game ('ExtendedCrew-disabled-' + [guid]::NewGuid().ToString('N'))
    [void][IO.Directory]::CreateDirectory($backup)
    foreach ($file in $files) {
        $target = Join-Path $game $file
        Move-Item -LiteralPath $target -Destination $backup
    }
    Write-Host "Removed from loading paths. Backup: $backup"
    return
}
$managed = Join-Path $game 'MaydayAirways_Data\Managed\Assembly-CSharp.dll'
$release = ([xml](Get-Content -LiteralPath (Join-Path $PSScriptRoot 'Release.props') -Raw -Encoding UTF8)).Project.PropertyGroup
if ((Get-CrewHash $managed) -ne $release.GameAssemblySha256) {
    throw "Unsupported Steam build. Expected Mayday Airways $($release.SupportedGameVersion) build $($release.SteamBuild). Nothing installed."
}
foreach ($file in ($files + @('BepInEx','MelonLoader','version.dll','winmm.dll','dinput8.dll','dxgi.dll'))) {
    if (Test-Path -LiteralPath (Join-Path $game $file)) { throw "Existing file or loader detected: $file. Nothing installed." }
}
if ((Test-Path -LiteralPath $mods) -and (Get-ChildItem -LiteralPath $mods -File -Filter '*.dll' -Force)) {
    throw 'Existing plugins found. Nothing installed.'
}
if (!(Test-Path -LiteralPath $mods)) { [void][IO.Directory]::CreateDirectory($mods) }
foreach ($file in $files) {
    $target = Join-Path $game $file
    $source = Join-Path $payload $file
    [IO.File]::Copy($source,$target,$false)
    if ((Get-CrewHash $target) -ne (Get-CrewHash $source)) { throw "Copy failed: $file" }
}
Write-Host 'Extended Crew installed. Start Mayday Airways through Steam.'
