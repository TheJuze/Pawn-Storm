# Chanchess

Chess where every capture is a duel. The attack's chance depends on piece strength, the daring of a weaker attacker,
the resilience of a weaker defender, and support and pressure from nearby pieces. A mini-game decides the outcome
(dice in the release build). By default the duel's winner takes the loser's square.

- Two players on one device, against the AI (3 levels), or online: one player creates a game, the other joins by code.
- Classic chess as an option: the game options window switches duels off (every capture succeeds).
- Full chess rules, a clock with presets and custom time control, takebacks, PGN export.
- Any past duel can be reopened from the move history.
- English and Russian.

Original brief: [docs/SPEC.md](docs/SPEC.md). Architecture and rulings on ambiguous points: [docs/PLAN.md](docs/PLAN.md).

## Running

1. Unity **6000.6.1f1** (URP 2D). Open the project folder in Unity Hub.
2. Open `Assets/PawnStorm/Scenes/Main.unity` and press Play.

If the scene or configs go missing, **Pawn Storm ▸ Setup Project Assets** rebuilds them. It is idempotent and never
discards unsaved scene edits.

## Project layout

```
Assets/PawnStorm/
  Core/          All game logic in plain C#, no UnityEngine: board, moves, rules, duels, clock, history/PGN, AI, sessions.
  Game/          Unity layer: shows Core state and forwards input.
    UI/          Screens (AppRoot is the entry point), board, dialogs.
    MiniGames/   Duel mini-games (dice, hide-and-seek, wheel, cards).
    Online/      Online play: Unity Multiplayer Services sessions over Relay (WSS), host migration.
    Config/      ScriptableObject configs and player settings (JSON in persistentDataPath).
  UI/            UXML screen layouts and styles (PawnStorm.uss); edit them in UI Builder.
  Localization/  strings.csv (source of truth for all text) and the Localization package tables.
  Config/        Assets: RulesConfig (default rules), MiniGameRegistry, GameAssets, PanelSettings.
  Editor/        The Pawn Storm ▸ … menu (asset setup, localization import).
  Tests/         EditMode tests (Core and Game).
```

Layering rule: `Core` has no Unity references (`noEngineReferences`) and holds all text as `Msg` keys. Randomness
goes through `IRandom` and time through `ITimeSource`, so the logic is fully covered by tests.

The UI is built with UI Toolkit and standard Unity solutions: `PanelRenderer`, the Localization package,
`ToggleButtonGroup`, Input System actions (the `Game` map). The "what is built with what" table is in
[CLAUDE.md](CLAUDE.md#built-ins-in-use-extend-dont-duplicate). Check for a Unity built-in before writing your own.

## Common tasks

**Text and translations.** Edit `Assets/PawnStorm/Localization/strings.csv` (columns `Key,en,ru`), then run
**Pawn Storm ▸ Import Localization**. In code use `L.T("key", args)`; in UXML bind a `LocalizedString` to the
`PawnStorm` table. To add a language, add a CSV column and a locale in `LocalizationSetup.Locales`.

**Default rules.** Edit `Config/RulesConfig.asset` in the Inspector. Players keep their own settings (the Settings
screen; developer mode shows every parameter), stored in `settings.json` under `Application.persistentDataPath`.

**Screen layouts.** Edit `UI/*.uxml` in UI Builder. Code finds elements by `name` (each UXML lists them in a comment at
the top); removing a button only logs a warning.

**Keys.** `Assets/Settings/InputSystem_Actions.inputactions`, map `Game`: Esc goes back, ←/→ step through the history,
Home/↑ and End/↓ jump to the start/end, F flips the board. Rebind them there, no code changes needed.

## Tests

Window ▸ General ▸ Test Runner ▸ EditMode ▸ Run All. From a terminal with the Editor open: `tools/ai/unity-tests.sh`
(defaults to `PawnStorm.Core.Tests`; pass another assembly as an argument).

## Building

Profiles are in File ▸ Build Profiles. The main target is Web (WebGL); builds go to `build/` (not in git).

- **Web - Desktop - Development**: for testing; no compression, development build.
- **Web - Release**: what goes live. Brotli, hashed file names (safe long-term caching), managed stripping Medium,
  code optimized for disk size with LTO (slow to build). Deploying it to the VPS: [docs/DEPLOY.md](docs/DEPLOY.md).

Code names (`PawnStorm.*` assemblies, namespaces, the Pawn Storm menu) predate the game's name and stay as they are.

The code already handles WebGL specifics: the AI runs on the main thread, localization loads asynchronously, and the
Quit button is hidden in the browser.

## AI-assisted development

Claude Code writes the code, Codex does an independent review (`tools/ai/codex-review.sh`), and the Unity Editor
(via MCP) is the source of truth for compilation and tests. Team rules: [CLAUDE.md](CLAUDE.md).

## Art and font licenses

- Pieces: cburnett (lichess), CC BY-SA 3.0, see `Assets/PawnStorm/Art/Pieces/LICENSE.txt`.
- Fonts: Noto Sans and Noto Sans Symbols 2, SIL OFL, see `Assets/PawnStorm/Art/Fonts/OFL.txt`.
