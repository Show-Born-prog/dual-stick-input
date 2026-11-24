$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $env:DOTNET_CLI_HOME = Join-Path $PSScriptRoot '.dotnet-cli'
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_NOLOGO = '1'
    $dotnetCommand = Get-Command dotnet -CommandType Application -ErrorAction SilentlyContinue
    $dotnetPath = if ($dotnetCommand) { $dotnetCommand.Source } else {
        # A running terminal may still have the PATH from before the SDK installation.
        Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'
    }
    if (-not (Test-Path -LiteralPath $dotnetPath -PathType Leaf)) {
        throw '.NET 10 SDK is required. This script does not download or install software.'
    }
    & $dotnetPath run --project tests/DualStick.Core.Checks/DualStick.Core.Checks.csproj --configuration Release
    if ($LASTEXITCODE -ne 0) { throw "Core checks failed (exit $LASTEXITCODE)." }
} finally {
    Pop-Location
}
