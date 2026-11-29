$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$env:DOTNET_CLI_HOME=Join-Path $root '.dotnet-cli'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_NOLOGO='1'
$dotnetCommand=Get-Command dotnet -CommandType Application -ErrorAction SilentlyContinue
$dotnetPath=if($dotnetCommand){$dotnetCommand.Source}else{Join-Path $env:ProgramFiles 'dotnet/dotnet.exe'}
Push-Location $root
try {
    # Action controls use WPF's keyboard-navigation adorner. A focus trigger also fires after mouse clicks.
    $actionTypes = @('Button','RepeatButton','ToggleButton','RadioButton','CheckBox','TabItem','ComboBox','Hyperlink','Slider','MenuItem','ListBoxItem','ComboBoxItem')
    foreach ($file in Get-ChildItem 'src/DualStick.Windows' -Filter '*.xaml' -Recurse -File) {
        [xml]$markup = Get-Content -LiteralPath $file.FullName -Raw -Encoding utf8
        foreach ($rule in $markup.SelectNodes('//*[@Property or @Binding]')) {
            if ($rule.LocalName -notin @('Trigger','DataTrigger','Condition')) { continue }
            if ("$($rule.Property) $($rule.Binding)" -notmatch '\b(IsKeyboardFocused|IsKeyboardFocusWithin|IsFocused)\b') { continue }
            $owner = $rule.SelectSingleNode('ancestor::*[@TargetType][1]')
            if ($owner -and ($owner.TargetType -replace '^\{x:Type (.+)\}$','$1') -in $actionTypes) {
                throw "$($file.Name): use FocusVisualStyle for keyboard feedback on $($owner.TargetType)."
            }
        }
    }
    foreach($project in @('tests/DualStick.Core.Checks','tests/DualStick.Runtime.Checks')) {
        & $dotnetPath run --project $project --configuration Release
        if($LASTEXITCODE -ne 0){throw "$project failed (exit $LASTEXITCODE)."}
    }
    & $dotnetPath build tests/DualStick.Windows.Checks --configuration Release
    if($LASTEXITCODE -ne 0){throw "Windows build failed (exit $LASTEXITCODE)."}
    Write-Output 'Core/Runtime checks and Windows build passed. Run DualStick.Windows.Checks.exe on an interactive desktop for native smoke tests.'
} finally { Pop-Location }
