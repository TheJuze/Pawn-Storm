using PawnStorm.Core;
using UnityEngine.UIElements;

namespace PawnStorm.Game
{
    /// <summary>
    /// Read-only duel window for a move from the history: the same breakdown and odds the players saw, the dice as
    /// they fell (dice mini-game) or the mini-game's result line, and what happened on the board.
    /// </summary>
    public static class DuelReplayView
    {
        public static VisualElement Build(GameAssets assets, PlyRecord ply, int moveNumber)
        {
            TurnResult t = ply.Turn;
            DuelTrace trace = ply.Trace;
            var panel = Ui.El("duel-panel");
            string game = trace?.ResolverNameKey != null ? L.T(trace.ResolverNameKey) : L.T("duel.generic");
            Ui.Lbl(L.T("duel.replay_title", game, moveNumber), "duel-title", panel);
            Ui.Lbl(ply.Notation, "duel-replay-move", panel);
            panel.Add(BreakdownView.Build(assets, t.Duel, t.MoverSide, ply.Odds));

            if (trace?.Rolls != null && trace.Sides != null && trace.Rolls.Length == 3)
            {
                VisualElement row = Ui.El("dice-row", panel);
                VisualElement pair = Ui.El("dice-pair", row);
                int first = trace.Rolls[0], second = trace.Rolls[1], defense = trace.Rolls[2];
                int best = InstantResolver.AttackValue(first, second);
                var a1 = Die(trace.Sides[0], first, pair);
                var a2 = Die(trace.Sides[0], second, pair);
                Ui.Lbl(best > defense ? ">" : best < defense ? "<" : "=", "dice-eq", row);
                var d = Die(trace.Sides[1], defense, row);

                DieView kept = first >= second ? a1 : a2, dropped = first >= second ? a2 : a1;
                dropped.SetTone(DieView.Tone.Loser);
                kept.SetTone(t.Verdict == DuelVerdict.Success ? DieView.Tone.Winner : t.Verdict == DuelVerdict.Draw ? DieView.Tone.Tie : DieView.Tone.Loser);
                d.SetTone(t.Verdict == DuelVerdict.Fail ? DieView.Tone.Winner : t.Verdict == DuelVerdict.Draw ? DieView.Tone.Tie : DieView.Tone.Loser);
            }

            if (!string.IsNullOrEmpty(trace?.Detail)) Ui.Lbl(trace.Detail, "duel-replay-detail", panel);
            if (trace != null && trace.Replayed) Ui.Lbl(L.T("duel.replay_note"), "dice-note", panel);

            string cls = t.Verdict == DuelVerdict.Success ? "win" : t.Verdict == DuelVerdict.Draw ? "tie" : "lose";
            Ui.Lbl(UiText.DuelSummary(ply), "duel-status " + cls, panel);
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
