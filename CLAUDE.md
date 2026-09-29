# Pawnstorm: AI team rules

Unity 6000.6 · URP 2D · Input System · C#.

## Roles
| Who | Role | How reached |
|---|---|---|
| **Claude Code** | Lead. Plans, writes code, decides, reports to the user. The only one that edits files. | this session |
| **ChatGPT (Codex)** | Independent reviewer. Read-only. Sees the diff and the task, never Claude's reasoning. | `tools/ai/codex-review.sh "<task>"` |
| **Unity Editor / Unity AI** | Source of truth: compile, console, tests, Play Mode, scene state. | `unity` MCP server (`.mcp.json`) |

## Rules
1. **Facts beat opinions.** Compile errors, console errors and test results from Unity override any model's judgement, Claude's included.
2. **One writer.** Only Claude edits files. Codex and Unity AI check; they don't write.
3. **Every Codex finding is answered**: fixed, or rejected with a one-line reason. No silent ignores.
4. **Max 2 review rounds** Claude↔Codex. Still disagreeing → put both positions to the user and let them decide.
5. **Scenes/prefabs/assets are changed through the live Editor** (Unity MCP), never by hand-editing `.unity`/`.prefab`/`.asset` YAML.
6. Small tasks (typos, comments, one-line tweaks): skip Codex, still compile-check in Unity.
7. **Built-in first.** Before writing a helper, component or system, check whether Unity or an installed package already does it (UI Toolkit control, Localization, Input System, scheduler…). Use that; write your own only when it can't do the job, and say why in a one-line comment. Prefer the current API over one Unity marks obsolete or "consider migrating". A new package needs the user's OK.
8. **English is the project language.** Code, comments, commit messages, README and docs are written in English. In the game English is the base locale (`en` column of `strings.csv`); other languages are translations of it. Chat with the user may be in any language.
9. **Bump the version on every merge into `main`.** Raise `PlayerSettings.bundleVersion` (`major.minor.patch`) through the Editor, commit it in the merge: new feature → minor (`1.2.0` → `1.3.0`), fixes only → patch (`1.2.0` → `1.2.1`), major only on the user's word. Settings shows it next to the build time, so the live build can be identified.

## Cross-check loop (`/crosscheck <task>`)
1. **Plan**: short plan. For large or architectural tasks, send the plan to Codex before writing code.
2. **Code**: implement.
3. **Unity**: refresh/recompile, read console; run EditMode tests (and PlayMode if relevant). Red → fix → repeat.
4. **Codex review**: `tools/ai/codex-review.sh "<task>"`.
5. **Resolve**: fix or rebut each finding; if code changed, back to step 3. Max 2 rounds.
6. **Report**: done / what Codex found (fixed vs rejected) / Unity results / open disagreements.

## Built-ins in use (extend, don't duplicate)
| Need | Use |
|---|---|
| UI host | `PanelRenderer` on `App` (not `UIDocument`). A panel rebuild releases the whole tree, so `AppRoot` recreates the current screen. |
| Text, languages | Localization package, table `PawnStorm` (`L.T`, `LocalizedString` bindings in UXML). No-choice language comes from its startup locale selectors. |
| Single-choice chips | `ToggleButtonGroup` + `Ui.SelectChip` / `Ui.SelectedChip`; selected style is `:checked`. |
| Keys / gamepad | Project-wide Input actions, map `Game` (`GameInput`). No `Keyboard.current` polling. |
| Delays / timers in UI | `element.schedule`, `Awaitable`. No per-frame countdowns in `Tick`. |
| Hover hints | Set `tooltip`; `Dialogs.ShowElementTooltips` displays it (runtime panels don't). |

Unity quirks already hit: `VisualElement.tooltip` is Editor-only at runtime; `PanelRenderer.RegisterUIReloadCallback` fires at once on registration; the unversioned reload callback is obsolete in 6.6.

## Notes
- Unity MCP needs the Editor open with `com.unity.pipeline`. If it can't connect, check Safe Mode (compile errors): `unity pipeline list`.
- Same Editor tools via shell if MCP isn't loaded: `unity command recompile` → `unity command recompile_status` → `unity command console_status` / `unity command console --level error` → `unity command run_tests --mode EditMode`.
- Codex output and the reviewed diff land in `Temp/ai/` (git-ignored). Codex binary comes from the VS Code ChatGPT extension; this version has no `mcp-server`, so it's called via `codex exec`, not MCP.
