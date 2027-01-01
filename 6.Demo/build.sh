#!/usr/bin/env bash
set -euo pipefail

cd "$(dirname "$0")"

if [[ -z "${HANDSTACK_HOME:-}" ]]; then
    echo "HANDSTACK_HOME이 없습니다. 저장소 루트에서 env.sh를 먼저 실행하세요." >&2
    exit 1
fi

modules=("$@")
if [[ ${#modules[@]} -eq 0 ]]; then
    for project in */*.csproj; do
        modules+=("$(dirname "$project")")
    done
fi

for module in "${modules[@]}"; do
    echo "Building $module..."
    dotnet build "$module/$module.csproj" -c Debug
done

echo "실행할 때 --modules에 추가하세요: $(IFS=,; echo "${modules[*]}")"
