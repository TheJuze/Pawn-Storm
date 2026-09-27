#!/usr/bin/env bash
# Recompiles, then runs Unity EditMode tests through the unity CLI and prints only the summary and failures.
# Refuses to run tests when compilation failed (results would come from a stale assembly).
# Usage: tools/ai/unity-tests.sh [assembly]   (default: PawnStorm.Core.Tests)
# Full JSON result: Temp/ai/tests.json
set -uo pipefail
ASM="${1:-PawnStorm.Core.Tests}"
ROOT="$(git rev-parse --show-toplevel)"
mkdir -p "$ROOT/Temp/ai"
OUT="$ROOT/Temp/ai/tests.json"
cd "$ROOT"

unity command clear_console > /dev/null 2>&1
unity command recompile > /dev/null 2>&1
STATUS=""
for _ in $(seq 1 150); do
  STATUS="$(unity command recompile_status 2>&1)"
  echo "$STATUS" | grep -q '"completed"\|"up_to_date"' && break
  sleep 2
done
if echo "$STATUS" | grep -q '"failed":true'; then
  echo "COMPILATION FAILED - tests not run:"
  echo "$STATUS" | grep -o '"errors":\[.*\]' | sed 's/","/"\n"/g'
  exit 1
fi
# Fail closed: only a finished, error-free compile lets the tests run.
if ! echo "$STATUS" | grep -q '"completed"\|"up_to_date"' || ! echo "$STATUS" | grep -q '"failed":false'; then
  echo "COMPILATION STATUS UNKNOWN (timeout or Editor unreachable) - tests not run:"
  echo "$STATUS" | tail -5
  exit 1
fi
unity command console --level warn --tail 50 2>&1 | grep -o '"message":"[^"]*' | sed 's/"message":"/console: /' | head -20

unity command run_tests --timeout 600 -- --mode editor --filter "$ASM" --filter_type assembly > "$OUT" 2>&1
grep -o '"Summary":{[^}]*}' "$OUT" || { tail -c 2000 "$OUT"; exit 1; }
# One line per failed test: name + message.
grep -o '{"FullName":"[^"]*","Status":"Failed"[^}]*}' "$OUT" | sed -E 's/"StackTrace":.*//' | head -40
grep -q '"Failed":0' "$OUT"
