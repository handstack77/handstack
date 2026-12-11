#!/bin/bash

set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$SCRIPT_DIR"

ALLOW_UNSIGNED=""
if [ "${1:-}" = "--allow-unsigned" ]; then
  ALLOW_UNSIGNED="--allow-unsigned"
fi

ASSEMBLIES_DIR="3.Infrastructure/Assemblies"
STAGING_DIR="$(mktemp -d "${TMPDIR:-/tmp}/handstack-assemblies.XXXXXX")"
SIGNING_ENABLED=0

cleanup() {
  local exit_code=$?
  if [ "$SIGNING_ENABLED" -eq 1 ]; then
    echo "Reverting assembly signing to False..."
    node signassembly.js false || echo "WARNING: 서명 원복에 실패했습니다. git status 로 3.Infrastructure/*/*.csproj 의 SignAssembly 값을 확인하세요."
  fi
  rm -rf "$STAGING_DIR"
  exit "$exit_code"
}
trap cleanup EXIT

echo "Enabling assembly signing for build..."
SIGNING_ENABLED=1
node signassembly.js true $ALLOW_UNSIGNED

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
