# Chanchess (code name Pawn Storm): implementation plan

Brief: `docs/SPEC.md`. This file covers the architecture, the folder structure and how ambiguous points of the brief are read.

## User decisions (2026-09-27)

- Every name uses PawnStorm: assemblies `PawnStorm.Core` / `PawnStorm.Game`, namespaces the same,
  the default preset is called "Pawn Storm" (the brief said "Check & Clash").
- Art: cburnett pieces (lichess, CC BY-SA 3.0, with attribution), Noto Sans and
  Noto Sans Symbols 2 fonts (OFL). The files go to `Assets/PawnStorm/Art`, licenses next to them.

- **Risky capture (user decision after playing):** every capture is allowed. If a failed duel could
  get the attacker mated, the game asks "If this fails you will be mated. Are you sure?" (`WarnMate`, default),
  and such captures are highlighted orange. Mate = after the failure the attacker's king is in check and no move removes it.
  The brief's original strict rule ("forbidden if a failure gives check") remains as the `ForbidCheck` option; `Allow` gives no warnings.
  After a failure with check, the opponent moves, then the attacker must get out of check.
- **Risky capture, "check = defeat" (user decision, 2026-10-05):** a fourth option `LoseOnCheck`, now the default: every capture
  is allowed, but a failed duel (or a tie) that hands the move over with the attacker's own king in check loses the game at once
  (`GameEndReason.FailedCaptureCheck`). Such captures are ringed orange and ask first, like `WarnMate`. In check under
  `MustMoveAgain` a failure gives another go, so it never loses this way. The option is no longer a developer setting: it is
  chosen per game in the game options window (with time control, colour and AI level) that every new game opens; presets
  leave it alone. Settings files before version 4 with the old default `ForbidCheck` move to `LoseOnCheck`.
- **Dice (user decision):** "Instant" uses a d(⌈final strength⌉+1) die, at least d2. The attacker rolls two and keeps
  the higher (advantage), the defender rolls one; the higher result wins. The minimum chance (`MinChance`, 5%) holds here too:
  if the weaker side's chance is lower, its die grows until the chance is ≥ MinChance. The rolls and the mini-game are recorded in
  the move's `DuelTrace`, so the duel can be reopened from the history. **A tie kills both pieces** (`DuelVerdict.Draw`); an attacking king does not die, so a tie is rerolled.
  The chances (attack/tie/defense) are computed exactly (`InstantResolver.Odds`) and are the same in the hint, the duel and the AI.
  Ties are taken into account by `ForbidCheck`/`WarnMate` when the dice can produce them (`RuleSet.DrawsPossible`).
- **Resilience (user decision):** the defensive mirror of daring. If the defender is weaker than the attacker (d < a),
  it gets `DefenderUnderdogK × (a − d)` (default 0.5): D = max(0, d + resilience + support − pressure).
  Only the weaker side gets a bonus: daring for the attacker, resilience for the defender. It replaced the former flat +1.
- **Internationalisation (user decision):** Russian and English through the official `com.unity.localization` package.
  `Core` stays free of Unity references and of any language: all user-facing text is a `Msg` (key + arguments, `Core/Text/Msg.cs`),
  piece names are `PieceNames.Name/Lower/Accusative` (also `Msg`). `Game` resolves them with the static `L.T(key/Msg, args)`
  against the "PawnStorm" string table (`Assets/PawnStorm/Localization/strings.csv`, key,en,ru, is the source of truth, imported
  by the idempotent **Pawn Storm ▸ Import Localization**, like `RulesConfig`/`MiniGameRegistry` through `PawnStormSetup`).
  The language is stored in `UserSettings.language`; until the player picks one, the package's locale selectors decide
  (the `-language=` argument, the system language, otherwise English).
  The settings screen switches the language without losing the rules draft: it simply rebuilds itself in place (`Root.Clear()`).

## Folder structure

```
Assets/PawnStorm/
  Core/                         PawnStorm.Core.asmdef (noEngineReferences: true)
    Common/     IRandom, SplitMix/PCG32Random, ITimeSource, ManualTimeSource
    Board/      Square, Piece, PieceType, Color, Position (0x88 or 64-array),
                CastlingRights, Zobrist, Fen
    Moves/      Move, MoveGenerator (pseudo-legal + legality), AttackMap
    Rules/      RuleSet (POCO with every setting), enums, RulePresets,
                GameState / StatusEvaluator (mate, stalemate, threefold, 50 moves, insufficient material)
    Duel/       DuelMath, DuelBreakdown, DuelOutcome, DuelApplier (applies the outcome + special cases),
                IDuelResolver, Resolvers/ (Instant, HideSeek, Wheel, Cards) with pure logic
    Clock/      ChessClock, TimeControl (+ presets)
    History/    MoveRecord, GameHistory, San, Pgn, Material
    Session/    IGameSession, GameSessionBase, LocalHotSeatSession, VsAISession,
                IDuelInteraction (async bridge to the UI), DuelLedger (ReplayRecorded), TakebackService
    AI/         Evaluator, ExpectimaxSearch
  Game/                         PawnStorm.Game.asmdef → Core
    Config/     RulesConfig (ScriptableObject wrapping RuleSet), SettingsStore (JSON),
                MiniGameRegistry (SO)
    Screens/    AppRoot, MainMenuScreen, SettingsScreen, GameScreen, ResultScreen
    Views/      BoardView, PlayerPanel, ClockView, MoveListView, InfoBox, Dialogs
    MiniGames/  IDuelMiniGame, DuelContext, MiniGameHost, Instant/, HideSeek/, Wheel/, Cards/
    Audio/      Sfx (tones generated procedurally, no external files)
  UI/           *.uxml, *.uss, PanelSettings, theme
  Art/          piece sprites (placeholders, see questions)
  Prefabs/MiniGames/
  Scenes/       Main.unity (a single scene; screens are UI Toolkit)
  Tests/
    EditMode/   PawnStorm.Core.Tests.asmdef (Core + nunit only)
```

## Key decisions

1. **Rules in Core, SO in Unity.** `RuleSet` is a plain C# class in Core. `RulesConfig` (SO) holds a
   `RuleSet` as a serialized field; the user's JSON settings are a `RuleSet` too.
2. **A capture is two-phase.** `Move` + `DuelResult` → `Position.Apply(move, outcome)`.
   The generator produces moves; for captures both outcomes, success and failure, can be computed up front.
   Capture legality = "success is legal" AND (`Forbid` → "failure does not leave one's own king in check").
   The `DuelsEnabled=false` flag makes every capture succeed without a duel → perft matches the reference.
3. **The position stores wounds** (strength −1 per square) and includes them in the Zobrist hash.
   Repetitions are counted by hash (pieces + wounds + side to move + castling rights + ep).
   `Bounce` = the same position with the other side to move → a normal new entry for repetition counting.
4. **A pawn off its starting rank**: the double step is allowed only from the 2nd/7th rank. A pawn on its own
   1st rank moves 1 square forward. Promotion of a moved defending pawn: `DuelOutcome`
   has a `PromotionPiece` chosen by the owner (a human in a dialog, the AI = queen). See R2.
5. **`Allow` policy**: the side to move may have left its king attacked by the opponent;
   the generator never produces a king capture. Mate/stalemate are evaluated only for the side to move.
6. **`MustMoveAgain`**: after a failed capture in check the same side keeps the move, the forbidden
   capture is kept in the state and excluded from the move list. The repeated move within the same turn
   gets no separate number (in SAN: `Nxe5 ✗43% †, Kf1`).
7. **Mini-games: logic in Core, presentation in Unity.** Each mini-game has a pure
   `IDuelResolver` class: `EffectiveChance` plus a deterministic layout (N and k for hide-and-seek,
   wheel sectors, deck composition) and an "attacker/defender choice → outcome" function.
   The Monte Carlo tests (100,000, ±0.5%) run on these Core classes. The prefab only draws
   and collects the human's choice. Wheel: the stop angle comes from `IRandom`, no physics.
   Hide-and-seek: k = clamp(round(Pdef·N), 1, N−1).
8. **The session owns the flow.** `IGameSession` takes intents (make a move, take back,
   offer a draw, resign) and emits events/state snapshots. A duel goes through
   `IDuelInteraction.ResolveAsync(DuelRequest) → DuelOutcome`, and the session receives a finished outcome.
   This is the seam for a future `OnlineSession`, where the outcome comes from the host.
9. **Clock**: `ChessClock(ITimeSource)`, a snapshot per move (for takebacks), pauses for duels and the promotion
   choice. `ActorPays`: the session switches whose clock runs by the mini-game phase.
10. **AI**: expectimax on top of the same `Position.Apply` for both outcomes, evaluation in pawns,
    depth 1–3, move ordering (captures/MVV-LVA), no transposition table in the first version.
    The AI searches in a background `Task` and returns to the UI through the main thread.
11. **The board** is drawn in UI Toolkit (an 8×8 VisualElement), like the rest of the UI: one layout,
    hover, drag&drop, responsiveness. The URP camera only provides the background.

## Rule clarifications (after Codex's plan review)

- **R1. Order of capture legality checks.** (1) Success is legal as in classic chess. (2) If a move in
  check captures the checking piece and removes the check, and the rule is `AutoSuccess`, there is no duel and no failure
  check is needed (example: Ke1 in check from Re2 may play Kxe2). (3) If the move is in check and the rule is
  `MustMoveAgain`, `Forbid` does not apply: a failure leaves the move with the same side, which must get out
  of check. (4) Otherwise, with `Forbid`, a failure must not leave one's own king in check.
- **R2. Promotion of a defending pawn and `Forbid`.** The capture is legal only if the failure is safe
  for **any** promotion choice (worst case). The pawn's owner chooses:
  a human in a dialog, the AI takes a queen.
- **R3. En passant.** On success the attacker lands on the ep square (as in classic chess) and the pawn
  is removed. Support and pressure are counted for the square of the victim pawn. On failure
  with `WinnerTakesSquare`, the defending pawn moves to the square the attacking pawn came from.
- **R4. Repeated attempts (`MustMoveAgain`).** Exclusions accumulate within a turn: each
  failed capture is added to the forbidden set, which is cleared when the turn passes to the opponent.
  Intermediate positions within a turn don't count towards repetition. The Fischer increment
  is added once, when the turn is complete. In SAN the whole series is written as one ply.
- **R5. PGN variant format.** Header `[Variant "Pawn Storm"]` plus every rule setting.
  Each capture attempt is written as a SAN token with a comment
  `{duel: 43% fail, winner-takes f3}`. After each failure a `[%fen …]` of the resulting
  position is added, so the game can be reconstructed. Ordinary PGN readers won't replay such a game
  correctly: that is expected and stated in the header.
- **R6. Session lifecycle.** The session is a state machine with phases `AwaitingMove`, `AiThinking`,
  `Dueling(actor)`, `AwaitingPromotion(owner)`, `GameOver`. Each phase has a version number;
  the result of an async task (AI, mini-game) is applied only if the version is unchanged,
  otherwise it is discarded (timeout, resignation, takeback). A mini-game reports a change of the acting player
  through `IDuelInteraction.ActorChanged`, and that signal switches the clocks under `ActorPays`.
  The AI searches on an immutable copy of the position; the search can be cancelled.

## Stages (each stage: compile in Unity → EditMode tests green → Codex review)

1. Core board, FEN, generator, game status. Perft: start position d1–3 (20/400/8902),
   Kiwipete d1–3 (48/2039/97862), plus positions 3–5 for ep/castling/promotions.
2. `DuelMath` + `RuleSet` + `DuelApplier` + legality with failure. Tests: reference values,
   bounds [5%, 95%], each special case 1–7, each `FailedAttackOutcome`, Forbid/Allow,
   AutoSuccess/MustMoveAgain, repetition under Bounce.
3. `ChessClock`, `GameHistory`, SAN (with duel marks), PGN, material, takeback + `DuelLedger`.
4. Unity: scene, game UI, "Instant", `LocalHotSeatSession`.
5. Hide-and-seek/Wheel/Cards, settings screen, presets, JSON saving.
6. AI + `VsAISession`, AI draw offers.

The diff for Codex is limited to 200 KB, so reviews go stage by stage, and large stages are split into parts.

## Status (2026-09-27)

All 6 stages are done: 208 Core EditMode tests and 6 Game tests pass, each stage passed Codex review.

- Scene `Assets/PawnStorm/Scenes/Main.unity`. Assets are rebuilt with **Pawn Storm ▸ Setup Project Assets**
  (the script is idempotent).
- Tests: `tools/ai/unity-tests.sh` (Core) and `tools/ai/unity-tests.sh PawnStorm.Game.Tests`.
- The AI is expectimax in C#, no network and no ML: depth 3 takes 0.1–1 s per move.
- Search assumptions: a moved defending pawn always promotes to a queen; the ep square is normalised in search
  by the classic rules.
- Deferred per the brief: `OnlineSession` (Netcode/Relay). Its seam is `IGameSession` + `IDuelInteraction`.
