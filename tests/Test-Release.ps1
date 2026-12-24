#requires -Version 7.0
[CmdletBinding()]
param([switch]$Local)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$info = ([xml](Get-Content (Join-Path $root 'Release.props') -Raw -Encoding utf8)).Project.PropertyGroup
$dir = Join-Path $root 'dist'
if ($Local) { $dir = Join-Path $dir 'local' }
$name = "ExtendedCrew-$($info.Version)-win-x64.zip"
$zip = Join-Path $dir $name
$sha = (Get-FileHash $zip).Hash.ToLowerInvariant()
if ((Get-Content "$zip.sha256" -Raw).Trim() -cne "$sha  $name") { throw 'Incorrect checksum file.' }
if (!$Local) {
    $m = Get-Content (Join-Path $dir 'update.json') -Raw -Encoding utf8 | ConvertFrom-Json
    $head = git -C $root rev-parse HEAD
    $target = git -C $root rev-parse --verify "refs/tags/v$($info.Version)^{commit}"
    if ($LASTEXITCODE -or $m.commit -cne $head -or $target -cne $head -or
        $m.schemaVersion -ne 1 -or $m.product -cne 'ExtendedCrew' -or
        $m.version -cne $info.Version -or $m.tag -cne "v$($info.Version)" -or
        $m.notes -cne $info.ReleaseNotes -or $m.platform -cne 'win-x64' -or $m.channel -cne $info.ReleaseChannel -or
        $m.asset.name -cne $name -or $m.asset.sha256 -cne $sha -or
        $m.asset.bytes -ne (Get-Item $zip).Length -or $m.game.appId -ne 5460910 -or
        $m.game.steamBuild -ne [int]$info.SteamBuild -or $m.game.version -cne $info.SupportedGameVersion -or
        $m.game.assemblySha256 -ne $info.GameAssemblySha256) {
        throw 'Release metadata mismatch.'
    }
}
$expected = @(
    'payload/MaydayMods/ExtendedCrew.dll','payload/MaydayModLoader.dll','payload/ExtendedCrew.Updater.exe',
    'payload/doorstop_config.ini','payload/.doorstop_version','payload/winhttp.dll',
    'LICENSE-UnityDoorstop.txt','UnityDoorstop-4.5.0-source.zip',
    'README.md','CHANGELOG.md','LICENSE','NOTICE.md','Setup.ps1','Release.props','ExtendedCrew.Setup.exe'
)
$archive = [IO.Compression.ZipFile]::OpenRead($zip)
try {
    $diff = Compare-Object $expected $archive.Entries.FullName -CaseSensitive
    if ($diff) { throw "Unexpected archive contents: $($diff.InputObject)" }
    foreach ($file in $archive.Entries) {
        if ($file.Length -eq 0) { throw "Empty entry $($file.FullName)" }
        $expectedHash = switch ($file.FullName) {
            'ExtendedCrew.Setup.exe' { (Get-FileHash "$root/Installer/bin/ExtendedCrew.Setup.exe").Hash }
            'payload/ExtendedCrew.Updater.exe' { (Get-FileHash "$root/Updater/bin/ExtendedCrew.Updater.exe").Hash }
            'payload/MaydayMods/ExtendedCrew.dll' { (Get-FileHash "$root/MorePlayer/bin/ExtendedCrew.dll").Hash }
            'payload/MaydayModLoader.dll' { (Get-FileHash "$root/MaydayModLoader/bin/Release/net48/MaydayModLoader.dll").Hash }
            'payload/winhttp.dll' { '8C6CDBC38836DEE87E3368F5DE1994D7C0CCEBF29E4CE7ABA3C0981F9375412C' }
            'UnityDoorstop-4.5.0-source.zip' { '7F0C963104AA08BF5FEFEF8FF85E7FECD8306838F5AF3101487D9DB4E9188D63' }
            'payload/.doorstop_version' { (Get-FileHash "$root/dist/deps/doorstop/x64/.doorstop_version").Hash }
            'payload/doorstop_config.ini' { (Get-FileHash "$root/MaydayModLoader/doorstop_config.ini").Hash }
            'LICENSE-UnityDoorstop.txt' { (Get-FileHash "$root/MaydayModLoader/LICENSE-UnityDoorstop.txt").Hash }
            default { (Get-FileHash (Join-Path $root $file.FullName)).Hash }
        }
        $stream = $file.Open()
        try { $actual = (Get-FileHash -InputStream $stream).Hash } finally { $stream.Dispose() }
        if ($expectedHash -ne $actual) { throw "Mismatched file $($file.FullName)" }
    }
} finally { $archive.Dispose() }
Write-Host "PASS $name ($($expected.Count) entries, $sha)"
