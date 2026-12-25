#!/usr/bin/env bash
# Public test path. No model or database unless PostgreSQL is explicitly requested.
set -euo pipefail
cd "$(dirname "$0")/../.."
case "${1:-}" in
  ""|--postgres) ;;
  *) echo "Usage: bash scripts/qa/check.sh [--postgres]" >&2; exit 2 ;;
esac
unset RUN_LIVE_TESTS MEMORY_LIVE_LLM_TESTS MEMORY_TEST_PG
dotnet restore LlmMemory.sln --locked-mode
dotnet build LlmMemory.sln -c Release --no-restore -m:4 -nodeReuse:false -p:UseSharedCompilation=false
dotnet src/Memory.Cli/bin/Release/net11.0/memory.dll demo --compare
if [[ "${1:-}" == --postgres ]]; then
  python3 scripts/qa/check-examples.py
  bash scripts/qa/with-postgres.sh dotnet test LlmMemory.sln -c Release --no-build -m:3
  bash scripts/qa/with-postgres.sh python3 scripts/qa/roundtrip.py
else
  dotnet test LlmMemory.sln -c Release --no-build -m:3
fi
