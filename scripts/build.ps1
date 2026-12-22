# Packs everything, then builds and tests the samples against the packages, as an application would use them.
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

$repositoryRoot = Split-Path -Parent $PSScriptRoot
$packageOutput = Join-Path $repositoryRoot '.artifacts/packages'

if (Test-Path $packageOutput) {
    Remove-Item $packageOutput -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $packageOutput | Out-Null

# Every project with <IsPackable>true</IsPackable> is packed.
& dotnet pack (Join-Path $repositoryRoot 'Majal.slnx') -c Release -o $packageOutput --nologo

# A cache of its own: ~/.nuget/packages would keep the first package it sees of a version.
$packed = @('-c', 'Release', '-p:UsePackedMajal=true', '--no-restore', '--nologo')
foreach ($sample in 'samples/EShop.Tests/EShop.Tests.csproj', 'samples/Lookups/Lookups.csproj') {
    & dotnet restore (Join-Path $repositoryRoot $sample) --packages (Join-Path $packageOutput 'nuget-cache') -p:UsePackedMajal=true "-p:RestoreAdditionalProjectSources=$packageOutput" --nologo
}

& dotnet test (Join-Path $repositoryRoot 'samples/EShop.Tests/EShop.Tests.csproj') @packed
& dotnet build (Join-Path $repositoryRoot 'samples/Lookups/Lookups.csproj') @packed
