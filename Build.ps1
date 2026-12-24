[CmdletBinding()]
param([string]$GameDir = 'E:\Steam\steamapps\common\Mayday Airways')
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    foreach ($project in 'MorePlayer','MaydayModLoader') {
        dotnet build $project -c Release --nologo "-p:GameDir=$GameDir"
        if ($LASTEXITCODE) { throw "Failed to build $project" }
    }
    $dir = Join-Path $PSScriptRoot 'dist'
    $deps = Join-Path $dir 'deps'
    [void][IO.Directory]::CreateDirectory($deps)
    $base = 'https://github.com/NeighTools/UnityDoorstop/releases/download/v4.5.0'
    $archives = @(
        @('doorstop.zip',"$base/doorstop_win_release_4.5.0.zip",'7BB953E8D883C8BDE76CED96F6D0E45660AD6E0151880D8AB5856BF4F532B147'),
        @('UnityDoorstop-4.5.0-source.zip','https://codeload.github.com/NeighTools/UnityDoorstop/zip/refs/tags/v4.5.0','7F0C963104AA08BF5FEFEF8FF85E7FECD8306838F5AF3101487D9DB4E9188D63')
    )
    foreach ($entry in $archives) {
        $file = Join-Path $deps $entry[0]
        if (!(Test-Path -LiteralPath $file)) { Invoke-WebRequest -Uri $entry[1] -OutFile $file }
        if ((Get-FileHash -LiteralPath $file).Hash -ne $entry[2]) { throw "Dependency hash mismatch: $file" }
    }
    Expand-Archive -LiteralPath "$deps\doorstop.zip" -DestinationPath "$deps\doorstop" -Force
    $build = Join-Path $dir ('stage-' + [guid]::NewGuid().ToString('N'))
    $payload = Join-Path $build 'payload'
    [void][IO.Directory]::CreateDirectory("$payload\MaydayMods")
    Copy-Item -LiteralPath 'MorePlayer\bin\ExtendedCrew.dll' -Destination "$payload\MaydayMods"
    Copy-Item -LiteralPath "$deps\doorstop\x64\winhttp.dll","$deps\doorstop\x64\.doorstop_version",'MaydayModLoader\doorstop_config.ini','MaydayModLoader\bin\Release\net48\MaydayModLoader.dll' -Destination $payload
    Copy-Item -LiteralPath 'LICENSE','NOTICE.md','README.md','Setup.ps1','MaydayModLoader\LICENSE-UnityDoorstop.txt',"$deps\UnityDoorstop-4.5.0-source.zip" -Destination $build
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = Join-Path $dir 'ExtendedCrew-0.1.0-win-x64.zip'
    $new = "$build.zip"
    [IO.Compression.ZipFile]::CreateFromDirectory($build, $new)
    Move-Item -LiteralPath $new -Destination $zip -Force
    Get-FileHash -LiteralPath $zip | Format-List
} finally { Pop-Location }
