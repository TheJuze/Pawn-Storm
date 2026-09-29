# Project: "Pawn Storm", chess with piece duels (Unity 6 + C#)

> The user's original brief (2026-09-27). Rulings and clarifications: `docs/PLAN.md`.

## Goal
Build 2D chess in Unity 6 (C#). The difference from classic chess: every capture is not an automatic
exchange but a duel. The chance of success depends on piece strength, the attacker's daring, support from nearby
pieces, and pressure. A swappable mini-game, chosen by the player in the settings, decides the duel.
Main default rule: **the duel's winner always takes the loser's square**.

## Technical requirements
- Unity 6, 2D, URP. Menus, settings and the game UI use UI Toolkit.
- Game logic is **plain C# without UnityEngine**, in a separate assembly `CheckAndClash.Core` (asmdef).
  It contains the board, move generation, rules, duel math, clock, history, PGN and AI.
  The Unity layer (`CheckAndClash.Game`) only displays state and forwards input.
- All randomness goes through a seeded `IRandom`, time through `ITimeSource`
  (for tests and replays).
- Tests: Unity Test Framework (EditMode, NUnit) covering all Core logic.
- Defaults live in a `RulesConfig` ScriptableObject. User settings are saved
  as JSON (Application.persistentDataPath).

## Chess rules
Implement the full rules: castling, en passant, promotion, check, checkmate, stalemate,
threefold repetition, the 50-move rule, insufficient material.
Every capture, en passant included, starts a duel.
The king cannot be captured, so check and mate work as in regular chess.

## Piece strength (configurable)
Pawn 1, Knight 3, Bishop 3, Rook 5, Queen 9.
When the king itself captures, its strength is `KingAttackPower` (default 4).
The king cannot capture a defended piece (as in classic chess).

## Duel chance (class `DuelMath`, all float)
a is the attacker's base strength (wounds included), d is the defender's base strength.

1. **Daring** (weaker attacks stronger): if a < d, then A = a + UnderdogK · (d − a), else A = a.
2. **Defender support**: D = d + min(DefenderSupportCap, Ndef · DefenderSupportPerPiece).
   Ndef is the number of the defender's other pieces attacking the target square.
3. **Attacker pressure**: D = D − min(PressureCap, Natk · PressurePerPiece).
   Natk is the number of the attacker's other pieces (besides the capturing one) attacking the target square.
   After subtracting, D = max(0, D).
4. `SupportMode`: `Flat` (fixed per piece) or `Proportional` (SupportFactor × piece strength).
5. `IgnorePinsForSupport`: whether pinned pieces count as support.
6. **Result**: P(attack succeeds) = (A + 1) / (A + D + 2).
7. **Clamp**: P = clamp(P, MinChance, 1 − MinChance). Neither side's chance
   is ever below 5% (by default).

`DuelMath` returns a `DuelBreakdown`: base strengths, daring, support, pressure,
final A and D, the chance before and after clamping. The breakdown is shown before the duel, e.g.:
"Pawn 1 + daring 4 → 5  |  Queen 9 + support 2 − pressure 1 → 10  |  Attack chance: 35%".

Reference values for tests (default settings, no support):
- Knight → Pawn: 66.7%
- Equal pieces: 50%
- Pawn → Queen: A = 5, D = 9 → 37.5%
- Every value always stays within [5%, 95%]

## Duel outcome
**Success**: the attacker takes the defender's square, the defender dies (as in regular chess).

**Failure**, setting `FailedAttackOutcome`:
- `WinnerTakesSquare` (**default**): the attacker dies, the defender moves to the attacker's square.
- `Bounce`: the attacker stays where it is, the move is spent.
- `AttackerDies`: the attacker dies, the defender stays where it is.
- `Wounded`: the attacker stays where it is and loses 1 strength for the rest of the game (minimum 1);
  the piece shows a wound badge.

### `WinnerTakesSquare` special cases
1. **Pinned defender**: if moving the defender would expose its own king to check,
   the defender stays on its square, and the attacker still dies.
2. **Defending pawn on the last rank**: if the attacker's square is on that pawn's promotion rank,
   the pawn promotes. Its owner chooses the piece
   (the AI picks a queen; the clock is stopped meanwhile).
3. **A pawn on its own first rank** (placed there by the move) is a legal position.
   Such a pawn moves 1 square forward; the double step is allowed only from the starting rank.
4. **Castling**: a moved king or rook loses its castling right.
   If a rook dies, castling to its side is lost too.
5. **The king attacks and fails**: `Bounce` always applies, regardless of the setting.
   The king never dies and never leaves its square because of a duel.
6. **En passant**: "the attacker's square" is the square the pawn started its move from.
7. Moving the defender counts as a capture: it resets the 50-move counter.

## Move legality and check
1. For a "success" outcome, legality is checked as in regular chess.
2. For a "failure" outcome the `RiskyCapturePolicy` setting applies:
   - `Forbid` (default): the capture is legal only if the attacker's king is not in check
     after a failure. For example, a pinned piece died, or the moved defender
     gives check from its new square.
   - `Allow`: the capture is allowed. If after a failure the attacker's king is in check, the opponent makes
     a normal move (the king still cannot be captured), and the attacker must get out of check
     on their next move. If they can't, it is mate.
3. **Capturing while in check**, setting `CheckEscapeRule`:
   - `AutoSuccess` (default): capturing the checking piece, if it removes the check, needs no duel.
   - `MustMoveAgain`: on failure the player moves again but cannot repeat the same capture.
     If no legal moves remain, it is mate.
4. With `Bounce` the position does not change. Handle this correctly in threefold repetition.
   Any capture attempt resets the 50-move counter.

## Swappable mini-games
Interface in Core:
```csharp
public interface IDuelResolver {
    string Id { get; }
    string DisplayName { get; }
    // A mini-game may round the chance to fit its mechanics; the UI shows exactly this chance.
    float EffectiveChance(float attackerChance);
}
```
Unity layer: `IDuelMiniGame` (MonoBehaviour prefab), method `Task<DuelOutcome> Play(DuelContext ctx)`.
`DuelContext` carries the pieces, the `DuelBreakdown`, which player is human and which is AI, and `IRandom`.
Mini-games are registered in `MiniGameRegistry` (a ScriptableObject with a list of prefabs).
A new mini-game is added without changing the rest of the code.

**Main contract**: if at least one side chooses randomly (AI or auto), the probability of
attack success equals `EffectiveChance` exactly. A Monte Carlo test checks this:
100,000 runs, tolerance ±0.5%.

Implement 4 mini-games:
1. **Instant**: a roll with a short animation, exact chance.
2. **Hide-and-seek**: a grid of N cells (N picked in 4..20 to minimise the error).
   The defender marks hiding spots (round(P_defense · N), minimum 1). The attacker opens one cell:
   hitting a hiding spot means the attack fails.
   Setting: a human defender picks the spots or they are placed automatically.
   If both players are humans on one device, a "Pass the device" screen is shown between
   the defender's and the attacker's choice.
3. **Wheel**: the attack and defense sectors are proportional to the chances; the player spins it.
4. **Cards**: a deck of 20 cards ("sword" and "shield" by the chance, at least 1 of each).
   The attacker draws one face-down card.

`MiniGameMode`: a specific mini-game or "Random for each duel".
`DuelAnimationSeconds` (0…2 s, default 1.2 = the dice roll) sets the length of the duel animations; every
other mini-game animation and pause scales with it, 0 = instant. The board's "poof" is not affected.
`DuelAutoStart`: a human attacker's roll/spin starts by itself after `DuelAutoStartPause` (0…2 s, default 0.6;
still time to withdraw); the duel window has the same checkbox, and ticking it there saves the setting.
In a future online mode the server or host decides the duel, so the UI receives a finished result.

## Game UI (modelled on lichess)

### Player panels
The opponent's panel on top, your own at the bottom. Each panel: name, status indicator, clock, captured pieces,
`+N` advantage. The board can be flipped; the panels swap places.

### Clock (`ChessClock` in Core)
- Presets: 1+0, 3+2, 5+0, 10+0, 15+10, 30+0, no clock. A custom control can be set: minutes
  plus a per-move increment (Fischer).
- Format `mm:ss`. Under 10 seconds, tenths are shown, the clock turns
  red and a beep sounds.
- `ClockDuringDuel`: `Paused` (default) or `ActorPays` (the clock of whoever is currently
  choosing in the mini-game runs).
- A player whose time runs out loses. If the opponent has only a king, it is a draw.

### Move history
- Two columns with move numbers, SAN notation. Duel marks:
  `Nxe5 ✓43%` success,
  `Nxe5 ✗43% ⇄f3` failure, the defender took f3 (WinnerTakesSquare),
  `Nxe5 ✗43% ↩` bounce,
  `Nxe5 ✗43% †` the attacker died,
  `Nxe5 ✗43% ⚕` the attacker is wounded.
  Hovering a move shows the full `DuelBreakdown`.
- Navigation with ⏮ ◀ ▶ ⏭, arrow keys and clicking a move. Past positions are read-only;
  the game goes on meanwhile.
- PGN export: duel results go into comments (`{duel: 43% fail, winner-takes f3}`),
  rule settings into the header.

### Material advantage
Next to each player, icons of the pieces they captured, grouped by type.
`+N` is the difference in the total strength of remaining pieces (king = 0).
`MaterialCountsWounds` (default off): whether wounds count. Material is recalculated on promotion.

### Game buttons
- **↶ Takeback**, see below.
- **✖ Abort game**, available until both players have made their first move.
- **½ Offer a draw**: the opponent gets an "Accept / Decline" dialog.
  The AI accepts if its evaluation is ≤ −1. A new offer is possible no sooner than 3 moves later.
- **⚑ Resign**, with confirmation.
- **≡ Menu**: flip board, sound, display, PGN export, exit.

### Info box
The player's colour and whose turn it is ("You play white / Your move!"), the last duel's result, check,
the game result with its reason. Hovering an enemy piece shows the attack chance.

## Takeback
- **Vs AI:** immediate; the player's move and the AI's reply are undone. Limit `TakebackLimitVsAI`.
- **Two players on one device and online:** a request with an "Accept / Decline" dialog.
  After a refusal the button is locked until the opponent's next move.
- The clocks roll back to their values at the undone move.
- `TakebackDuelPolicy`:
  `ReplayRecorded` (default): the duel result is stored by key (position hash, move);
  if the same capture is repeated after a takeback, the stored result is used, without a mini-game.
  `ForbidAfterDuel`: a move with a duel cannot be taken back.
  `Reroll`: sandbox only.

## Game modes and session
The whole game goes through `IGameSession`: moves, takeback and draw requests, resignation, clocks.
Implementations: `LocalHotSeatSession`, `VsAISession`. The architecture must allow adding
`OnlineSession` (Unity Netcode and Relay/Lobby) later without touching Core and UI. Don't implement networking yet.

## AI
Expectimax: move nodes alternate with duel chance nodes. Probabilities come from `DuelMath`,
outcomes follow the current settings, defender moves included.
Difficulty levels are search depths of 1, 2 and 3 plies. Evaluation: material (wounds included),
mobility, king safety. In mini-games the AI chooses uniformly at random.

## Screens
- Main menu: game vs AI (colour, level, time control), two players on one device, settings.
- Settings: every `RulesConfig` parameter, a "Reset to default" button and presets:
  "Check & Clash" (default), "Classic+" (Bounce), "Hard" (AttackerDies, no AutoSuccess),
  "Chaos" (UnderdogK 1, random mini-game, RiskyCapturePolicy Allow).
- Game screen (see "Game UI").
- Result screen: result, reason, buttons "Rematch", "Analysis" and "Export PGN".

## RulesConfig defaults
| Parameter | Default |
|---|---|
| Strength P/N/B/R/Q, KingAttackPower | 1/3/3/5/9, 4 |
| UnderdogK | 0.5 |
| DefenderSupportPerPiece / Cap | 1 / 3 |
| PressurePerPiece / Cap | 1 / 3 |
| SupportMode / SupportFactor | Flat / 0.25 |
| IgnorePinsForSupport | true |
| MinChance | 0.05 |
| FailedAttackOutcome | WinnerTakesSquare |
| RiskyCapturePolicy | Forbid |
| CheckEscapeRule | AutoSuccess |
| MiniGameMode | Instant |
| ClockDuringDuel | Paused |
| TakebackDuelPolicy | ReplayRecorded |
| TakebackLimitVsAI | no limit |
| MaterialCountsWounds | false |

## Work order
1. Core: board, moves, rules, perft tests (start position and Kiwipete, depth 3;
   with duels off the results must match the reference values).
2. `DuelMath`, `RulesConfig`, all duel outcomes and special cases, legality with failure taken into account,
   with a test for each item under "Special cases".
3. Core: `ChessClock`, history, SAN and PGN, material count, takeback, with tests.
4. Unity layer: board, player panels, clock, history with navigation, game buttons,
   the "Instant" mini-game, two players on one device.
5. The other mini-games, settings screen, saving settings.
6. AI and `VsAISession`.
All tests must pass before moving to the next stage.
Before starting, briefly describe the plan and the folder structure.
