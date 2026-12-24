#requires -Version 5.1
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$GameDir,
    [switch]$Uninstall,
    [switch]$ResetSettings
)
$ErrorActionPreference = 'Stop'
if ($ResetSettings -and !$Uninstall) { throw 'Use -ResetSettings only with -Uninstall.' }
$game = (Resolve-Path -LiteralPath $GameDir).Path
# Use the same file checks, rollback and Windows registration as the interactive installer.
$assembly = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Join-Path $PSScriptRoot 'ExtendedCrew.Setup.exe')))
$package = $assembly.GetType('ExtendedCrew.Setup.Package',$true)
$flags = [Reflection.BindingFlags]'Static,NonPublic'
if (!$Uninstall) {
    foreach ($file in $package.GetField('Files',$flags).GetValue($null)) {
        $path = Join-Path $PSScriptRoot "payload/$file"
        $expected = $package.GetMethod('Bytes',$flags).Invoke($null,@($file))
        $memory = [IO.MemoryStream]::new($expected)
        try {
            if ((Get-FileHash -LiteralPath $path).Hash -ne (Get-FileHash -InputStream $memory).Hash) {
                throw "Package mismatch: $file"
            }
        } finally { $memory.Dispose() }
    }
}
$package.GetMethod('Change',$flags).Invoke($null,@($game.psobject.BaseObject,$Uninstall.IsPresent,(!$ResetSettings)))
