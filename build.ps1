param(
    [string]$GameDir = $env:NOBODY_GAME_DIR,
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($GameDir)) {
    throw 'Set NOBODY_GAME_DIR or pass -GameDir with the Nobody - The Turnaround installation directory.'
}

$gameRoot = (Resolve-Path -LiteralPath $GameDir -ErrorAction Stop).ProviderPath
if (-not (Test-Path -LiteralPath (Join-Path $gameRoot 'Nobody.exe') -PathType Leaf)) {
    throw "Nobody.exe was not found in $gameRoot."
}
if (-not (Test-Path -LiteralPath (Join-Path $gameRoot 'BepInEx/interop/Assembly-CSharp.dll') -PathType Leaf)) {
    throw 'Install BepInEx 6 IL2CPP and launch the game once to generate the interop assemblies.'
}

$tests = Join-Path $PSScriptRoot 'tests/DailyRecommendations.Tests/DailyRecommendations.Tests.csproj'
$plugin = Join-Path $PSScriptRoot 'src/NobodyMarketAdvisor/NobodyMarketAdvisor.csproj'
dotnet run --project $tests -c Release
if ($LASTEXITCODE -ne 0) { throw "Tests failed with exit code $LASTEXITCODE." }

dotnet build $plugin -c $Configuration "-p:GameDir=$gameRoot"
if ($LASTEXITCODE -ne 0) { throw "Plugin build failed with exit code $LASTEXITCODE." }
