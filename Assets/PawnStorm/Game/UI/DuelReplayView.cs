using PawnStorm.Core;
using UnityEngine.UIElements;

namespace PawnStorm.Game
{
    /// <summary>
    /// Read-only duel window for a move from the history: the dice as they fell (dice mini-game) or the mini-game's
    /// result line, the verdict with its chance, and the breakdown the players saw behind a "Details" button.
    /// </summary>
    public static class DuelReplayView
    {
        /// <param name="me">Whose win / tie / lose the odds and the result colour show.</param>
        /// <param name="dialogs">Shows the breakdown's hover popups.</param>
        public static VisualElement Build(GameAssets assets, PlyRecord ply, Side me, Dialogs dialogs)
        {
            TurnResult t = ply.Turn;
            DuelTrace trace = ply.Trace;
            var panel = Ui.El("duel-panel");
            // Same layout as the live duel window (DuelUi.Build).
            Ui.Lbl(L.T("duel.title"), "duel-title", panel);
            bool dice = trace?.Rolls != null && trace.Sides != null && trace.Rolls.Length == 3;
            if (!dice) panel.Add(BreakdownView.Matchup(assets, t.Duel, t.MoverSide));
            if (dice)
            {
                // Attacker, its dice, the comparison, the defender's die, defender — as in the live window.
                VisualElement row = Ui.El("dice-row", panel);
                Ui.PieceIcon(assets, t.Duel.AttackerType, t.MoverSide, "bd-matchup-piece", row);
                VisualElement pair = Ui.El("dice-pair", row);
                int first = trace.Rolls[0], second = trace.Rolls[1], defense = trace.Rolls[2];
                int best = InstantResolver.AttackValue(first, second);
                var a1 = Die(trace.Sides[0], first, pair);
                var a2 = Die(trace.Sides[0], second, pair);
                Ui.Lbl(best > defense ? ">" : best < defense ? "<" : "=", "dice-eq", row);
                var d = Die(trace.Sides[1], defense, row);
                Ui.PieceIcon(assets, t.Duel.DefenderType, t.MoverSide.Opponent(), "bd-matchup-piece", row);

                DieView kept = first >= second ? a1 : a2, dropped = first >= second ? a2 : a1;
                dropped.SetTone(DieView.Tone.Loser);
                kept.SetTone(t.Verdict == DuelVerdict.Success ? DieView.Tone.Winner : t.Verdict == DuelVerdict.Draw ? DieView.Tone.Tie : DieView.Tone.Loser);
                d.SetTone(t.Verdict == DuelVerdict.Fail ? DieView.Tone.Winner : t.Verdict == DuelVerdict.Draw ? DieView.Tone.Tie : DieView.Tone.Loser);
            }
            // Other mini-games have no dice: their line (e.g. the card drawn) is what happened.
            else if (!string.IsNullOrEmpty(trace?.Detail)) Ui.Lbl(trace.Detail, "duel-replay-detail", panel);
            if (trace != null && trace.Replayed) Ui.Lbl(L.T("duel.replay_note"), "dice-note", panel);

            Ui.Lbl(DuelUi.ResultText(t.Verdict, ply.Odds, t.MoverSide, me), "duel-status " + DuelUi.ResultClass(t.Verdict, t.MoverSide, me), panel);

            VisualElement details = DuelUi.Details(panel);
            details.Add(BreakdownView.Build(assets, t.Duel, t.MoverSide, ply.Odds, me, dialogs));
            return panel;
        }

        static DieView Die(int sides, int value, VisualElement parent)
        {
            var die = new DieView(sides, DieView.Tone.Attack) { Value = value.ToString() };
            parent.Add(die);
            return die;
        }
    }
}
