#!/usr/bin/env bash
# Packs everything, then builds and tests the samples against the packages, as an application would use them.
set -euo pipefail

cd "$(dirname "${BASH_SOURCE[0]}")/.."

if ! command -v dotnet &>/dev/null; then
    echo "dotnet not found. Installing the SDK that global.json asks for..."
    INSTALL_SCRIPT="$(mktemp)"
    curl -sSL https://dot.net/v1/dotnet-install.sh -o "$INSTALL_SCRIPT"
    export DOTNET_INSTALL_DIR="${HOME}/.dotnet"
    bash "$INSTALL_SCRIPT" --install-dir "$DOTNET_INSTALL_DIR" --jsonfile global.json --no-path
    export PATH="$DOTNET_INSTALL_DIR:$PATH"
fi
echo "dotnet $(dotnet --version)"

PACKAGE_OUTPUT="$PWD/.artifacts/packages"
rm -rf "$PACKAGE_OUTPUT"
mkdir -p "$PACKAGE_OUTPUT"

# Every project with <IsPackable>true</IsPackable> is packed.
dotnet pack Majal.slnx -c Release -o "$PACKAGE_OUTPUT" --nologo

# A cache of its own: ~/.nuget/packages would keep the first package it sees of a version.
for sample in samples/EShop.Tests/EShop.Tests.csproj samples/Lookups/Lookups.csproj; do
    dotnet restore "$sample" --packages "$PACKAGE_OUTPUT/nuget-cache" -p:UsePackedMajal=true -p:RestoreAdditionalProjectSources="$PACKAGE_OUTPUT" --nologo
done

dotnet test samples/EShop.Tests/EShop.Tests.csproj -c Release -p:UsePackedMajal=true --no-restore --nologo
dotnet build samples/Lookups/Lookups.csproj -c Release -p:UsePackedMajal=true --no-restore --nologo
