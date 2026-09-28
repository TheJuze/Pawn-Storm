using System.Globalization;
using PawnStorm.Core;
using UnityEngine.UIElements;

namespace PawnStorm.Game
{
    /// <summary>Table of duel results per player (end of game, game menu): wins in attack and defence, ties, luck.</summary>
    public static class DuelStatsView
    {
        public static VisualElement Build(SideDuelStats[] stats, string whiteName, string blackName)
        {
            var table = Ui.El("duel-stats");
            SideDuelStats w = stats[(int)Side.White], b = stats[(int)Side.Black];
            if (w.Duels == 0)
            {
                Ui.Lbl(L.T("stats.none"), "duel-stats-none", table);
                return table;
            }
            Row(table, "", whiteName, blackName, "duel-stats-head");
            Row(table, L.T("stats.wins"), $"{w.Wins} / {w.Duels}", $"{b.Wins} / {b.Duels}", "duel-stats-main");
            Row(table, L.T("stats.attack"), $"{w.AttacksWon} / {w.Attacks}", $"{b.AttacksWon} / {b.Attacks}");
            Row(table, L.T("stats.defense"), $"{w.DefensesHeld} / {w.Defenses}", $"{b.DefensesHeld} / {b.Defenses}");
            if (w.Ties > 0) Row(table, L.T("stats.ties"), w.Ties.ToString(), b.Ties.ToString());
            Row(table, L.T("stats.expected"), F(w.ExpectedWins), F(b.ExpectedWins));
            Row(table, L.T("stats.luck"), Signed(w.Wins - w.ExpectedWins), Signed(b.Wins - b.ExpectedWins), "duel-stats-luck");
            return table;
        }

        static void Row(VisualElement table, string label, string white, string black, string cls = null)
        {
            VisualElement row = Ui.El("duel-stats-row" + (cls != null ? " " + cls : ""), table);
            Ui.Lbl(label, "duel-stats-label", row);
            Ui.Lbl(white, "duel-stats-cell", row);
            Ui.Lbl(black, "duel-stats-cell", row);
        }

        static string F(float v) => v.ToString("0.0", CultureInfo.InvariantCulture);

        /// <summary>Wins above (+) or below (−) expectation.</summary>
        static string Signed(float v) => System.Math.Abs(v) < 0.05f ? "0.0" : (v > 0 ? "+" : "−") + F(System.Math.Abs(v));
    }
}
