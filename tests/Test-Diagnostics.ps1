#requires -Version 7.0
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$work = Join-Path $root 'dist/local/diagnostics-test'
if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Recurse -Force }
New-Item -ItemType Directory -Path $work | Out-Null
$log = Join-Path $work 'ExtendedCrew.log'
$report = Join-Path $work 'report.md'

@'
2026-12-27 12:00:00.000 [INFO] READY 0.3.4
2026-12-27 12:00:01.000 [INFO] NET role=host players=8 limit=8 mirror=8 lobbyMembers=8 lobbySeats=8
2026-12-27 12:00:02.000 [WARN] Steam lobby seats not updated: local player is not the lobby owner.
2026-12-27 12:00:03.000 [ERROR] failed at C:\Users\Player\Mayday\MaydayAirways.exe steam=76561198000000000
'@ | Set-Content -LiteralPath $log -Encoding utf8

& powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'Collect-MultiplayerReport.ps1') -LogPath $log -OutputPath $report | Out-Null
$text = Get-Content -LiteralPath $report -Raw -Encoding utf8
foreach ($forbidden in '76561198000000000', 'C:\Users\Player\Mayday') {
    if ($text.Contains($forbidden)) { throw "Sensitive value leaked: $forbidden" }
}
foreach ($required in 'READY 0.3.4', 'NET role=host players=8', '<steam-id>', '<path>') {
    if (!$text.Contains($required)) { throw "Missing report value: $required" }
}
Write-Host 'PASS diagnostic report redaction and retention'
