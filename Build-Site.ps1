#requires -Version 7.0
[CmdletBinding()]
param([switch]$Release)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
& "$root/tests/Test-Release.ps1" -Local:(!$Release)
$info=([xml](Get-Content "$root/Release.props" -Raw -Encoding utf8)).Project.PropertyGroup
$version=$info.Version
$channel=if ($info.ReleaseChannel -eq 'preview') {'预览版'} else {'稳定版'}
$base=if ($Release) {"$root/dist"} else {"$root/dist/local"}
$name="ExtendedCrew-Setup-v$version.exe"
$hash=(Get-FileHash -LiteralPath "$base/$name").Hash.ToLowerInvariant()
$size=[Math]::Ceiling((Get-Item -LiteralPath "$base/$name").Length/1KB)
$values=@{ version=$version; file=$name; sha=$hash; size="$size KB"; game=$info.SupportedGameVersion
    channel=$channel; build=$info.SteamBuild; repo='https://github.com/MaikieMaiky/Mayday-Airways-Extended-Crew' }
$html=Get-Content "$root/site/index.html" -Encoding utf8 -Raw
foreach ($key in $values.Keys) { $html=$html.Replace("@@$key@@",$values[$key]) }
if ($html.Contains('@@') -or !$html.Contains($name)) {throw 'Incomplete website metadata'}
$dir=Join-Path $base "site-$version"
$assets=@('index.html','mark.svg','main.js','style.css','airways.png',$name,'.nojekyll')
if (Test-Path -LiteralPath $dir) {
    if ((Get-Item -LiteralPath $dir -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Linked site folder' }
    foreach ($item in Get-ChildItem -LiteralPath $dir -Force) {
        if ($item.PSIsContainer -or $item.Attributes -band [IO.FileAttributes]::ReparsePoint) {throw "Unexpected file in output folder $($item.Name)"}
        if ($item.Name -cnotin $assets) {
            if ($item.Name -like 'ExtendedCrew-*.zip' -or $item.Name -like '*.sha256' -or $item.Name -eq 'ExtendedCrew.Setup.exe') {
                [IO.File]::Delete($item.FullName)
                continue
            }
            throw "Unexpected file in output folder $($item.Name)"
        }
    }
}
[void][IO.Directory]::CreateDirectory($dir)
foreach ($f in 'mark.svg','main.js','style.css','airways.png') { Copy-Item -LiteralPath "$root/site/$f" -Destination $dir -Force }
Copy-Item -LiteralPath "$base/$name" -Destination $dir -Force
[IO.File]::WriteAllText("$dir/.nojekyll",'')
[IO.File]::WriteAllText("$dir/index.html",$html)
if ((Get-FileHash -LiteralPath "$dir/$name").Hash -ne $hash) {throw 'Website package mismatch'}
$siteZip="$base/ExtendedCrew-$version-site.zip"
$temp="$base/$([guid]::NewGuid().ToString('N')).tmp"
[IO.Compression.ZipFile]::CreateFromDirectory($dir,$temp)
Move-Item -LiteralPath $temp -Destination $siteZip -Force
Write-Host "PASS $dir/index.html ($hash)"
