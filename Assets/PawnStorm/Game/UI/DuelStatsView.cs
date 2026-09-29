using System.Globalization;
using PawnStorm.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace PawnStorm.Game
{
    /// <summary>Table of duel results per player (end of game, game menu): wins in attack and defence, ties, luck.</summary>
    public static class DuelStatsView
    {
        /// <param name="left">The side in the left column (the local player); the opponent is on the right.</param>
        public static VisualElement Build(SideDuelStats[] stats, Side left, string leftName, string rightName)
        {
            var table = Ui.El("duel-stats");
            SideDuelStats l = stats[(int)left], r = stats[(int)left.Opponent()];
            if (l.Duels == 0)
            {
                Ui.Lbl(L.T("stats.none"), "duel-stats-none", table);
                return table;
            }
            Row(table, "", leftName, rightName, "duel-stats-head");
            Row(table, L.T("stats.wins"), $"{l.Wins} / {l.Duels}", $"{r.Wins} / {r.Duels}", "duel-stats-main");
            Row(table, L.T("stats.attack"), $"{l.AttacksWon} / {l.Attacks}", $"{r.AttacksWon} / {r.Attacks}");
            Row(table, L.T("stats.defense"), $"{l.DefensesHeld} / {l.Defenses}", $"{r.DefensesHeld} / {r.Defenses}");
            if (l.Ties > 0) Row(table, L.T("stats.ties"), l.Ties.ToString(), r.Ties.ToString());
            // Who took the better odds: coloured by the gap between the two players.
            var (lExp, rExp) = Row(table, L.T("stats.expected"), F(l.ExpectedWins), F(r.ExpectedWins));
            float gap = l.ExpectedWins - r.ExpectedWins;
            lExp.style.color = LuckColor(gap);
            rExp.style.color = LuckColor(-gap);
            float lLuck = l.Wins - l.ExpectedWins, rLuck = r.Wins - r.ExpectedWins;
            var (lCell, rCell) = Row(table, L.T("stats.luck"), Signed(lLuck), Signed(rLuck), "duel-stats-luck");
            lCell.style.color = LuckColor(lLuck);
            rCell.style.color = LuckColor(rLuck);
            return table;
        }

        static (Label left, Label right) Row(VisualElement table, string label, string left, string right, string cls = null)
        {
            VisualElement row = Ui.El("duel-stats-row" + (cls != null ? " " + cls : ""), table);
            Ui.Lbl(label, "duel-stats-label", row);
            return (Ui.Lbl(left, "duel-stats-cell", row), Ui.Lbl(right, "duel-stats-cell", row));
        }

        /// <summary>
        /// At this many wins above (below) expectation — or expected wins above (below) the opponent's — the colour is
        /// fully green (red); beyond it, the same.
        /// </summary>
        const float FullLuck = 2f;
        static readonly Color Neutral = new Color32(0x9a, 0x9a, 0x9a, 0xff);
        static readonly Color Lucky = new Color32(0x5f, 0xd3, 0x4a, 0xff);
        static readonly Color Unlucky = new Color32(0xff, 0x4d, 0x4d, 0xff);

        /// <summary>Grey at zero, turning green (red) as the value grows (falls), saturated at ±<see cref="FullLuck"/>.</summary>
        static Color LuckColor(float luck) =>
            Color.Lerp(Neutral, luck > 0f ? Lucky : Unlucky, Mathf.Clamp01(Mathf.Abs(luck) / FullLuck));

        static string F(float v) => v.ToString("0.0", CultureInfo.InvariantCulture);

        /// <summary>Wins above (+) or below (−) expectation.</summary>
        static string Signed(float v) => System.Math.Abs(v) < 0.05f ? "0.0" : (v > 0 ? "+" : "−") + F(System.Math.Abs(v));
    }
}
