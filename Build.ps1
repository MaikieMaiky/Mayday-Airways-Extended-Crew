#requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$GameDir,
    [switch]$Release
)
$ErrorActionPreference = 'Stop'
$GameDir = (Resolve-Path -LiteralPath $GameDir).Path
Push-Location $PSScriptRoot
try {
    $info = ([xml](Get-Content Release.props -Raw -Encoding utf8)).Project.PropertyGroup
    $version = $info.Version
    if ($version -notmatch '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$' -or
        $info.ReleaseChannel -notin 'preview','stable') { throw 'Invalid Release.props' }
    if ($version -eq '3.0.0') { throw 'Retired version number. Check Release.props.' }
    $tag = "v$version"
    $dir = Join-Path $PSScriptRoot 'dist'
    $out = Join-Path $dir 'local'
    if ($Release) {
        if ($info.PagesHost -cnotmatch '^[a-z0-9][a-z0-9-]{0,61}[a-z0-9][.]pages[.]dev$') { throw 'Confirm the production Cloudflare Pages hostname before publishing.' }
        $commit = git rev-parse --verify HEAD
        if ($LASTEXITCODE -or $commit -notmatch '^[a-f0-9]{40}$') { throw 'Release requires a Git checkout.' }
        $tagCommit = git rev-parse --verify "refs/tags/$tag^{commit}"
        if ($LASTEXITCODE -or $tagCommit -ne $commit) { throw "Check out the release tag $tag first." }
        $changes = git status --porcelain --untracked-files=all
        if ($LASTEXITCODE -or $changes) { throw 'Release requires a clean working tree.' }
        $out = $dir
    }
    $assembly = Join-Path $GameDir 'MaydayAirways_Data\Managed\Assembly-CSharp.dll'
    if ((Get-FileHash -LiteralPath $assembly).Hash -ne $info.GameAssemblySha256) {
        throw "Expected game $($info.SupportedGameVersion), Steam build $($info.SteamBuild)"
    }
    if (!(Get-Content MorePlayer/DoorstopEntrypoint.cs -Raw).Contains('Application.version != "' + $info.SupportedGameVersion + '"')) {
        throw 'Check the runtime version gate against Release.props.'
    }
    # Source Link changes per commit. The 0.2.0 updater compares shared files byte for byte.
    $loader = 'MaydayModLoader/release-1.0.0/MaydayModLoader.dll'
    if ((Get-FileHash -LiteralPath $loader).Hash -ne '449AFB5CB37DC9FDEE5CECAE1FB28B86425D2F52ECAD8786F680D548460134D8' -or
        (Get-FileHash -LiteralPath 'MaydayModLoader/Entrypoint.cs').Hash -ne '662195AC792C306D621137F3142132EDD6EA543E1F1C308094BD6900CDBAD410') {
        throw 'Shared loader or its source changed. Review loader migration before packaging.'
    }
    foreach ($project in 'MorePlayer','Updater') {
        dotnet build $project -c Release --nologo "-p:GameDir=$GameDir"
        if ($LASTEXITCODE) { throw "Failed to build $project" }
    }
    $dll = Join-Path $PSScriptRoot 'MorePlayer\bin\ExtendedCrew.dll'
    if ([Reflection.AssemblyName]::GetAssemblyName($dll).Version.ToString(3) -ne $version) { throw 'Wrong DLL version.' }
    [void][IO.Directory]::CreateDirectory($out)
    $deps = Join-Path $dir 'deps'
    [void][IO.Directory]::CreateDirectory($deps)
    $base = 'https://github.com/NeighTools/UnityDoorstop/releases/download/v4.5.0'
    $archives = @(
        @('doorstop.zip',"$base/doorstop_win_release_4.5.0.zip",'7BB953E8D883C8BDE76CED96F6D0E45660AD6E0151880D8AB5856BF4F532B147'),
        @('UnityDoorstop-4.5.0-source.zip','https://codeload.github.com/NeighTools/UnityDoorstop/zip/refs/tags/v4.5.0','7F0C963104AA08BF5FEFEF8FF85E7FECD8306838F5AF3101487D9DB4E9188D63')
    )
    foreach ($entry in $archives) {
        $file = Join-Path $deps $entry[0]
        if (!(Test-Path -LiteralPath $file)) { Invoke-WebRequest -Uri $entry[1] -OutFile $file }
        if ((Get-FileHash -LiteralPath $file).Hash -ne $entry[2]) { throw "Dependency hash mismatch: $file" }
    }
    Expand-Archive -LiteralPath "$deps\doorstop.zip" -DestinationPath "$deps\doorstop" -Force
    dotnet build Installer -c Release --nologo
    if ($LASTEXITCODE) { throw 'Installer build failed.' }
    $files = [ordered]@{
        'ExtendedCrew.Setup.exe' = 'Installer\bin\ExtendedCrew.Setup.exe'
        'payload/ExtendedCrew.Updater.exe' = 'Updater\bin\ExtendedCrew.Updater.exe'
        'payload/MaydayMods/ExtendedCrew.dll' = $dll
        'payload/MaydayModLoader.dll' = $loader
        'payload/doorstop_config.ini' = 'MaydayModLoader\doorstop_config.ini'
        'payload/winhttp.dll' = "$deps\doorstop\x64\winhttp.dll"
        'payload/.doorstop_version' = "$deps\doorstop\x64\.doorstop_version"
        'LICENSE-UnityDoorstop.txt' = 'MaydayModLoader\LICENSE-UnityDoorstop.txt'
        'UnityDoorstop-4.5.0-source.zip' = "$deps\UnityDoorstop-4.5.0-source.zip"
    }
    foreach ($doc in 'LICENSE','NOTICE.md','README.md','CHANGELOG.md','Release.props','Setup.ps1') {
        $files[$doc] = $doc
    }
    $name = "ExtendedCrew-$version-win-x64.zip"
    $zip = Join-Path $out $name
    $new = Join-Path $out ([guid]::NewGuid().ToString('N') + '.tmp')
    $archive = [IO.Compression.ZipFile]::Open($new,[IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($entry in $files.Keys) {
            $source = (Get-Item -LiteralPath $files[$entry]).FullName
            $item = $archive.CreateEntry($entry)
            $item.LastWriteTime = [DateTimeOffset]::new(2000,1,1,0,0,0,[TimeSpan]::Zero)
            $stream = $item.Open()
            try {
                $sourceStream = [IO.File]::OpenRead($source)
                try { $sourceStream.CopyTo($stream) } finally { $sourceStream.Dispose() }
            } finally { $stream.Dispose() }
        }
    } finally { $archive.Dispose() }
    Move-Item -LiteralPath $new -Destination $zip -Force
    $hash = (Get-FileHash -LiteralPath $zip).Hash.ToLowerInvariant()
    "$hash  $name" | Set-Content -LiteralPath "$zip.sha256" -Encoding ascii
    # The ZIP remains the updater payload. End users receive the self-contained
    # installer directly, so they never need to unpack a release archive.
    $setupName = "ExtendedCrew-Setup-v$version.exe"
    $setupPath = Join-Path $out $setupName
    Copy-Item -LiteralPath 'Installer\bin\ExtendedCrew.Setup.exe' -Destination $setupPath -Force
    $setupHash = (Get-FileHash -LiteralPath $setupPath).Hash.ToLowerInvariant()
    if (!$Release) { $commit = 'local' }
    # Local integration tests exercise the same manifest format as production.
    & {
        [ordered]@{
            schemaVersion = 1
            product = 'ExtendedCrew'
            version = $version
            channel = $info.ReleaseChannel
            tag = $tag
            commit = $commit
            notes = $info.ReleaseNotes
            platform = 'win-x64'
            game = [ordered]@{ appId = 5460910; version = $info.SupportedGameVersion
                steamBuild = [int]$info.SteamBuild; assemblySha256 = $info.GameAssemblySha256.ToLowerInvariant() }
            asset = [ordered]@{ name = $name; bytes = (Get-Item $zip).Length; sha256 = $hash }
            installer = [ordered]@{ name = $setupName; bytes = (Get-Item $setupPath).Length; sha256 = $setupHash }
        } | ConvertTo-Json -Depth 4 | Set-Content (Join-Path $out 'update.json') -Encoding utf8
    }
    Write-Host "$zip  $hash"
    Write-Host "$setupPath  $setupHash"
} finally { Pop-Location }
