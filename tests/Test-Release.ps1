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
$setupName = "ExtendedCrew-Setup-v$($info.Version).exe"
$setup = Join-Path $dir $setupName
if (!(Test-Path -LiteralPath $setup)) { throw "Missing direct installer $setupName" }
$setupHash = (Get-FileHash $setup).Hash.ToLowerInvariant()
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
        $m.installer.name -cne $setupName -or $m.installer.sha256 -cne $setupHash -or
        $m.installer.bytes -ne (Get-Item $setup).Length -or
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
foreach ($binary in 'Installer/bin/ExtendedCrew.Setup.exe','Updater/bin/ExtendedCrew.Updater.exe','MorePlayer/bin/ExtendedCrew.dll') {
    if ([Reflection.AssemblyName]::GetAssemblyName("$root/$binary").Version.ToString(3) -ne $info.Version) {throw "Wrong version $binary"}
}
if ((Get-FileHash $setup).Hash -ne (Get-FileHash "$root/Installer/bin/ExtendedCrew.Setup.exe").Hash) {
    throw 'Direct installer differs from the built installer.'
}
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
            'payload/MaydayModLoader.dll' { '449AFB5CB37DC9FDEE5CECAE1FB28B86425D2F52ECAD8786F680D548460134D8' }
            'payload/winhttp.dll' { '8C6CDBC38836DEE87E3368F5DE1994D7C0CCEBF29E4CE7ABA3C0981F9375412C' }
            'UnityDoorstop-4.5.0-source.zip' { '7F0C963104AA08BF5FEFEF8FF85E7FECD8306838F5AF3101487D9DB4E9188D63' }
            'payload/.doorstop_version' { '75A2F501000D4FE28F74BC7EE66DAE5581959D28B6C44F0C1B0C05CD5BA261E6' }
            'payload/doorstop_config.ini' { '3F9EB345CED3076DA5AEB45E651A192E97EADE2C677B3E3A36C8902085169FCC' }
            'LICENSE-UnityDoorstop.txt' { (Get-FileHash "$root/MaydayModLoader/LICENSE-UnityDoorstop.txt").Hash }
            default { (Get-FileHash (Join-Path $root $file.FullName)).Hash }
        }
        $stream = $file.Open()
        try { $actual = (Get-FileHash -InputStream $stream).Hash } finally { $stream.Dispose() }
        if ($expectedHash -ne $actual) { throw "Mismatched file $($file.FullName)" }
    }
} finally { $archive.Dispose() }
Write-Host "PASS $name ($($expected.Count) entries, $sha)"
