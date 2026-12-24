#requires -Version 7.0
param([Parameter(Mandatory)][string]$GameDir)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$game = (Resolve-Path -LiteralPath $GameDir).Path
$info = ([xml](Get-Content "$root/Release.props" -Raw -Encoding utf8)).Project.PropertyGroup
$v = [version]$info.Version
$next = "$($v.Major).$($v.Minor).$($v.Build + 1)"
$work = Join-Path $root ('dist/game-' + [guid]::NewGuid().ToString('N'))
$copy = Join-Path $work 'smoke'
$feed = Join-Path $copy 'OfflineFeed'
$status = Join-Path $copy 'ExtendedCrew-Update/status.txt'
function Get-CrewProfileState {
    $folder = Join-Path $env:USERPROFILE 'AppData/LocalLow/Lyngo Games/Mayday Airways/Full'
    if (Test-Path -LiteralPath $folder) {
        Get-ChildItem -LiteralPath $folder -File -Recurse | Sort-Object FullName | Get-FileHash |
            ForEach-Object { $_.Path + ' ' + $_.Hash }
    }
}
function Invoke-CrewProbe([string]$name) {
    if (!(Test-Path "$copy/ExtendedCrew.test-only") -or (Get-Process MaydayAirways -ErrorAction SilentlyContinue)) {
        throw 'Close the running game before testing.'
    }
    $before = @(Get-CrewProfileState)
    Set-Content -LiteralPath "$copy/probe.log" -Value '' -Encoding utf8
    Set-Content -LiteralPath "$copy/ExtendedCrew.log" -Value '' -Encoding utf8
    $p = Start-Process -FilePath "$copy/MaydayAirways.exe" -ArgumentList "-silent-crashes -logFile $name.log" -WorkingDirectory $copy -WindowStyle Hidden -PassThru
    if (!$p.WaitForExit(75000)) {
        if ($p.Path -eq "$copy\MaydayAirways.exe") { $p.Kill(); $p.WaitForExit() }
        throw "$name timed out."
    }
    if (Compare-Object -ReferenceObject $before -DifferenceObject @(Get-CrewProfileState)) { throw "Game profile changed during $name." }
    $probe = Get-Content "$copy/probe.log" -Encoding utf8
    $probe | Tee-Object -FilePath "$work/$name.txt"
    if ($p.ExitCode -or $probe[-1] -ne 'PASS' -or ($probe -match '^FAIL') -or
        (Select-String "$copy/$name.log" -Pattern 'Exception:|^Error:') -or
        (Select-String "$copy/ExtendedCrew.log" -Pattern '\[ERROR\]|disabled for this launch')) { throw "Failed $name" }
}
function Get-CrewAsset([string]$name) {
    @{name=$name; state='uploaded'; size=(Get-Item "$feed/$name").Length; digest='sha256:'+(Get-FileHash "$feed/$name").Hash.ToLowerInvariant()}
}
function Test-CrewCheck([string]$flag, [string]$expected) {
    $id = [guid]::NewGuid().ToString('N')
    Set-Content "$feed/$flag" 'test'
    $p = Start-Process -FilePath "$copy/ExtendedCrew.Updater.exe" -ArgumentList "check $id stable" -WorkingDirectory $copy -WindowStyle Hidden -Wait -PassThru
    $lines = Get-Content $status
    if ($p.ExitCode -ne 1 -or $lines[0] -ne $id -or $lines[1] -ne $expected) { throw "Unexpected response to $flag" }
    if ($expected -eq 'limited' -and $lines[4] -notmatch '^\d\d-\d\d \d\d:\d\d:\d\d$') { throw 'Missing retry time' }
    Rename-Item -LiteralPath "$feed/$flag" -NewName "$flag.done"
    Write-Host "PASS $flag"
}
Push-Location $root
try {
    if (Get-Process MaydayAirways -ErrorAction SilentlyContinue) { throw 'Close the running game.' }
    if ((Get-FileHash "$game/MaydayAirways_Data/Managed/Assembly-CSharp.dll").Hash -ne $info.GameAssemblySha256) { throw 'Unsupported build.' }
    & ./tests/Test-Release.ps1 -Local
    foreach ($project in 'tests/SmokeProbe.csproj','tests/OfflineFeed') {
        dotnet build $project -c Release --nologo "-p:GameDir=$game"
        if ($LASTEXITCODE) { throw 'Probe build failed.' }
    }
    Expand-Archive -LiteralPath "dist/local/ExtendedCrew-$v-win-x64.zip" -DestinationPath "$work/package"
    [void][IO.Directory]::CreateDirectory($feed)
    foreach ($file in 'MaydayAirways.exe','UnityPlayer.dll','UnityCrashHandler64.exe','MaydayAirways_Data','MonoBleedingEdge','D3D12') {
        Copy-Item -LiteralPath "$game/$file" -Destination $copy -Recurse
    }
    Set-Content "$copy/ExtendedCrew.test-only" 'isolated'
    Set-Content "$copy/steam_appid.txt" '5460910' -NoNewline -Encoding ascii
    & "$work/package/Setup.ps1" -GameDir $copy
    Set-Content "$copy/ExtendedCrew.update.cfg" 'autoCheck=false'
    Copy-Item tests/bin/SmokeProbe.dll "$copy/MaydayMods"
    Set-Content "$copy/ExtendedCrew.cabin-test" 'isolated'
    [void][IO.Directory]::CreateDirectory((Split-Path $status))
    Set-Content "$copy/ExtendedCrew-Update/worker.lock" 'stale'
    Set-Content $status -Value @([guid]::NewGuid().ToString('N'),'waiting',$next,'','')
    Invoke-CrewProbe 'cabin'
    if ((Test-Path $status) -or !(Select-String -LiteralPath "$copy/ExtendedCrew.log" -SimpleMatch -Pattern 'Update status: expired')) {
        throw 'Orphaned wait not detected.'
    }
    Write-Host 'PASS interrupted worker detected'

    # Only change the test copy. Route the companion's HTTP requests to test responses.
    Copy-Item tests/OfflineFeed/bin/Release/net48/ExtendedCrew.Updater.exe $copy -Force
    foreach ($project in 'Updater','MorePlayer') {
        dotnet build $project -c Release --nologo "-p:Version=$next" "-p:GameDir=$game" "-p:OutputPath=$work/next"
        if ($LASTEXITCODE) { throw 'Fixture build failed.' }
    }
    Copy-Item "$work/next/ExtendedCrew.Updater.exe" "$work/package/payload" -Force
    Copy-Item "$work/next/ExtendedCrew.dll" "$work/package/payload/MaydayMods" -Force
    $name = "ExtendedCrew-$next-win-x64.zip"
    [IO.Compression.ZipFile]::CreateFromDirectory("$work/package","$feed/$name")
    $zip = Get-CrewAsset $name
    $manifest = @{
        schemaVersion=1; product='ExtendedCrew'; platform='win-x64'; version=$next; channel='stable'; tag="v$next"
        game=@{appId=5460910; version=$info.SupportedGameVersion; steamBuild=[int]$info.SteamBuild; assemblySha256=$info.GameAssemblySha256.ToLowerInvariant()}
        asset=@{name=$name; bytes=$zip.size; sha256=$zip.digest.Substring(7)}
    }
    $manifest | ConvertTo-Json -Depth 5 | Set-Content "$feed/update.json" -Encoding utf8
    $release = @{tag_name="v$next"; draft=$false; prerelease=$false; assets=@($zip,(Get-CrewAsset 'update.json'))}
    ConvertTo-Json -InputObject @($release) -Depth 6 | Set-Content "$feed/releases.json" -Encoding utf8
    foreach ($flag in 'limited','exhausted') {
        Test-CrewCheck $flag 'limited'
        $retry = "$copy/ExtendedCrew-Update/retry.txt"
        $seconds = [long](Get-Content $retry) - [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
        $delay = if ($flag -eq 'limited') { 120 } else { 300 }
        if ($seconds -lt ($delay-10) -or $seconds -gt ($delay+1)) { throw "Wrong retry delay $seconds" }
        $requests = Get-Content "$feed/requests.txt" -Raw
        Test-CrewCheck "cached-$flag" 'limited'
        if ($requests -ne (Get-Content "$feed/requests.txt" -Raw)) { throw 'Repeated request during cooldown' }
        Set-Content $retry '1'
    }
    Rename-Item -LiteralPath "$feed/releases.json" -NewName 'release.full'
    Set-Content "$feed/releases.json" '[]'
    foreach ($case in 'auto stable current','auto stable recent','auto preview current','check stable current') {
        $mode,$channel,$expected = $case.Split(' ')
        $id = [guid]::NewGuid().ToString('N')
        $p = Start-Process -FilePath "$copy/ExtendedCrew.Updater.exe" -ArgumentList "$mode $id $channel" -WorkingDirectory $copy -WindowStyle Hidden -Wait -PassThru
        if ($p.ExitCode -or (Get-Content $status)[1] -ne $expected) { throw "Wrong check result $case" }
        Write-Host "PASS $case"
    }
    [IO.File]::Replace("$feed/release.full","$feed/releases.json","$feed/empty.json")
    Test-CrewCheck 'bad-redirect' 'invalid'
    Rename-Item -LiteralPath "$copy/ExtendedCrew.cabin-test" -NewName 'ExtendedCrew.update-test'
    Invoke-CrewProbe 'menu'
    for ($i=0; $i -lt 40 -and (Get-Content $status)[1] -eq 'waiting'; $i++) { Start-Sleep -Milliseconds 250 }
    if ((Get-Content $status)[1] -ne 'installed') { throw 'Worker did not install.' }
    foreach ($file in 'ExtendedCrew.Updater.exe','MaydayMods/ExtendedCrew.dll') {
        if ((Get-FileHash "$copy/$file").Hash -ne (Get-FileHash "$work/package/payload/$file").Hash) { throw "Incorrect $file" }
    }
    Rename-Item -LiteralPath "$copy/ExtendedCrew.update-test" -NewName 'ExtendedCrew.restart-test'
    Invoke-CrewProbe 'restart'
    if (!(Select-String -LiteralPath "$copy/ExtendedCrew.log" -SimpleMatch -Pattern "READY $next") -or
        !(Select-String -LiteralPath "$work/restart.txt" -SimpleMatch -Pattern 'status installed')) {
        throw 'Update was not acknowledged after restart.'
    }
    Write-Host "PASS offline $v -> $next and restart"
} finally {
    Pop-Location
    Write-Host "Fixture: $work"
}
