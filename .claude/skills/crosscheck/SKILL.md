---
name: crosscheck
description: Implement a task with the full AI cross-check loop: Claude writes, Unity Editor verifies (compile/console/tests), ChatGPT/Codex independently reviews. Use when the user runs /crosscheck or asks for a cross-checked change.
argument-hint: <task description>
---

Task: $ARGUMENTS

Follow the loop in CLAUDE.md exactly:

1. **Plan**: 3–7 bullet plan. If the task is architectural or touches more than ~3 files, run
   `tools/ai/codex-review.sh` only after code exists; for the plan, ask Codex directly with a short
   read-only `codex exec` prompt and note any objections.
2. **Code**: implement the change.
3. **Unity check** via the `unity` MCP tools: trigger asset refresh/recompile, wait until ready,
   read console errors/warnings, run EditMode tests (PlayMode if gameplay changed). Fix and repeat until clean.
   If the MCP server can't reach the Editor, say so explicitly; don't pretend it passed.
4. **Codex review**: `bash tools/ai/codex-review.sh "$ARGUMENTS"` (takes 1–3 min).
5. **Resolve**: table of findings → `fixed` / `rejected: <reason>`. If code changed, repeat 3–4. Max 2 rounds.
6. **Report** to the user:
   - What was done (files)
   - Unity: compile ✓/✗, console, tests passed/failed
   - Codex: findings with verdicts
   - Open disagreements for the user to decide
