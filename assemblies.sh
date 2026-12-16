#!/bin/bash

set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$SCRIPT_DIR"

ASSEMBLIES_DIR="3.Infrastructure/Assemblies"
STAGING_DIR="$(mktemp -d "${TMPDIR:-/tmp}/handstack-assemblies.XXXXXX")"

cleanup() {
  local exit_code=$?
  rm -rf "$STAGING_DIR"
  exit "$exit_code"
}
trap cleanup EXIT

# Infrastructure 프로젝트들 빌드/퍼블리시 (전부 성공했을 때만 Assemblies를 교체)
dotnet build --configuration Debug 3.Infrastructure/HandStack.Core/HandStack.Core.csproj --output "$STAGING_DIR/Debug"
dotnet build --configuration Debug 3.Infrastructure/HandStack.Data/HandStack.Data.csproj --output "$STAGING_DIR/Debug"
dotnet build --configuration Debug 3.Infrastructure/HandStack.Web/HandStack.Web.csproj --output "$STAGING_DIR/Debug"
dotnet build --configuration Release 3.Infrastructure/HandStack.Core/HandStack.Core.csproj --output "$STAGING_DIR/Release"
dotnet build --configuration Release 3.Infrastructure/HandStack.Data/HandStack.Data.csproj --output "$STAGING_DIR/Release"
dotnet build --configuration Release 3.Infrastructure/HandStack.Web/HandStack.Web.csproj --output "$STAGING_DIR/Release"

rm -rf "$ASSEMBLIES_DIR"
mkdir -p "$ASSEMBLIES_DIR"
cp -R "$STAGING_DIR/Debug" "$ASSEMBLIES_DIR/Debug"
cp -R "$STAGING_DIR/Release" "$ASSEMBLIES_DIR/Release"
