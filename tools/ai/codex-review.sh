#!/usr/bin/env bash
# Independent review of the current change by ChatGPT (Codex CLI), read-only.
# Usage: tools/ai/codex-review.sh "<task description>" [base-ref] [paths]
#   base-ref defaults to HEAD; paths (space-separated) limits the review to part of the tree,
#   e.g. "Assets/PawnStorm/Game Assets/PawnStorm/Editor". Output: Codex's final review on stdout,
#   also saved to Temp/ai/codex-review.md.
set -euo pipefail

TASK="${1:?usage: codex-review.sh \"<task>\" [base-ref] [paths]}"
BASE="${2:-HEAD}"
read -r -a PATHS <<< "${3:-Assets Packages ProjectSettings}"
ROOT="$(git rev-parse --show-toplevel)"
cd "$ROOT"

# Codex: prefer PATH, fall back to the newest binary bundled with the VS Code ChatGPT extension.
CODEX="$(command -v codex || true)"
if [ -z "$CODEX" ]; then
  CODEX="$(ls -d "$HOME"/.vscode/extensions/openai.chatgpt-*/bin/windows-x86_64/codex.exe 2>/dev/null | sort -V | tail -1 || true)"
fi
[ -n "$CODEX" ] || { echo "codex not found: install the ChatGPT VS Code extension or Codex CLI" >&2; exit 1; }

OUT_DIR="$ROOT/Temp/ai"
mkdir -p "$OUT_DIR"

# Collect the change: tracked diff vs base + new untracked files (Unity .meta excluded).
{
  if git rev-parse --verify -q "$BASE" >/dev/null; then
    git --no-pager diff "$BASE" -- "${PATHS[@]}" ':(exclude)*.meta'
  fi
  git ls-files --others --exclude-standard -- "${PATHS[@]}" \
    | { grep -v '\.meta$' || true; } \
    | while read -r f; do git --no-pager diff --no-index /dev/null "$f" || true; done
} > "$OUT_DIR/change.diff"

BYTES=$(wc -c < "$OUT_DIR/change.diff")
if [ "$BYTES" -eq 0 ]; then echo "No changes to review." >&2; exit 2; fi
if [ "$BYTES" -gt 200000 ]; then
  echo "Diff is ${BYTES} bytes; review a smaller slice (pass a closer base-ref)." >&2; exit 3
fi

# The prompt goes to Codex via stdin ("-"): a large diff as a CLI argument hits the Windows
# command-line length limit ("Argument list too long").
{
cat <<EOF
You are the independent code reviewer on a Unity 6 (C#, URP 2D) project.
Another AI wrote the change below. Do not trust its intent; verify the code.
You may read any file in the repo for context. Do NOT modify files.

Task the change is supposed to accomplish:
$TASK

Report ONLY real problems, most severe first. For each:
- [BLOCKER|MAJOR|MINOR] file:line - what is wrong
- Why it breaks (concrete scenario)
- Suggested fix (short)
Focus on: correctness, Unity lifecycle (Awake/Start/OnEnable/OnDestroy order),
null/destroyed-object refs, serialization, GC allocations in Update, physics/time
(FixedUpdate vs Update, deltaTime), Input System usage, missing edge cases,
hand-written code where Unity or an installed package already provides it
(see "Built-ins in use" in CLAUDE.md), obsolete Unity APIs,
and whether the change actually fulfils the task.
If there are no real problems, answer exactly: LGTM
Keep it under 400 words. No praise, no restating the diff.

--- DIFF ---
EOF
cat "$OUT_DIR/change.diff"
} > "$OUT_DIR/prompt.md"

"$CODEX" exec \
  --sandbox read-only \
  --ephemeral \
  --skip-git-repo-check \
  -C "$ROOT" \
  -o "$OUT_DIR/codex-review.md" \
  - < "$OUT_DIR/prompt.md" > "$OUT_DIR/codex-run.log" 2>&1 ||{ tail -30 "$OUT_DIR/codex-run.log" >&2; exit 1; }

cat "$OUT_DIR/codex-review.md"
