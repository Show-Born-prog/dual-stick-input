$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$project = Join-Path $root 'src/DualStick.Windows/DualStick.Windows.csproj'
$version = ([xml](Get-Content $project -Raw)).Project.PropertyGroup.Version
$releaseDir = Join-Path $root 'artifacts/releases'
$packageName = "DualStickInput-v$version-windows-x64"
$archive = Join-Path $releaseDir "$packageName.zip"
if (Test-Path -LiteralPath $archive) { throw "Archive already exists: $archive" }

$work = Join-Path $root ("artifacts/package-work/" + [Guid]::NewGuid().ToString('N'))
$stage = Join-Path $work $packageName
$env:DOTNET_CLI_HOME = Join-Path $root '.dotnet-cli'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
if ((Get-FileHash (Join-Path $root 'third-party/SDL3/SDL3.dll')).Hash -ne
    '1F98969319302A100931F4385E5918A0BD53AB07773040682D22E7EDB54858C0') { throw 'SDL3.dll hash mismatch' }
& dotnet publish $project -c Release -r win-x64 --self-contained true -o $stage -p:DebugType=None -p:DebugSymbols=false -p:IncludeSourceRevisionInInformationalVersion=false
if ($LASTEXITCODE -ne 0) { throw 'Release publish failed' }

$notices = New-Item -Path (Join-Path $stage 'licenses') -ItemType Directory
$assets = Get-Content (Join-Path $root 'src/DualStick.Windows/obj/project.assets.json') -Raw | ConvertFrom-Json
$runtime = Get-Content (Join-Path $stage 'DualStickInput.runtimeconfig.json') -Raw | ConvertFrom-Json
foreach ($framework in $runtime.runtimeOptions.includedFrameworks) {
    $package = $framework.name.ToLowerInvariant() + '.runtime.win-x64'
    $relative = "$package/$($framework.version)"
    $pack = $assets.packageFolders.psobject.Properties.Name | ForEach-Object { Join-Path $_ $relative } |
        Where-Object { Test-Path -LiteralPath $_ -PathType Container } | Select-Object -First 1
    if (!$pack) { throw "Missing restored runtime pack: $relative" }
    $license = Get-ChildItem -LiteralPath $pack -File | Where-Object { $_.Name -in 'LICENSE','LICENSE.txt' } | Select-Object -First 1
    if (!$license) { throw "Missing runtime license: $relative" }
    Copy-Item -LiteralPath $license.FullName -Destination (Join-Path $notices.FullName "$($framework.name)-LICENSE.txt")
    foreach ($notice in Get-ChildItem -LiteralPath $pack -Filter '*NOTICE*' -File) {
        Copy-Item -LiteralPath $notice.FullName -Destination (Join-Path $notices.FullName "$($framework.name)-$($notice.Name)")
    }
}
Copy-Item -LiteralPath (Join-Path $root 'third-party/dotnet/ThirdPartyNotices.txt') -Destination (Join-Path $notices.FullName 'Microsoft-ThirdPartyNotices.txt')
foreach ($file in 'LICENSE','THIRD-PARTY-NOTICES.md') {
    Copy-Item -LiteralPath (Join-Path $root $file) -Destination $stage
}
Copy-Item -LiteralPath (Join-Path $root 'docs/quick-start.txt') -Destination (Join-Path $stage 'README.txt')
New-Item -Path $releaseDir -ItemType Directory -Force | Out-Null
Add-Type -AssemblyName System.IO.Compression.FileSystem
$temporary = Join-Path $work "$packageName.zip"
[IO.Compression.ZipFile]::CreateFromDirectory($stage, $temporary, [IO.Compression.CompressionLevel]::Optimal, $true)
[IO.File]::Move($temporary, $archive)
Get-FileHash -Algorithm SHA256 -LiteralPath $archive | Format-List
