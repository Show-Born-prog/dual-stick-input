$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$env:DOTNET_CLI_HOME=Join-Path $root '.dotnet-cli'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_NOLOGO='1'
$dotnetCommand=Get-Command dotnet -CommandType Application -ErrorAction SilentlyContinue
$dotnetPath=if($dotnetCommand){$dotnetCommand.Source}else{Join-Path $env:ProgramFiles 'dotnet/dotnet.exe'}
Push-Location $root
try {
    foreach($project in @('tests/DualStick.Core.Checks','tests/DualStick.Runtime.Checks')) {
        & $dotnetPath run --project $project --configuration Release
        if($LASTEXITCODE -ne 0){throw "$project failed (exit $LASTEXITCODE)."}
    }
    & $dotnetPath build tests/DualStick.Windows.Checks --configuration Release
    if($LASTEXITCODE -ne 0){throw "Windows build failed (exit $LASTEXITCODE)."}
    Write-Output 'Core/Runtime checks and Windows build passed. Run DualStick.Windows.Checks.exe on an interactive desktop for native smoke tests.'
} finally { Pop-Location }
