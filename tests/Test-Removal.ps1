#requires -Version 5.1
# Windows PowerShell, Window messages scoped to the disposable install's process only.
param([Parameter(Mandatory)][string]$GameDir)
$ErrorActionPreference='Stop'
if (Get-Process MaydayAirways -ErrorAction SilentlyContinue) { throw 'Exit the game before this test.' }
$root=Split-Path $PSScriptRoot
$version=([xml](Get-Content -LiteralPath "$root/Release.props" -Raw -Encoding UTF8)).Project.PropertyGroup.Version
$dir=Join-Path $root ('dist/removal-'+[guid]::NewGuid().ToString('N'))
$game=Join-Path $dir 'simulation'
$setup="$dir/package/Setup.ps1"
$exe=Join-Path $game 'ExtendedCrew.Uninstall.exe'
Expand-Archive -LiteralPath "$root/dist/local/ExtendedCrew-$version-win-x64.zip" -DestinationPath "$dir/package"
[void][IO.Directory]::CreateDirectory("$game/MaydayAirways_Data/Managed")
Copy-Item -LiteralPath "$GameDir/MaydayAirways_Data/Managed/Assembly-CSharp.dll" -Destination "$game/MaydayAirways_Data/Managed"
Set-Content -LiteralPath "$game/test-fixture.only" -Value 'test'
$source=Join-Path $dir 'WaitingGame.cs'
Set-Content $source 'using System.IO; class WaitingGame { static void Main(){ for(int i=0;i<600 && !File.Exists("exit.flag");i++)System.Threading.Thread.Sleep(100); }}'
& "$env:WINDIR/Microsoft.NET/Framework64/v4.0.30319/csc.exe" /nologo /target:exe "/out:$game/MaydayAirways.exe" $source
Remove-Item -LiteralPath $source
Add-Type -TypeDefinition @"
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
public static class CrewWindows {
    delegate bool Callback(IntPtr h,IntPtr arg);
    [DllImport("user32.dll")] static extern bool EnumThreadWindows(uint thread,Callback callback,IntPtr arg);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern bool PostMessage(IntPtr window,int message,IntPtr w,IntPtr l);
    public static IntPtr[] Windows(uint thread) {
        var all=new List<IntPtr>();
        EnumThreadWindows(thread,(h,arg)=>{ all.Add(h);return true; },IntPtr.Zero);
        return all.ToArray();
    }
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr h,Callback callback,IntPtr arg);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h,System.Text.StringBuilder b,int limit);
    public static string Title(IntPtr h){ var b=new System.Text.StringBuilder(256);GetWindowText(h,b,256);return b.ToString(); }
    public static bool Click(IntPtr h,string text) {
        bool clicked=false;
        EnumChildWindows(h,(child,arg)=>{
            if(Title(child)==text){clicked=PostMessage(child,245,IntPtr.Zero,IntPtr.Zero);return false;}
            return true;
        },IntPtr.Zero);
        return clicked;
    }
    public static void Close(IntPtr window) { PostMessage(window,16,IntPtr.Zero,IntPtr.Zero); }
}
"@
function Get-CrewWindows($process) {
    $process.Refresh()
    foreach($thread in $process.Threads){ [CrewWindows]::Windows($thread.Id) }
}
function Invoke-CrewDialogButton($process,[string]$caption) {
    for($i=0;$i -lt 70;$i++) {
        $process.Refresh()
        if ($process.HasExited) { throw 'Unexpected dialog exit' }
        foreach ($handle in Get-CrewWindows $process) {
            if ($process.Path -ne $exe) {throw 'Wrong dialog'}
            if ([CrewWindows]::Title($handle) -like '*Extended Crew*' -and [CrewWindows]::Click($handle,$caption)) {return}
        }
        Start-Sleep -Milliseconds 100
    }
    throw "Missing test button $caption"
}
try {
    & $setup -GameDir $game
    Set-Content -LiteralPath "$game/ExtendedCrew.cfg" -Value 'maxPlayers=7'
    Rename-Item -LiteralPath "$dir/package" -NewName 'detached'
    $dummy=Start-Process -FilePath "$game/MaydayAirways.exe" -WorkingDirectory $game -WindowStyle Hidden -PassThru
    foreach ($cancel in $true,$false) {
        $dialog=Start-Process -FilePath $exe -WorkingDirectory $game -WindowStyle Hidden -PassThru
        Invoke-CrewDialogButton $dialog ([string]::Concat([char[]](0x9000,0x51fa,0x6e38,0x620f,0x540e,0x5378,0x8f7d)))
        Start-Sleep -Milliseconds 1200
        if ($dialog.HasExited -or !(Test-Path "$game/MaydayMods/ExtendedCrew.dll") -or $dummy.HasExited) { throw 'Removed too early' }
        if ($cancel) {
            Invoke-CrewDialogButton $dialog ([string]::Concat([char[]](0x53d6,0x6d88)))
            if (!$dialog.WaitForExit(5000) -or !(Test-Path $exe)){throw 'Cancellation failed'}
            Write-Host 'PASS confirmed wait cancelled with files untouched'
        }
    }
    Set-Content "$game/exit.flag" 'exit'
    if (!$dummy.WaitForExit(5000)){throw 'Fixture did not exit'}
    for($i=0;$i -lt 70 -and (Test-Path "$game/winhttp.dll");$i++) { Start-Sleep -Milliseconds 100 }
    if ((Test-Path $exe) -or (Test-Path "$game/MaydayMods/ExtendedCrew.dll") -or (Test-Path "$game/winhttp.dll") -or (Get-Content "$game/ExtendedCrew.cfg") -ne 'maxPlayers=7'){throw 'Deferred removal failed'}
    Write-Host 'PASS standalone uninstaller moved itself and removed mod after exit without setup'
} finally {
    Set-Content "$game/exit.flag" 'exit'
    if ($dummy) { [void]$dummy.WaitForExit(3000) }
    if ($dialog -and !$dialog.HasExited -and $dialog.Path -eq $exe) {
        foreach ($handle in Get-CrewWindows $dialog) { [CrewWindows]::Close($handle) }
        if (!$dialog.WaitForExit(2500)) { $dialog.Kill();$dialog.WaitForExit() }
    }
    if (Test-Path $exe) { & "$dir/detached/Setup.ps1" -GameDir $game -Uninstall }
    Write-Host "Fixture: $dir"
}
