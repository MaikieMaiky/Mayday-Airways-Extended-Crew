#requires -Version 5.1
# Run in Windows PowerShell so the actual 0.2.0 helper uses its net48 dependencies.
param([Parameter(Mandatory)][string]$GameDir)
$ErrorActionPreference='Stop'
if ($PSVersionTable.PSEdition -ne 'Desktop') { throw 'Use Windows PowerShell.' }
$root=Split-Path $PSScriptRoot
$dir=Join-Path $root ('dist/migration-'+[guid]::NewGuid().ToString('N'))
$fixture=Join-Path $dir 'simulation'
$old="$root/dist/local/ExtendedCrew-0.2.0-win-x64.zip"
if ((Get-FileHash -LiteralPath $old).Hash -ne 'f19e84ce5bd4b259ff5be135bbfc0e03d7612f37c8f92b05d33ec7f235691f4e') {throw 'Requires archived 0.2.0 build'}
$info=([xml](Get-Content "$root/Release.props" -Raw -Encoding UTF8)).Project.PropertyGroup
$version=$info.Version
$name="ExtendedCrew-$version-win-x64.zip"
$zip="$root/dist/local/$name"
Expand-Archive -LiteralPath $old -DestinationPath "$dir/old"
Expand-Archive -LiteralPath $zip -DestinationPath "$dir/new"
[void][IO.Directory]::CreateDirectory("$fixture/MaydayAirways_Data/Managed")
Copy-Item -LiteralPath "$GameDir/MaydayAirways_Data/Managed/Assembly-CSharp.dll" -Destination "$fixture/MaydayAirways_Data/Managed"
Set-Content "$fixture/MaydayAirways.exe" 'test-only'
& "$dir/old/Setup.ps1" -GameDir $fixture
Set-Content "$fixture/ExtendedCrew.cfg" 'maxPlayers=7'
Set-Content "$fixture/MaydayMods/Other.dll" 'other'
$asm=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes("$fixture/ExtendedCrew.Updater.exe"))
$impl=$asm.GetType('ExtendedCrew.Update.Install',$true)
$manifest=[Activator]::CreateInstance($asm.GetType('ExtendedCrew.Update.Manifest',$true))
$manifest.game=[Activator]::CreateInstance($asm.GetType('ExtendedCrew.Update.Manifest+Game',$true))
$manifest.game.appId=5460910
$manifest.game.version=$info.SupportedGameVersion
$manifest.game.steamBuild=[int]$info.SteamBuild
$manifest.game.assemblySha256=$info.GameAssemblySha256.ToLowerInvariant()
$manifest.version=$version
$manifest.asset=[Activator]::CreateInstance($asm.GetType('ExtendedCrew.Update.Manifest+Asset',$true))
$manifest.asset.name=$name
$manifest.asset.sha256=(Get-FileHash $zip).Hash.ToLowerInvariant()
$manifest.asset.bytes=(Get-Item $zip).Length
$flags=[Reflection.BindingFlags]'Static,NonPublic'
$payload=$impl.GetMethod('Inspect',$flags).Invoke($null,@([IO.File]::ReadAllBytes($zip),$manifest.asset))
$impl.GetMethod('Apply',$flags).Invoke($null,@($fixture.psobject.BaseObject,$manifest.psobject.BaseObject,$payload.psobject.BaseObject,[Func[bool]]{$false}))
foreach ($path in 'MaydayMods/ExtendedCrew.dll','ExtendedCrew.Updater.exe','winhttp.dll','MaydayModLoader.dll','doorstop_config.ini','.doorstop_version') {
    if ((Get-FileHash "$fixture/$path").Hash -ne (Get-FileHash "$dir/new/payload/$path").Hash) {throw "Migration mismatch $path"}
}
if ((Get-Content "$fixture/ExtendedCrew.cfg") -ne 'maxPlayers=7' -or (Get-Content "$fixture/MaydayMods/Other.dll") -ne 'other') {throw 'Migration overwrote user files'}
Write-Host "PASS real 0.2.0 helper inspected and applied $version locally, config and other mod preserved"
$p=Start-Process -FilePath "$fixture/ExtendedCrew.Updater.exe" -ArgumentList '--register' -WorkingDirectory $fixture -WindowStyle Hidden -PassThru -Wait
if ($p.ExitCode -or (Get-FileHash "$fixture/ExtendedCrew.Uninstall.exe").Hash -ne (Get-FileHash "$fixture/ExtendedCrew.Updater.exe").Hash){throw 'First run migration failed'}
Set-Content "$fixture/ExtendedCrew.update.cfg" 'autoCheck=false'
& "$dir/new/Setup.ps1" -GameDir $fixture -Uninstall -ResetSettings
if ((Test-Path "$fixture/ExtendedCrew.cfg") -or (Test-Path "$fixture/ExtendedCrew.update.cfg") -or !(Test-Path "$fixture/MaydayMods/Other.dll") -or !(Test-Path "$fixture/winhttp.dll")){throw 'Reset settings or shared files'}
Write-Host 'PASS registration after old helper and optional settings reset'
Write-Host "Fixture: $dir"
