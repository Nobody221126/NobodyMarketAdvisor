param([string]$GameDir = $env:NOBODY_GAME_DIR)

$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'build.ps1') -GameDir $GameDir -Configuration Release

$source = Join-Path $PSScriptRoot 'src/NobodyMarketAdvisor'
$project = [xml](Get-Content -LiteralPath (Join-Path $source 'NobodyMarketAdvisor.csproj') -Raw)
$version = [string]$project.Project.PropertyGroup.Version
if ($version -cnotmatch '^\d+\.\d+\.\d+$') { throw "Invalid package version: $version" }

$plugin = Join-Path $source 'bin/Release/net6.0/NobodyMarketAdvisor.dll'
$dist = Join-Path $PSScriptRoot 'dist'
[IO.Directory]::CreateDirectory($dist) | Out-Null
$archive = Join-Path $dist "Nobody-Market-Advisor-$version.zip"
$temporary = Join-Path $dist ('.package-' + [Guid]::NewGuid().ToString('N'))

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
try {
    $zip = [IO.Compression.ZipFile]::Open($temporary, [IO.Compression.ZipArchiveMode]::Create)
    try {
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
            $zip, $plugin, 'BepInEx/plugins/NobodyMarketAdvisor.dll', [IO.Compression.CompressionLevel]::Optimal
        ) | Out-Null
        foreach ($name in @('README.md', 'CHANGELOG.md', 'LICENSE', 'THIRD_PARTY_NOTICES.md')) {
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                $zip, (Join-Path $PSScriptRoot $name), $name, [IO.Compression.CompressionLevel]::Optimal
            ) | Out-Null
        }
    }
    finally { $zip.Dispose() }
    Move-Item -LiteralPath $temporary -Destination $archive -Force
}
finally {
    if (Test-Path -LiteralPath $temporary -PathType Leaf) { Remove-Item -LiteralPath $temporary }
}
Write-Output $archive
