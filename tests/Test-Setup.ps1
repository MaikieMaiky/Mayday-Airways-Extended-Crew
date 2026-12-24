#requires -Version 7.0
param([Parameter(Mandatory)][string]$GameDir)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$game = (Resolve-Path -LiteralPath $GameDir).Path
$v = ([xml](Get-Content "$root/Release.props" -Raw -Encoding utf8)).Project.PropertyGroup.Version
$dir = Join-Path $root ('dist/setup-' + [guid]::NewGuid().ToString('N'))
$fixture = Join-Path $dir 'Game [test]'
$managed = 'MaydayAirways_Data/Managed/Assembly-CSharp.dll'
$plugin = 'MaydayMods/ExtendedCrew.dll'
$setup = Join-Path $dir 'package/Setup.ps1'
function Assert-CrewSetup([bool]$test, [string]$message) {
    if (!$test) { throw $message }
    Write-Host "PASS $message"
}
function Test-CrewRefusal([string]$pattern, [switch]$Uninstall) {
    try { & $setup -GameDir $fixture -Uninstall:$Uninstall }
    catch {
        if ($_.Exception.ToString() -notmatch $pattern) { throw }
        Write-Host "PASS rejected $pattern"
        return
    }
    throw "Expected refusal for $pattern"
}
function Test-CrewFiles {
    foreach ($f in Get-ChildItem "$dir/package/payload" -Recurse -File -Force) {
        $relative = [IO.Path]::GetRelativePath("$dir/package/payload", $f.FullName)
        if ((Get-FileHash -LiteralPath "$fixture/$relative").Hash -ne (Get-FileHash -LiteralPath $f.FullName).Hash) { throw "Modified $relative" }
    }
}
& "$root/tests/Test-Release.ps1" -Local
Expand-Archive -LiteralPath "$root/dist/local/ExtendedCrew-$v-win-x64.zip" -DestinationPath "$dir/package"
[void][IO.Directory]::CreateDirectory("$fixture/MaydayAirways_Data/Managed")
Set-Content -LiteralPath "$fixture/MaydayAirways.exe" -Value 'dummy'
Set-Content -LiteralPath "$fixture/$managed" -Value 'unsupported'
Test-CrewRefusal 'Build'
[IO.File]::Copy("$game/$managed","$fixture/$managed",$true)
Set-Content -LiteralPath "$fixture/ExtendedCrew.cfg" -Value 'user' -NoNewline
Set-Content -LiteralPath "$fixture/version.dll" -Value 'other'
Test-CrewRefusal 'version.dll|ExtendedCrew.dll'
Rename-Item -LiteralPath "$fixture/version.dll" -NewName 'other.txt'
$lock = [IO.File]::Open("$dir/package/payload/winhttp.dll",'Open','Read','None')
try { Test-CrewRefusal 'IOException|FileOpenFailure|ReadError|process|进程' } finally { $lock.Dispose() }
Assert-CrewSetup (!(Test-Path -LiteralPath "$fixture/$plugin") -and !(Test-Path -LiteralPath "$fixture/ExtendedCrew.Updater.exe")) 'no partial installation'
& $setup -GameDir $fixture
Test-CrewFiles
Test-CrewRefusal 'version.dll|ExtendedCrew.dll'
$lock = [IO.File]::Open("$fixture/winhttp.dll",'Open','Read','Read')
try { Test-CrewRefusal 'IOException' -Uninstall } finally { $lock.Dispose() }
Test-CrewFiles
Write-Host 'PASS restore after interrupted uninstall'
Add-Content -LiteralPath "$fixture/doorstop_config.ini" -Value 'user'
Test-CrewRefusal 'doorstop_config.ini' -Uninstall
[IO.File]::Copy("$dir/package/payload/doorstop_config.ini","$fixture/doorstop_config.ini",$true)
& $setup -GameDir $fixture -Uninstall
Assert-CrewSetup (!(Test-Path -LiteralPath "$fixture/$plugin") -and !(Test-Path -LiteralPath "$fixture/winhttp.dll")) 'clean uninstall'
& $setup -GameDir $fixture
Set-Content -LiteralPath "$fixture/MaydayMods/Other.dll" -Value 'other' -NoNewline
& $setup -GameDir $fixture -Uninstall
Assert-CrewSetup ((Test-Path -LiteralPath "$fixture/winhttp.dll") -and !(Test-Path -LiteralPath "$fixture/$plugin") -and
    (Get-Content -LiteralPath "$fixture/MaydayMods/Other.dll" -Raw) -eq 'other' -and
    (Get-Content -LiteralPath "$fixture/ExtendedCrew.cfg" -Raw) -eq 'user' -and
    (Get-FileHash -LiteralPath "$fixture/$managed").Hash -eq (Get-FileHash -LiteralPath "$game/$managed").Hash) 'shared loader, other plugin, config and original assembly preserved'
Write-Host "Fixture: $dir"
