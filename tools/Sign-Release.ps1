#requires -Version 7.0
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$changes = git -C $root status --porcelain --untracked-files=all
if ($LASTEXITCODE -or $changes) { throw 'Sign only a clean version tag.' }
& "$root/tests/Test-Release.ps1"
$keyPath = Join-Path $env:LOCALAPPDATA 'ExtendedCrewPublisher\release-key.dpapi'
$private = [Security.Cryptography.ProtectedData]::Unprotect(
    [IO.File]::ReadAllBytes($keyPath),$null,[Security.Cryptography.DataProtectionScope]::CurrentUser)
$rsa = [Security.Cryptography.RSA]::Create()
try {
    $used = 0
    $rsa.ImportPkcs8PrivateKey($private,[ref]$used)
    $public = (Get-Content "$root/Updater/Publisher.xml" -Raw -Encoding utf8).Trim()
    if ($rsa.ToXmlString($false) -cne $public) { throw 'Publisher key mismatch.' }
    $data = [IO.File]::ReadAllBytes("$root/dist/update.json")
    $sha = [Security.Cryptography.HashAlgorithmName]::SHA256
    $pad = [Security.Cryptography.RSASignaturePadding]::Pkcs1
    $signature = $rsa.SignData($data,$sha,$pad)
    if (!$rsa.VerifyData($data,$signature,$sha,$pad)) { throw 'Signature failed verification.' }
    [IO.File]::WriteAllBytes("$root/dist/update.json.sig",$signature)
    Write-Host 'Signed dist/update.json. Upload update.json.sig alongside the exact original JSON bytes.'
} finally {
    [Array]::Clear($private,0,$private.Length)
    $rsa.Dispose()
}
