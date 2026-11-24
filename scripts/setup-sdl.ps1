$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$dest = Join-Path $root 'third-party/SDL3'
New-Item -ItemType Directory -Force -Path $dest | Out-Null
$archive = Join-Path $dest 'SDL3-3.4.16-win32-x64.zip'
$url = 'https://github.com/libsdl-org/SDL/releases/download/release-3.4.16/SDL3-3.4.16-win32-x64.zip'
$expected = '4217944b4e51457af4a59c82d883f8443b3e65964b2acd8943484c492756c4b6'
if (-not (Test-Path -LiteralPath $archive)) { Invoke-WebRequest $url -OutFile $archive }
if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $expected) {
    throw 'SDL3 archive SHA256 mismatch. No files were extracted.'
}
Expand-Archive -LiteralPath $archive -DestinationPath $dest -Force
Write-Output "SDL3 3.4.16 verified: $expected"
Get-ChildItem -LiteralPath $dest
