<#
.SYNOPSIS
  Runs the Spacefarer scenarios inside the real dedicated server (SE Offline-Server, Magnetar), with this mod loaded.
  Exit code: 0 all passed, 1..99 failed scenarios, 100 the run itself failed.
.EXAMPLE
  pwsh -File tools\scenarios\Run-Scenarios.ps1
  pwsh -File tools\scenarios\Run-Scenarios.ps1 -Only BuffTablesDriveAPlayerBody -Keep
#>
param(
    [string[]] $Only = @(),
    [switch] $Keep,
    [int] $Timeout = 900
)
$ErrorActionPreference = 'Stop'
$repo = Resolve-Path "$PSScriptRoot\..\.."
$tool = Join-Path $env:USERPROFILE 'Projects\SE-Offline-Server'

foreach ($game in 'SpaceEngineers', 'SpaceEngineersDedicated', 'Interim', 'Legacy', 'MagnetarLegacy', 'MagnetarInterim') {
    if (Get-Process -Name $game -ErrorAction SilentlyContinue) {
        # Not Write-Error: with ErrorActionPreference Stop it would end the script with exit 1, not 100.
        [Console]::Error.WriteLine("$game is running. Close it before a scenario run (the run starts its own server).")
        exit 100
    }
}

function Build($project) {
    dotnet build $project -c Release -v quiet -nologo | Out-Host
    if ($LASTEXITCODE -ne 0) { [Console]::Error.WriteLine("Build failed: $project"); exit 100 }
}
Build (Join-Path $tool 'Driver\SEOfflineServer.csproj')
Build (Join-Path $repo 'tools\scenarios\Spacefarer.Scenarios.csproj')

# The scenarios read the shipped Data/Spacefarer/Gear.xml from here (Bodies.ShippedCatalog).
$env:SPACEFARER_REPO = $repo
$runArgs = @(
    'run',
    '--scenarios', (Join-Path $repo 'tools\scenarios\bin\Release\net48\Spacefarer.Scenarios.dll'),
    '--mod', $repo,
    '--set', 'GameMode=Survival',
    '--set', 'EnableSurvivalBuffs=true',
    '--timeout', $Timeout
)
# pwsh -File passes "-Only A,B" as one string, so split on commas too.
foreach ($name in @($Only -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ })) { $runArgs += '--only', $name }
if ($Keep) { $runArgs += '--keep' }

& (Join-Path $tool 'bin\Release\SEOfflineServer.exe') @runArgs
exit $LASTEXITCODE
