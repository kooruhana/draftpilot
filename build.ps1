param([switch]$Check, [switch]$Live, [switch]$WindowCheck)

$ErrorActionPreference = 'Stop'

$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319'
$outputDir = Join-Path $PSScriptRoot 'out'
$releaseDir = Join-Path $PSScriptRoot 'release'
$exe = Join-Path $outputDir 'DraftPilot.exe'
New-Item -ItemType Directory -Path $outputDir, $releaseDir -Force | Out-Null

$sources = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs' | ForEach-Object FullName)
$sdkLine = @(dotnet --list-sdks)[-1]
if ($sdkLine -notmatch '^(\S+)\s+\[(.*)\]$') { throw 'A .NET SDK is required to build DraftPilot.' }
$compiler = Join-Path $Matches[2] "$($Matches[1])\Roslyn\bincore\csc.dll"
$references = @('mscorlib', 'System', 'System.Core', 'System.Drawing', 'System.Windows.Forms', 'System.Net.Http', 'System.Web.Extensions') |
    ForEach-Object { "/reference:$framework\$_.dll" }
$catalog = Join-Path $PSScriptRoot 'src\champions.tsv'
$art = Join-Path $PSScriptRoot 'src\ChampionArt.resources'
$appIcon = Join-Path $PSScriptRoot 'src\DraftPilot.ico'
& dotnet exec $compiler "/win32icon:$appIcon" "/resource:$catalog,DraftPilot.champions.tsv" "/resource:$art,DraftPilot.ChampionArt.resources" /nologo /nostdlib+ /target:winexe /platform:anycpu /optimize+ /warnaserror /codepage:65001 "/out:$exe" $references $sources
if ($LASTEXITCODE -ne 0) { throw 'DraftPilot compilation failed.' }

$config = Join-Path $outputDir 'DraftPilot.exe.config'
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'src\App.config') -Destination $config -Force
$files = @($exe, $config, (Join-Path $PSScriptRoot 'README.md'))
if ($Check -or $Live -or $WindowCheck) {
    $checks = Join-Path $outputDir 'Checks.exe'
    $testSources = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'tests') -Filter '*.cs' | ForEach-Object FullName)
    & dotnet exec $compiler /nologo /nostdlib+ /target:exe /main:Checks "/win32icon:$appIcon" /warnaserror /codepage:65001 "/out:$checks" "/resource:$catalog,DraftPilot.champions.tsv" "/resource:$art,DraftPilot.ChampionArt.resources" $references $sources $testSources
    if ($LASTEXITCODE -ne 0) { throw 'Check compilation failed.' }
    Copy-Item -LiteralPath $config -Destination "$checks.config" -Force
    $options = @()
    if ($Live) { $options += '--live' }
    if ($WindowCheck) { $options += '--window' }
    & $checks @options
    if ($LASTEXITCODE -ne 0) { throw 'Checks failed.' }
}
$package = Join-Path $releaseDir 'DraftPilot-OPGG-Personal.zip'
Compress-Archive -LiteralPath $files -DestinationPath $package -Force
Move-Item -LiteralPath $package -Destination (Join-Path $releaseDir 'DraftPilot-Windows.zip') -Force
