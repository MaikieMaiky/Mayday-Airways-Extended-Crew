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
$values=@{ version=$version; file="downloads/$name"; size="$size KB"; game=$info.SupportedGameVersion
    channel=$channel; build=$info.SteamBuild; repo='https://github.com/MaikieMaiky/Mayday-Airways-Extended-Crew' }
$html=Get-Content "$root/site/index.html" -Encoding utf8 -Raw
foreach ($key in $values.Keys) { $html=$html.Replace("@@$key@@",$values[$key]) }
if ($html.Contains('@@') -or !$html.Contains($name) -or $html -match 'sha256|校验值|模组更新|href="[^"]+\.zip"') {throw 'Incomplete website metadata'}
$dir=Join-Path $base "site-$version"
$static=@('mark.svg','main.js','style.css','airways.webp','menu.jpg','pause.jpg','room.jpg','maintenance.jpg','_headers','404.html')
$manifest=Get-Content -LiteralPath "$base/update.json" -Encoding utf8 -Raw | ConvertFrom-Json
$package="ExtendedCrew-$version-win-x64.zip"
if ($manifest.version -cne $version -or $manifest.asset.name -cne $package -or $manifest.channel -cne $info.ReleaseChannel -or
    $manifest.installer.sha256 -ne $hash -or $manifest.asset.sha256 -ne (Get-FileHash "$base/$package").Hash) { throw 'Manifest and packages differ' }
$assets=$static+@('index.html',"downloads/$name","updates/$version/$package",'updates/stable.json','updates/preview.json')
function Test-CrewSiteTree([string]$folder) {
    if ((Get-Item -LiteralPath $folder -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {throw 'Linked site folder'}
    foreach ($item in Get-ChildItem -LiteralPath $folder -Force) {
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {throw 'Linked site asset'}
        $rel=[IO.Path]::GetRelativePath($dir,$item.FullName).Replace([char]92,'/')
        if ($item.PSIsContainer -and $rel -cin 'downloads','updates',"updates/$version") {Test-CrewSiteTree $item.FullName}
        elseif ($item.PSIsContainer -or $rel -cnotin $assets) {throw "Unexpected site asset $rel"}
    }
}
if (Test-Path -LiteralPath $dir) {Test-CrewSiteTree $dir}
[void][IO.Directory]::CreateDirectory("$dir/downloads")
[void][IO.Directory]::CreateDirectory("$dir/updates/$version")
foreach ($f in $static) { Copy-Item -LiteralPath "$root/site/$f" -Destination $dir -Force }
Copy-Item -LiteralPath "$base/$name" -Destination "$dir/downloads" -Force
Copy-Item -LiteralPath "$base/$package" -Destination "$dir/updates/$version" -Force
[IO.File]::WriteAllText("$dir/index.html",$html)
foreach ($track in 'stable','preview') {
    # No stable release exists yet. Keep the first stable manifest and ZIP on future preview deployments.
    $releases=@()
    if ($track -eq 'preview' -or $manifest.channel -eq 'stable') { $releases+= $manifest }
    $doc=[ordered]@{schemaVersion=1;product='ExtendedCrew';channel=$track;releases=$releases}
    $doc | ConvertTo-Json -Depth 7 | Set-Content -LiteralPath "$dir/updates/$track.json" -Encoding utf8
}
if ((Get-FileHash "$dir/downloads/$name").Hash -ne $hash -or
    (Get-FileHash "$dir/updates/$version/$package").Hash -ne $manifest.asset.sha256) {throw 'Website package mismatch'}
Test-CrewSiteTree $dir
$siteZip="$base/ExtendedCrew-$version-site.zip"
$temp="$base/$([guid]::NewGuid().ToString('N')).tmp"
[IO.Compression.ZipFile]::CreateFromDirectory($dir,$temp)
Move-Item -LiteralPath $temp -Destination $siteZip -Force
Write-Host "PASS $dir/index.html ($hash)"
