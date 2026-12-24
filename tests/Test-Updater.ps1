#requires -Version 7.0
param([Parameter(Mandatory)][string]$GameDir)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$game = (Resolve-Path -LiteralPath $GameDir).Path
$info = ([xml](Get-Content "$root/Release.props" -Raw)).Project.PropertyGroup
$v = [version]$info.Version
$next = "$($v.Major).$($v.Minor).$($v.Build + 1)"
$dir = Join-Path $root ('dist/test-' + [guid]::NewGuid().ToString('N'))
$dummy = Join-Path $dir 'payload'
Push-Location $root
try {
    & ./Build.ps1 -GameDir $game
    & ./tests/Test-Release.ps1 -Local
    Expand-Archive -LiteralPath "dist/local/ExtendedCrew-$v-win-x64.zip" -DestinationPath $dir
    [void][IO.Directory]::CreateDirectory("$dummy/MaydayAirways_Data/Managed")
    Copy-Item -LiteralPath "$game/MaydayAirways_Data/Managed/Assembly-CSharp.dll" -Destination "$dummy/MaydayAirways_Data/Managed"
    Set-Content "$dummy/test-fixture.only" 'test'
    Set-Content "$dummy/ExtendedCrew.cfg" 'user' -NoNewline
    Set-Content "$dummy/MaydayMods/Other.dll" 'other' -NoNewline
    foreach ($project in 'MorePlayer','Updater') {
        dotnet build $project -c Release --nologo "-p:Version=$next" "-p:GameDir=$game" "-p:OutputPath=$dir/next" "-p:CrewPlugin=$dir/next/ExtendedCrew.dll"
        if ($LASTEXITCODE) { throw 'Fixture build failed.' }
    }
    dotnet build tests/UpdateTests -c Release --nologo
    if ($LASTEXITCODE) { throw 'Test build failed.' }
    & "$root/tests/UpdateTests/bin/Release/net48/UpdateTests.exe" $dummy "$dir/next"
    if ($LASTEXITCODE) { throw 'Updater tests failed.' }
} finally {
    Pop-Location
    Write-Host "Fixture: $dir"
}
