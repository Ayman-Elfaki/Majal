#!/usr/bin/env bash
set -euo pipefail

if ! command -v dotnet &>/dev/null; then
    echo "dotnet not found. Installing the latest stable SDK..."

    INSTALL_SCRIPT="/tmp/dotnet-install.sh"
    curl -sSL https://dot.net/v1/dotnet-install.sh -o "$INSTALL_SCRIPT"
    chmod +x "$INSTALL_SCRIPT"

    DOTNET_INSTALL_DIR="${HOME}/.dotnet"
    "$INSTALL_SCRIPT" --install-dir "$DOTNET_INSTALL_DIR" --channel LTS --no-path

    export PATH="$DOTNET_INSTALL_DIR:$PATH"
    echo "dotnet installed successfully: $(dotnet --version)"
else
    echo "dotnet found: $(dotnet --version)"
fi

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPOSITORY_ROOT="$(dirname "$SCRIPT_DIR")"
SOLUTION_PATH="${REPOSITORY_ROOT}/Majal.slnx"
PACKAGE_OUTPUT="${REPOSITORY_ROOT}/.artifacts"
ISOLATED_CACHE="${PACKAGE_OUTPUT}/nuget-cache"
NUGET_CONFIG="${REPOSITORY_ROOT}/NuGet.config"
SAMPLE_PROJECT="${REPOSITORY_ROOT}/samples/EShop/EShop.csproj"

rm -rf "$PACKAGE_OUTPUT"
mkdir -p "$PACKAGE_OUTPUT"

# Single-source pack: every project with <IsPackable>true</IsPackable> is packed automatically.
dotnet pack "$SOLUTION_PATH" -c Release -o "$PACKAGE_OUTPUT" --nologo

# Restore and build EShop against the freshly packed .nupkg files using an isolated cache so
# ~/.nuget/packages is never polluted during local alpha iteration.
dotnet restore "$SAMPLE_PROJECT" \
    --configfile "$NUGET_CONFIG" \
    --packages "$ISOLATED_CACHE" \
    -p:UsePackedMajal=true \
    --nologo

dotnet build "$SAMPLE_PROJECT" \
    -c Release \
    -p:UsePackedMajal=true \
    --no-restore \
    --nologo
