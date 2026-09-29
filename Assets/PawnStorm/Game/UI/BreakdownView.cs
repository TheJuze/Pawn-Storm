using System.Globalization;
using PawnStorm.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace PawnStorm.Game
{
    /// <summary>
    /// Visual duel breakdown, one row per side: the piece's power, ⚡ underdog bonus, ⚓ defender's underdog bonus
    /// (resilience), 🛡 support, 🗡 pressure, then "= total" in one column (attack green, defence red); the player's
    /// win / tie / lose odds and an icon legend below.
    /// </summary>
    public static class BreakdownView
    {
        // Glyphs the bundled Noto fonts can draw (🔰 cannot).
        public const string UnderdogIcon = "⚡";
        public const string DefenderUnderdogIcon = "⚓";
        public const string SupportIcon = "🛡";
        public const string PressureIcon = "🗡";
        public const string AttackIcon = "⚔";
        public const string BlockedIcon = "⛔";
        public const string WarningIcon = "⚠";

        /// <param name="odds">Odds the players actually play with (the mini-game's).</param>
        /// <param name="me">Whose win / tie / lose the odds line shows.</param>
        /// <param name="dialogs">Shows what each term is made of on hover; null = no hover (e.g. inside a tooltip).</param>
        public static VisualElement Build(GameAssets assets, DuelBreakdown b, Side attacker, DuelOdds odds, Side me, Dialogs dialogs = null, Msg mateWarning = null)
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

            // The rows block is as wide as the longer row and centred; the shorter row is right-aligned in it, so both
            // "= total" columns line up.
            VisualElement rows = Ui.El("bd-rows", root);
            VisualElement att = Row(rows, out VisualElement attTerms);
            Base(assets, dialogs, attTerms, b.AttackerType, attacker, b.AttackerBase);
            if (b.Underdog > 0.001f)
                Formula(Term(dialogs, attTerms, "+", UnderdogIcon, F(b.Underdog), "bd-underdog", L.T("duel.underdog")), b.Underdog, b.DefenderBase, b.AttackerBase);
            Total(att, b.Attack, "bd-attack");

            VisualElement def = Row(rows, out VisualElement defTerms);
            Base(assets, dialogs, defTerms, b.DefenderType, defender, b.DefenderBase);
            if (b.DefenderUnderdog > 0.001f)
                Formula(Term(dialogs, defTerms, "+", DefenderUnderdogIcon, F(b.DefenderUnderdog), "bd-defender-underdog", L.T("duel.defender_underdog")), b.DefenderUnderdog, b.AttackerBase, b.DefenderBase);
            // Shown whenever there are helpers, even if their total rounds down to 0 (the popup explains why).
            if (HasSupport(b))
                Helpers(assets, Term(dialogs, defTerms, "+", SupportIcon, F(b.Support), "bd-support", L.T("duel.support")), b.Supporters, defender, "+", b.Support);
            if (HasPressure(b))
                Helpers(assets, Term(dialogs, defTerms, "−", PressureIcon, F(b.Pressure), "bd-pressure", L.T("duel.pressure")), b.Pressers, attacker, "−", b.Pressure);
            Total(def, b.Defense, "bd-defense");

            root.Add(MyOdds(odds, attacker, me));
            Legend(root, b, dialogs);

            if (mateWarning != null)
                Ui.Lbl($"{WarningIcon} {L.T(mateWarning)}", "bd-warning", root);

            return root;
        }

        /// <summary>"80% win · 7% tie · 13% lose" for <paramref name="me"/>; no tie part when a tie cannot happen.</summary>
        public static VisualElement MyOdds(DuelOdds odds, Side attacker, Side me)
        {
            bool attacking = me == attacker;
            VisualElement row = Ui.El("bd-odds");
            Ui.Lbl(L.T("duel.mine.win", Pct(attacking ? odds.Success : odds.Fail)), "bd-odds-win", row);
            if (odds.Draw >= 0.0005f) Ui.Lbl(L.T("duel.mine.tie", Pct(odds.Draw)), "bd-odds-tie", row);
            Ui.Lbl(L.T("duel.mine.lose", Pct(attacking ? odds.Fail : odds.Success)), "bd-odds-lose", row);
            return row;
        }

        /// <summary>Who attacks whom: both pieces, large, with ⚔ between them.</summary>
        public static VisualElement Matchup(GameAssets assets, DuelBreakdown b, Side attacker)
        {
            VisualElement row = Ui.El("bd-matchup");
            Ui.PieceIcon(assets, b.AttackerType, attacker, "bd-matchup-piece", row);
            Ui.Lbl(AttackIcon, "bd-matchup-text", row);
            Ui.PieceIcon(assets, b.DefenderType, attacker.Opponent(), "bd-matchup-piece", row);
            return row;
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

        /// <summary>
        /// "+ 🛡 3" chip; returns the content of its hover popup, headed by the term's name. The popup goes through the
        /// dialogs' pointer tooltip, which is drawn above every window.
        /// </summary>
        static VisualElement Term(Dialogs dialogs, VisualElement row, string sign, string icon, string value, string cls, string name)
        {
            VisualElement t = Ui.El("bd-term " + cls, row);
            Ui.Lbl(sign, "bd-sign", t);
            Ui.Lbl(icon, "bd-icon", t);
            Ui.Lbl(value, "bd-value", t);
            VisualElement pop = Ui.El("bd-pop");
            Ui.Lbl($"{icon} {name}", "bd-pop-title", pop);
            Hover(dialogs, t, () => pop);
            return pop;
        }

        /// <summary>Underdog-style bonus: "½ × (9 − 1) = 4".</summary>
        static void Formula(VisualElement pop, float bonus, float stronger, float weaker)
        {
            float k = bonus / (stronger - weaker);
            Ui.Lbl($"{F(k)} × ({F(stronger)} − {F(weaker)}) = {F(bonus)}", "bd-pop-line", pop);
        }

        /// <summary>One line per helper ("+4.5 ♛"), then how the sum became the term (rounded down, capped).</summary>
        static void Helpers(GameAssets assets, VisualElement pop, System.Collections.Generic.List<(PieceType Type, float Share)> helpers, Side side, string sign, float total)
        {
            float sum = 0f;
            foreach (var (type, share) in helpers)
            {
                VisualElement line = Ui.El("bd-pop-helper", pop);
                Ui.Lbl($"{sign}{F(share)}", "bd-pop-line", line);
                Ui.PieceIcon(assets, type, side, "bd-pop-piece", line);
                sum += share;
            }
            if (Mathf.Abs(sum - total) > 0.001f) Ui.Lbl($"Σ {F(sum)} → {F(total)}", "bd-pop-line bd-pop-sum", pop);
        }

        static bool HasSupport(DuelBreakdown b) => b.Support > 0.001f || b.Supporters.Count > 0;
        static bool HasPressure(DuelBreakdown b) => b.Pressure > 0.001f || b.Pressers.Count > 0;

        static VisualElement Row(VisualElement root, out VisualElement terms)
        {
            VisualElement row = Ui.El("bd-row", root);
            terms = Ui.El("bd-terms", row);
            return row;
        }

        /// <summary>The piece's own power as a chip like the terms: its icon and value; hover names it.</summary>
        static void Base(GameAssets assets, Dialogs dialogs, VisualElement terms, PieceType type, Side side, float power)
        {
            VisualElement chip = Ui.El("bd-term bd-base", terms);
            Ui.PieceIcon(assets, type, side, "bd-base-piece", chip);
            Ui.Lbl(F(power), "bd-value", chip);
            Hover(dialogs, chip, () => Ui.Lbl($"{L.T(PieceNames.Name(type))}: {F(power)}", "bd-pop-title"));
        }

        static void Total(VisualElement row, float value, string cls)
        {
            Ui.Lbl("=", "bd-eq", row);
            Ui.Lbl(F(value), "bd-total " + cls, row);
        }

        /// <summary>Legend: only the icons shown above; hovering one explains it.</summary>
        static void Legend(VisualElement root, DuelBreakdown b, Dialogs dialogs)
        {
            VisualElement row = Ui.El("bd-legend", root);
            // Same colours as the badges above.
            void Item(string icon, string key, string cls)
            {
                Label l = Ui.Lbl(icon, "bd-legend-item " + cls, row);
                Hover(dialogs, l, () => Ui.Lbl($"{icon} {L.T(key)}", "bd-pop-title"));
            }
            if (b.Underdog > 0.001f) Item(UnderdogIcon, "duel.legend.underdog", "bd-underdog");
            if (b.DefenderUnderdog > 0.001f) Item(DefenderUnderdogIcon, "duel.legend.defender_underdog", "bd-defender-underdog");
            if (HasSupport(b)) Item(SupportIcon, "duel.legend.support", "bd-support");
            if (HasPressure(b)) Item(PressureIcon, "duel.legend.pressure", "bd-pressure");
            if (row.childCount == 0) row.RemoveFromHierarchy();
        }

        /// <summary>Shows <paramref name="content"/> in the pointer tooltip while the pointer is over <paramref name="target"/>.</summary>
        static void Hover(Dialogs dialogs, VisualElement target, System.Func<VisualElement> content)
        {
            if (dialogs == null) return;
            target.RegisterCallback<PointerEnterEvent>(e => dialogs.ShowTooltip(content(), e.position));
            target.RegisterCallback<PointerLeaveEvent>(_ => dialogs.HideTooltip());
        }

        static string F(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);
    }
}
