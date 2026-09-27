#!/usr/bin/env bash
# Runs Unity EditMode tests through the unity CLI and prints only the summary and failures.
# Usage: tools/ai/unity-tests.sh [assembly]   (default: PawnStorm.Core.Tests)
# Full JSON result: Temp/ai/tests.json
set -uo pipefail
ASM="${1:-PawnStorm.Core.Tests}"
ROOT="$(git rev-parse --show-toplevel)"
mkdir -p "$ROOT/Temp/ai"
OUT="$ROOT/Temp/ai/tests.json"
cd "$ROOT"
unity command run_tests --timeout 600 -- --mode editor --filter "$ASM" --filter_type assembly > "$OUT" 2>&1
grep -o '"Summary":{[^}]*}' "$OUT" || { tail -c 2000 "$OUT"; exit 1; }
# One line per failed test: name + message.
grep -o '{"FullName":"[^"]*","Status":"Failed"[^}]*}' "$OUT" | sed -E 's/"StackTrace":.*//' | head -40
grep -q '"Failed":0' "$OUT"
