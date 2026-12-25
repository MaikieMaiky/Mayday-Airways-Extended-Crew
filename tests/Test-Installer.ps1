#requires -Version 7.0
param([Parameter(Mandatory)][string]$GameDir)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
$v=([xml](Get-Content "$root/Release.props" -Raw -Encoding utf8)).Project.PropertyGroup.Version
$dir=Join-Path $root ('dist/installer-'+[guid]::NewGuid().ToString('N'))
Expand-Archive -LiteralPath "$root/dist/local/ExtendedCrew-$v-win-x64.zip" -DestinationPath "$dir/package"
$assembly=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes("$root/dist/local/ExtendedCrew-Setup-v$v.exe"))
$type=$assembly.GetType('ExtendedCrew.Setup.Package',$true)
foreach ($name in 'LICENSE','NOTICE.md','LICENSE-UnityDoorstop.txt','UnityDoorstop-4.5.0-source.zip') {
    $stream=$assembly.GetManifestResourceStream($name)
    if (!$stream) { throw "Missing embedded $name" }
    try {
        if ((Get-FileHash -InputStream $stream).Hash -ne (Get-FileHash -LiteralPath "$dir/package/$name").Hash) { throw "Wrong embedded $name" }
    } finally { $stream.Dispose() }
}
Write-Host 'PASS standalone installer includes licenses, notices and loader source'
$flags=[Reflection.BindingFlags]'Static,NonPublic'
function Invoke-CrewInstaller([string]$method,[object[]]$values) {
    $type.GetMethod($method,$flags).Invoke($null,$values)
}
function Assert-CrewReject([bool]$remove,[string]$pattern) {
    try { Invoke-CrewInstaller 'Apply' @($fixture,$remove) }
    catch { if ($_.Exception.ToString() -notmatch $pattern) {throw}; Write-Host "PASS rejected $pattern";return }
    throw "Expected refusal for $pattern"
}
$fixture="$dir/Library [1]/steamapps/common/Mayday Airways"
$managed='MaydayAirways_Data/Managed/Assembly-CSharp.dll'
[void][IO.Directory]::CreateDirectory("$dir/steam/steamapps")
[void][IO.Directory]::CreateDirectory("$fixture/MaydayAirways_Data/Managed")
Set-Content -LiteralPath "$fixture/MaydayAirways.exe" -Value 'dummy'
$escaped=[IO.Path]::GetFullPath("$dir/Library [1]").Replace('\','\\')
Set-Content "$dir/steam/steamapps/libraryfolders.vdf" ('"path" "'+$escaped+'"')
if ((Invoke-CrewInstaller 'Detect' @("$dir/steam")) -ne [IO.Path]::GetFullPath($fixture)){throw 'library lookup'}
Write-Host 'PASS second Steam library'
Assert-CrewReject $false 'Build'
[IO.File]::Copy("$GameDir/$managed","$fixture/$managed")
Set-Content -LiteralPath "$fixture/ExtendedCrew.cfg" -Value 'maxPlayers=6'
Set-Content -LiteralPath "$fixture/version.dll" -Value 'other'
Assert-CrewReject $false 'version.dll'
Rename-Item -LiteralPath "$fixture/version.dll" -NewName 'other.txt'
Invoke-CrewInstaller 'Apply' @($fixture,$false)
function Test-CrewInstalled {
    foreach ($f in Get-ChildItem "$dir/package/payload" -Recurse -File -Force) {
        $relative=[IO.Path]::GetRelativePath("$dir/package/payload",$f.FullName)
        if ((Get-FileHash -LiteralPath "$fixture/$relative").Hash -ne (Get-FileHash -LiteralPath $f.FullName).Hash){throw "Wrong file $relative"}
    }
}
Test-CrewInstalled
$maint=$assembly.GetType('ExtendedCrew.Maintenance',$true)
$key=$maint.GetMethod('Key',$flags).Invoke($null,@($fixture))
$entry=[Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($key)
try {
    if ($entry.GetValue('DisplayVersion') -ne $v -or $entry.GetValue('UninstallString') -ne ('"'+[IO.Path]::GetFullPath("$fixture/ExtendedCrew.Uninstall.exe")+'"')){throw 'registration'}
} finally { $entry.Dispose() }
if ((Get-FileHash -LiteralPath "$fixture/ExtendedCrew.Uninstall.exe").Hash -ne (Get-FileHash -LiteralPath "$fixture/ExtendedCrew.Updater.exe").Hash){throw 'standalone uninstaller'}
Write-Host 'PASS HKCU version, quoted uninstall command and standalone uninstaller'
Write-Host 'PASS embedded files match ZIP payload'
Assert-CrewReject $false 'ExtendedCrew.dll'
$lock=[IO.File]::Open("$fixture/winhttp.dll",'Open','Read','Read')
try {Assert-CrewReject $true 'IOException'} finally {$lock.Dispose()}
Test-CrewInstalled
Write-Host 'PASS uninstall rollback'
Add-Content -LiteralPath "$fixture/doorstop_config.ini" -Value 'edited'
Assert-CrewReject $true 'doorstop_config.ini'
[IO.File]::Copy("$dir/package/payload/doorstop_config.ini","$fixture/doorstop_config.ini",$true)
Invoke-CrewInstaller 'Apply' @($fixture,$true)
if (Test-Path -LiteralPath "$fixture/winhttp.dll"){throw 'uninstall'}
Invoke-CrewInstaller 'Apply' @($fixture,$false)
Set-Content -LiteralPath "$fixture/MaydayMods/other.dll" -Value 'other'
Invoke-CrewInstaller 'Apply' @($fixture,$true)
if (!(Test-Path -LiteralPath "$fixture/winhttp.dll") -or (Test-Path -LiteralPath "$fixture/MaydayMods/ExtendedCrew.dll") -or
    (Get-Content -LiteralPath "$fixture/MaydayMods/other.dll") -ne 'other' -or (Get-Content -LiteralPath "$fixture/ExtendedCrew.cfg") -ne 'maxPlayers=6'){throw 'unexpected cleanup'}
Write-Host 'PASS retained settings, other mod and shared loader'
if ([Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($key) -or (Test-Path -LiteralPath "$fixture/ExtendedCrew.Uninstall.exe")){throw 'stale uninstall entry'}
Write-Host 'PASS unregistered after removal'
Write-Host "Fixture: $dir"
