#requires -Version 7.0
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$crew = Get-Content -LiteralPath (Join-Path $root 'MorePlayer/CrewCenter.cs') -Raw -Encoding utf8
$css = Get-Content -LiteralPath (Join-Path $root 'site/style.css') -Raw -Encoding utf8
$html = Get-Content -LiteralPath (Join-Path $root 'site/index.html') -Raw -Encoding utf8

if ($crew -notmatch '_close\s*=\s*Button\(Card,"Back",Close,-259,-222,142,ButtonStyle\.Secondary\)') {
    throw 'Crew center back action is not using the visible Secondary style.'
}
if ($crew -match '_close\s*=\s*Button\(Card,"Back",Close,[^;]*ButtonStyle\.Ghost') {
    throw 'Crew center back action regressed to Ghost style.'
}
foreach ($required in 'button:disabled', '.tour button:hover', '.tour button:active', '.roles button:hover:not([aria-pressed="true"])', '.roles button:active') {
    if ($css -notmatch [regex]::Escape($required)) { throw "Missing website state rule: $required" }
}
foreach ($required in 'data-shot="menu"', 'data-shot="pause"', 'data-shot="room"', 'data-shot="maintenance"', 'data-role="host"', 'data-role="guest"') {
    if ($html -notmatch [regex]::Escape($required)) { throw "Missing website control: $required" }
}
Write-Host 'PASS UI visibility regression checks'
