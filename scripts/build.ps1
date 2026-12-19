$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

$repositoryRoot = Split-Path -Parent $PSScriptRoot
$packageOutput = Join-Path $repositoryRoot '.artifacts'
$packageProjects = @(
    'src/Majal.Abstractions/Majal.Abstractions.csproj',
    'src/Majal.Generators/Majal.Generators.csproj',
    'src/Majal/Majal.csproj',
    'src/Majal.Modularity/Majal.Modularity.csproj',
    'src/Majal.EntityFrameworkCore/Majal.EntityFrameworkCore.csproj',
    'src/Majal.AspNetCore/Majal.AspNetCore.csproj',
    'src/Majal.DataProtection/Majal.DataProtection.csproj'
)
$sampleProjects = @(
    'samples/EShop/EShop.csproj'
)

New-Item -ItemType Directory -Force -Path $packageOutput | Out-Null

foreach ($project in $packageProjects) {
    & dotnet pack (Join-Path $repositoryRoot $project) -c Release -o $packageOutput --nologo
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

# NOTE: NuGet's global-packages cache treats a given package id+version as immutable once extracted, so
# repacking the same $(PackageVersion) during local iteration won't be picked up by --force/--no-cache on
# restore below (those flags only bypass the HTTP/remote-feed cache, not ~/.nuget/packages). If a sample
# build seems to be using a stale generator, clear that cache manually, e.g.:
#   dotnet nuget locals global-packages --clear
# (clearing it from within this script was tried and made the very next restore fail in stranger ways than
# the staleness it was meant to fix, so it's left as a manual step instead.)

foreach ($project in $sampleProjects) {
    $sampleProject = Join-Path $repositoryRoot $project
    $nugetConfig = Join-Path $repositoryRoot 'NuGet.config'
    $restoreArgs = @('restore', $sampleProject, '--configfile', $nugetConfig, '--force', '--no-cache', '--nologo')
    & dotnet @restoreArgs
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    $buildArgs = @('build', $sampleProject, '-c', 'Release', '--no-restore', '--nologo')
    & dotnet @buildArgs
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}
