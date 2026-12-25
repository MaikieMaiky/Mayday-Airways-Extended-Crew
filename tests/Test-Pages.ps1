#requires -Version 7.0
param([Parameter(Mandatory)][uri]$BaseUri, [switch]$Release)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
$info=([xml](Get-Content "$root/Release.props" -Raw)).Project.PropertyGroup
$folder=if ($Release) {"$root/dist"} else {"$root/dist/local"}
if ($BaseUri.AbsolutePath -ne '/' -or $BaseUri.Query -or $BaseUri.UserInfo -or $BaseUri.Fragment -or
    (!$BaseUri.IsLoopback -and $BaseUri.Scheme -ne 'https')) {throw 'Expected an HTTPS site root or local emulator'}
$m=Get-Content "$folder/update.json" -Raw | ConvertFrom-Json
if ($m.version -cne $info.Version -or ($Release -and $m.commit -cne (git -C $root rev-parse HEAD))) {throw 'Rebuild website'}
function Get-CrewPage([string]$path) {
    $url=[uri]::new($BaseUri,$path)
    Invoke-WebRequest -Uri $url -MaximumRedirection 0 -TimeoutSec 30 -MaximumRetryCount 1
}
$homepage=(Get-CrewPage '/').Content
if (!$homepage.Contains('href="downloads/'+$m.installer.name+'"') -or $homepage.Contains('@@')) {throw 'Wrong installer link'}
foreach ($track in 'stable','preview') {
    $result=Get-CrewPage "updates/$track.json"
    $index=$result.Content | ConvertFrom-Json
    if ($index.channel -cne $track -or $index.schemaVersion -ne 1 -or $index.product -cne 'ExtendedCrew' -or
        $index.releases -isnot [array] -or $result.Headers['Cache-Control'] -notmatch 'no-cache' -or
        $result.Headers['Content-Type'] -notmatch 'application/json') {throw "Bad $track index"}
    $current=@($index.releases | Where-Object version -eq $info.Version)
    if ($track -eq 'stable' -and @($index.releases | Where-Object channel -ne 'stable').Count) {throw 'Preview leaked into stable'}
    $count=[int]($track -eq 'preview' -or $m.channel -eq 'stable')
    if ($current.Count -ne $count -or ($count -and ($current[0].asset.sha256 -cne $m.asset.sha256 -or
        $current[0].commit -cne $m.commit -or $current[0].game.assemblySha256 -cne $m.game.assemblySha256))) {throw "Incorrect $track manifest"}
    Write-Host "PASS $track index"
}
foreach ($asset in $m.installer,$m.asset) {
    $path=if ($asset -eq $m.installer) {"downloads/$($asset.name)"} else {"updates/$($m.version)/$($asset.name)"}
    $response=Get-CrewPage $path
    $sha=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([byte[]]$response.Content))
    if ($response.RawContentLength -ne $asset.bytes -or $sha -ne $asset.sha256 -or
        $response.Headers['Content-Disposition'] -notmatch 'attachment' -or $response.Headers['Cache-Control'] -notmatch 'immutable') {throw "Invalid file or headers $path"}
    Write-Host "PASS $path"
}
$missing=Invoke-WebRequest -Uri ([uri]::new($BaseUri,'updates/missing.json')) -MaximumRedirection 0 -TimeoutSec 30 -SkipHttpErrorCheck
if ($missing.StatusCode -ne 404) {throw 'Missing update must return 404'}
Write-Host 'PASS missing update returns 404'
