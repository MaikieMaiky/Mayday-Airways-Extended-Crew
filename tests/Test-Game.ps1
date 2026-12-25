#requires -Version 7.0
param([Parameter(Mandatory)][string]$GameDir, [int]$Width=1600, [int]$Height=900, [switch]$SimulateZipFailure)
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
    $p = Start-Process -FilePath "$copy/MaydayAirways.exe" -ArgumentList "-silent-crashes -screen-fullscreen 0 -screen-width $Width -screen-height $Height -logFile $name.log" -WorkingDirectory $copy -WindowStyle Hidden -PassThru
    if ($name -eq 'restart') {
        for ($i=0;$i -lt 200 -and !$p.HasExited;$i++) {
            $dialog=Get-Process -Name ExtendedCrew.Uninstall -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq (Join-Path $copy 'ExtendedCrew.Uninstall.exe') -and $_.MainWindowHandle -ne 0 }
            if ($dialog) { [void]$dialog.CloseMainWindow(); break }
            Start-Sleep -Milliseconds 100
        }
    }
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
    Copy-Item tests/OfflineFeed/bin/Release/net48/ExtendedCrew.Updater.exe "$copy/ExtendedCrew.Uninstall.exe" -Force
    foreach ($project in 'MorePlayer','Updater') {
        dotnet build $project -c Release --nologo "-p:Version=$next" "-p:GameDir=$game" "-p:OutputPath=$work/next" "-p:CrewPlugin=$work/next/ExtendedCrew.dll"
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
    function Test-CrewRoute([string]$channel,[string]$expected,[bool]$github) {
        $before=(Get-Content "$feed/requests.txt" -Raw).Length
        $id=[guid]::NewGuid().ToString('N')
        $p=Start-Process -FilePath "$copy/ExtendedCrew.Updater.exe" -ArgumentList "check $id $channel" -WorkingDirectory $copy -WindowStyle Hidden -Wait -PassThru
        $lines=Get-Content $status
        if ($p.ExitCode -or $lines[0] -ne $id -or $lines[1] -ne $expected -or
            (Get-Content "$feed/requests.txt" -Raw).Length -ne ($before+[int]$github)) {throw "Unexpected route $channel $($lines[1])"}
        Write-Host "PASS $channel $expected GitHub=$github"
    }
    $index=@{schemaVersion=1;product='ExtendedCrew';channel='stable';releases=@($manifest)}
    $index | ConvertTo-Json -Depth 6 | Set-Content "$feed/stable.json" -Encoding utf8
    $index.channel='preview'
    $index | ConvertTo-Json -Depth 6 | Set-Content "$feed/preview.json" -Encoding utf8
    Set-Content $retry ([DateTimeOffset]::UtcNow.ToUnixTimeSeconds()+300)
    Test-CrewRoute 'preview' 'available' $false
    Test-CrewRoute 'stable' 'available' $false
    Set-Content $retry '1'
    $requests=Get-Content "$feed/requests.txt" -Raw
    $index | ConvertTo-Json -Depth 6 | Set-Content "$feed/stable.json" -Encoding utf8
    Test-CrewCheck 'wrong-channel' 'invalid'
    if ($requests -ne (Get-Content "$feed/requests.txt" -Raw)) {throw 'validation triggered fallback'}
    $index.channel='stable'
    $index | ConvertTo-Json -Depth 6 | Set-Content "$feed/stable.json" -Encoding utf8
    Set-Content "$feed/site-limited" 'test'
    Set-Content $retry ([DateTimeOffset]::UtcNow.ToUnixTimeSeconds()+300)
    Test-CrewCheck 'both-limited' 'limited'
    if ($requests -ne (Get-Content "$feed/requests.txt" -Raw)) {throw 'GitHub cooldown ignored'}
    Set-Content $retry '1'
    Test-CrewRoute 'stable' 'available' $true
    $siteCalls=Get-Content "$feed/site-requests.txt" -Raw
    Test-CrewRoute 'stable' 'available' $true
    if ($siteCalls -ne (Get-Content "$feed/site-requests.txt" -Raw)) {throw 'site cooldown ignored'}
    Rename-Item -LiteralPath "$feed/site-limited" -NewName 'site-limited.done'
    Set-Content "$copy/ExtendedCrew-Update/site-retry.txt" '1'
    Rename-Item -LiteralPath "$feed/stable.json" -NewName 'stable.full'
    Test-CrewCheck 'bad-redirect' 'invalid'
    Rename-Item -LiteralPath "$feed/stable.full" -NewName 'stable.json'
    if ($SimulateZipFailure) { Set-Content "$feed/zip-offline" 'test' }
    $beforeMenu=(Get-Content "$feed/requests.txt" -Raw).Length
    Rename-Item -LiteralPath "$copy/ExtendedCrew.cabin-test" -NewName 'ExtendedCrew.update-test'
    Invoke-CrewProbe 'menu'
    $state='waiting'
    for ($i=0; $i -lt 40 -and $state -eq 'waiting'; $i++) {
        Start-Sleep -Milliseconds 250
        try {
            $reader = [IO.StreamReader]::new([IO.File]::Open($status,'Open','Read','ReadWrite, Delete'))
            try { $null=$reader.ReadLine(); $state=$reader.ReadLine() } finally { $reader.Dispose() }
        } catch [IO.IOException] { continue }
    }
    if ($state -ne 'installed') { throw "Worker did not install ($state)." }
    if ((Get-Content "$feed/requests.txt" -Raw).Length -ne ($beforeMenu+[int]$SimulateZipFailure.IsPresent)) { throw 'Unexpected GitHub requests during update' }
    Write-Host "PASS game download, ZIP failover=$SimulateZipFailure"
    foreach ($file in 'ExtendedCrew.Updater.exe','MaydayMods/ExtendedCrew.dll') {
        if ((Get-FileHash "$copy/$file").Hash -ne (Get-FileHash "$work/package/payload/$file").Hash) { throw "Incorrect $file" }
    }
    if ((Get-FileHash "$copy/ExtendedCrew.Uninstall.exe").Hash -ne (Get-FileHash "$copy/ExtendedCrew.Updater.exe").Hash) { throw 'Stale uninstaller' }
    Write-Host 'PASS uninstaller updated with helper'
    Rename-Item -LiteralPath "$copy/ExtendedCrew.update-test" -NewName 'ExtendedCrew.restart-test'
    Set-Content "$copy/ExtendedCrew.cfg" @('# keep comment','maxPlayers=8')
    Invoke-CrewProbe 'restart'
    if (!(Select-String -LiteralPath "$copy/ExtendedCrew.log" -SimpleMatch -Pattern "READY $next") -or
        !(Select-String -LiteralPath "$work/restart.txt" -SimpleMatch -Pattern 'status installed')) {
        throw 'Update was not acknowledged after restart.'
    }
    Write-Host "PASS offline $v -> $next and restart"
    $assembly=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes("$copy/ExtendedCrew.Uninstall.exe"))
    $maint=$assembly.GetType('ExtendedCrew.Maintenance',$true)
    $flags=[Reflection.BindingFlags]'Static,NonPublic'
    $key=$maint.GetMethod('Key',$flags).Invoke($null,@($copy.psobject.BaseObject))
    if ([Microsoft.Win32.Registry]::GetValue("HKEY_CURRENT_USER\$key",'DisplayVersion','') -ne $next) { throw 'Stale version in Windows' }
    $maint.GetMethod('Remove',$flags).Invoke($null,@($copy.psobject.BaseObject,[IO.File]::ReadAllBytes("$copy/ExtendedCrew.Uninstall.exe"),$true))
    if ((Test-Path "$copy/ExtendedCrew.Uninstall.exe") -or !(Test-Path "$copy/MaydayMods/SmokeProbe.dll") -or [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($key)) {throw 'post-update removal failed'}
    Write-Host 'PASS Windows version and removal after upgrade'
} finally {
    if (Test-Path "$copy/ExtendedCrew.test-only") {
        $hash=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes([IO.Path]::GetFullPath($copy).ToUpperInvariant()))).ToLowerInvariant()
        $testKey="Software\Microsoft\Windows\CurrentVersion\Uninstall\ExtendedCrew-$hash"
        if ([Microsoft.Win32.Registry]::GetValue("HKEY_CURRENT_USER\$testKey",'InstallLocation','') -eq [IO.Path]::GetFullPath($copy)) { [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKey($testKey,$false) }
    }
    Pop-Location
    Write-Host "Fixture: $work"
}
