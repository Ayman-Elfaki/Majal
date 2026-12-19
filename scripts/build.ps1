$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

$repositoryRoot = Split-Path -Parent $PSScriptRoot
$solutionPath = Join-Path $repositoryRoot 'Majal.slnx'
$packageOutput = Join-Path $repositoryRoot '.artifacts'
$isolatedCache = Join-Path $packageOutput 'nuget-cache'
$nugetConfig = Join-Path $repositoryRoot 'NuGet.config'
$sampleProject = Join-Path $repositoryRoot 'samples/EShop/EShop.csproj'

if (Test-Path $packageOutput) {
    Remove-Item $packageOutput -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $packageOutput | Out-Null

# Single-source pack: every project with <IsPackable>true</IsPackable> is packed automatically.
& dotnet pack $solutionPath -c Release -o $packageOutput --nologo
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

# Restore and build EShop against the freshly packed .nupkg files using an isolated cache so
# ~/.nuget/packages is never polluted during local alpha iteration.
& dotnet restore $sampleProject --configfile $nugetConfig --packages $isolatedCache -p:UsePackedMajal=true --nologo
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

& dotnet build $sampleProject -c Release -p:UsePackedMajal=true --no-restore --nologo
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
