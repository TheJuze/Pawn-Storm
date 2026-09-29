using System.Globalization;
using PawnStorm.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace PawnStorm.Game
{
    /// <summary>
    /// Visual duel breakdown: piece icons, ⚡ underdog bonus, 🔰 defender's underdog bonus (resilience), 🛡 support, ⚔ pressure,
    /// attack total in green, defence total in red, and an attack / tie / defence odds bar.
    /// </summary>
    public static class BreakdownView
    {
        public const string UnderdogIcon = "⚡";
        public const string DefenderUnderdogIcon = "🔰";
        public const string SupportIcon = "🛡";
        public const string PressureIcon = "⚔";
        public const string BlockedIcon = "⛔";
        public const string WarningIcon = "⚠";

        /// <param name="odds">Odds the players actually play with (the mini-game's).</param>
        /// <param name="showOdds">False when the caller shows the odds its own way.</param>
        public static VisualElement Build(GameAssets assets, DuelBreakdown b, Side attacker, DuelOdds odds, Msg mateWarning = null, bool showOdds = true)
        {
            VisualElement root = Ui.El("bd");
            Side defender = attacker.Opponent();

            if (b.IsAutoSuccess)
            {
                VisualElement row = Ui.El("bd-row", root);
                Ui.PieceIcon(assets, b.AttackerType, attacker, "bd-piece", row);
                Ui.Lbl(L.T("duel.auto_success"), "bd-auto", row);
                Ui.PieceIcon(assets, b.DefenderType, defender, "bd-piece", row);
                return root;
            }

            VisualElement att = Ui.El("bd-row", root);
            Ui.PieceIcon(assets, b.AttackerType, attacker, "bd-piece", att);
            Ui.Lbl($"{L.T(PieceNames.Name(b.AttackerType))} {F(b.AttackerBase)}", "bd-text", att);
            if (b.Underdog > 0.001f) Term(att, "+", UnderdogIcon, F(b.Underdog), L.T("duel.underdog"), "bd-underdog");
            Ui.Lbl("=", "bd-eq", att);
            Ui.Lbl(F(b.Attack), "bd-total bd-attack", att);

            VisualElement def = Ui.El("bd-row", root);
            Ui.PieceIcon(assets, b.DefenderType, defender, "bd-piece", def);
            Ui.Lbl($"{L.T(PieceNames.Name(b.DefenderType))} {F(b.DefenderBase)}", "bd-text", def);
            if (b.DefenderUnderdog > 0.001f) Term(def, "+", DefenderUnderdogIcon, F(b.DefenderUnderdog), L.T("duel.defender_underdog"), "bd-defender-underdog");
            if (b.Support > 0.001f) Term(def, "+", SupportIcon, F(b.Support), L.T("duel.support", b.SupportCount), "bd-support");
            if (b.Pressure > 0.001f) Term(def, "−", PressureIcon, F(b.Pressure), L.T("duel.pressure", b.PressureCount), "bd-pressure");
            Ui.Lbl("=", "bd-eq", def);
            Ui.Lbl(F(b.Defense), "bd-total bd-defense", def);

            if (showOdds) root.Add(OddsBar(odds));

            if (mateWarning != null)
                Ui.Lbl($"{WarningIcon} {L.T(mateWarning)}", "bd-warning", root);

            return root;
        }

        /// <summary>Attack (green) / tie (grey, both die) / defence (red) bar with percentages.</summary>
        public static VisualElement OddsBar(DuelOdds odds)
        {
            VisualElement bar = Ui.El("bd-bar");
            Segment(bar, "bd-bar-attack", odds.Success, L.T("duel.odds.attack"));
            Segment(bar, "bd-bar-tie", odds.Draw, L.T("duel.odds.tie"));
            Segment(bar, "bd-bar-defense", odds.Fail, L.T("duel.odds.defense"));
            return bar;
        }

        static void Segment(VisualElement bar, string cls, float p, string caption)
        {
            if (p < 0.0005f) return;
            VisualElement s = Ui.El(cls, bar);
            s.style.flexGrow = p;
            s.style.flexBasis = 0;
            s.tooltip = $"{caption} {Pct(p)}";
            if (p >= 0.3f) Ui.Lbl($"{caption} {Pct(p)}", "bd-bar-label", s);
            else if (p >= 0.1f) Ui.Lbl(Pct(p), "bd-bar-label", s);
        }

        public static string Pct(float p) => Mathf.RoundToInt(p * 100f) + "%";

        /// <summary>"⛔ Can't capture" card with the rule that blocks the capture.</summary>
        public static VisualElement Blocked(string reason)
        {
            VisualElement root = Ui.El("bd");
            Ui.Lbl($"{BlockedIcon} {L.T("duel.blocked_title")}", "bd-blocked-title", root);
            Ui.Lbl(reason, "bd-blocked-text", root);
            return root;
        }

        static void Term(VisualElement row, string sign, string icon, string value, string caption, string cls)
        {
            VisualElement t = Ui.El("bd-term " + cls, row);
            Ui.Lbl(sign, "bd-sign", t);
            Ui.Lbl(icon, "bd-icon", t);
            Ui.Lbl(value, "bd-value", t);
            Ui.Lbl(caption, "bd-caption", t);
        }

        static string F(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);
    }
}
