[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string[]]$LogPath,
    [string]$OutputPath
)

$ErrorActionPreference = 'Stop'
$records = @()
$sources = @()

foreach ($path in $LogPath) {
    $resolved = (Resolve-Path -LiteralPath $path -ErrorAction Stop).Path
    $sources += $resolved
    foreach ($line in Get-Content -LiteralPath $resolved -Encoding utf8) {
        if ($line -match '\[INFO\] (READY |NET |\[MaxPlayers\]|Steam lobby seats )' -or
            $line -match '\[(WARN|ERROR)\]') {
            $safe = $line -replace '(?i)\b\d{17}\b', '<steam-id>'
            $safe = $safe -replace '(?i)[A-Z]:\\[^\s]+', '<path>'
            $records += [pscustomobject]@{ Source = [IO.Path]::GetFileName($resolved); Line = $safe }
        }
    }
}

if (-not $OutputPath) {
    $OutputPath = Join-Path (Join-Path (Get-Location) 'dist/local') ('multiplayer-report-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '.md')
}
$parent = Split-Path -Parent $OutputPath
if ($parent) { New-Item -ItemType Directory -Force -Path $parent | Out-Null }

$lines = [System.Collections.Generic.List[string]]::new()
$lines.Add('# Extended Crew 多人联机诊断报告')
$lines.Add('')
$lines.Add(('生成时间：' + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss zzz')))
$lines.Add(('日志数量：' + $sources.Count))
$lines.Add('')
$lines.Add('本报告只保留网络状态、容量同步和警告错误，不包含 Steam ID、昵称或完整本机路径。')
$lines.Add('')
$lines.Add('## 诊断记录')
$lines.Add('')
if ($records.Count -eq 0) {
    $lines.Add('未找到 Extended Crew 的 READY、NET、容量同步或警告记录。请确认日志来自游戏根目录，并且已经启动过模组。')
} else {
    foreach ($record in $records) { $lines.Add(('- `{0}`  {1}' -f $record.Source, $record.Line)) }
}
$lines.Add('')
$lines.Add('## 提交前检查')
$lines.Add('')
$lines.Add('- [ ] 已分别标记房主和客机日志')
$lines.Add('- [ ] 已记录房主人数上限、实际人数和第 9 人的结果')
$lines.Add('- [ ] 已遮盖昵称、Steam ID、房间口令和私人截图')
$lines.Add('- [ ] 已附上游戏 Build、模组版本和复现步骤')

[IO.File]::WriteAllLines($OutputPath, $lines, [Text.UTF8Encoding]::new($false))
Write-Output $OutputPath
