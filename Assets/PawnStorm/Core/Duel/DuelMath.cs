using System;
using System.Collections.Generic;

namespace PawnStorm.Core
{
    /// <summary>Attack success chance of a capture. All arithmetic in float, as specified.</summary>
    public static class DuelMath
    {
        /// <summary>
        /// Full breakdown for capture <paramref name="m"/> in <paramref name="pos"/> (side to move attacks).
        /// Support/pressure are counted for the square the victim stands on (en passant: the pawn's square).
        /// </summary>
        public static DuelBreakdown Compute(Position pos, Move m, RuleSet r)
        {
            int victimSq = m.VictimSquare;
            Piece attacker = pos[m.From];
            Piece defender = pos[victimSq];
            if (attacker.IsNone || defender.IsNone || attacker.Side == defender.Side)
                throw new ArgumentException($"{m} is not a capture in this position");

            var b = new DuelBreakdown
            {
                AttackerType = attacker.Type,
                DefenderType = defender.Type,
                AttackerSquare = m.From,
                VictimSquare = victimSq,
            };

            if (IsAutoSuccess(pos, m, r))
            {
                b.IsAutoSuccess = true;
                b.RawChance = b.Chance = 1f;
                return b;
            }

            float a = r.Power(attacker);
            float d = r.Power(defender);

            var supporters = new List<int>(8);
            Attacks.CollectAttackers(pos, victimSq, defender.Side, supporters);
            if (!r.IgnorePinsForSupport) supporters.RemoveAll(sq => IsPinnedAgainst(pos, sq, victimSq));

            var pressers = new List<int>(8);
            Attacks.CollectAttackers(pos, victimSq, attacker.Side, pressers);
            pressers.Remove(m.From);
            if (!r.IgnorePinsForSupport) pressers.RemoveAll(sq => IsPinnedAgainst(pos, sq, victimSq));

            float support = Amount(pos, supporters, r, r.DefenderSupportPerPiece, r.DefenderSupportCap, b.Supporters);
            float pressure = Amount(pos, pressers, r, r.PressurePerPiece, r.PressureCap, b.Pressers);

            b.AttackerBase = a;
            b.DefenderBase = d;
            b.SupportCount = supporters.Count;
            b.PressureCount = pressers.Count;
            b.Support = support;
            b.Pressure = pressure;
            Fill(b, a, d, support, pressure, r);
            return b;
        }

        /// <summary>The formula alone, for given powers and already-capped support/pressure.</summary>
        public static DuelBreakdown FromValues(float a, float d, float support, float pressure, RuleSet r)
        {
            var b = new DuelBreakdown { AttackerBase = a, DefenderBase = d, Support = support, Pressure = pressure };
            Fill(b, a, d, support, pressure, r);
            return b;
        }

        static void Fill(DuelBreakdown b, float a, float d, float support, float pressure, RuleSet r)
        {
            float underdog = a < d ? r.UnderdogK * (d - a) : 0f;
            float attack = a + underdog;
            float defenderUnderdog = d < a ? r.DefenderUnderdogK * (a - d) : 0f;
            float defense = Math.Max(0f, d + defenderUnderdog + support - pressure);
            float raw = (attack + 1f) / (attack + defense + 2f);
            b.Underdog = underdog;
            b.DefenderUnderdog = defenderUnderdog;
            b.Attack = attack;
            b.Defense = defense;
            b.RawChance = raw;
            b.MinChance = r.MinChance;
            b.Chance = Clamp(raw, r.MinChance);
        }

        public static float Clamp(float p, float minChance) => Math.Min(Math.Max(p, minChance), 1f - minChance);

        /// <summary>Capped total of the helpers on <paramref name="pieces"/>; each helper's share goes to <paramref name="shares"/>.</summary>
        static float Amount(Position pos, List<int> pieces, RuleSet r, float perPiece, float cap, List<(PieceType, float)> shares)
        {
            float sum = 0f;
            foreach (int sq in pieces)
            {
                // Base power: a helper's wounds do not weaken its support.
                float share = r.SupportMode == SupportMode.Flat ? perPiece : r.SupportFactor * r.BasePower(pos[sq].Type);
                shares.Add((pos[sq].Type, share));
                sum += share;
            }
            if (r.SupportMode == SupportMode.Proportional) sum = (float)Math.Floor(sum + 1e-4f); // the total is rounded down
            return Math.Min(cap, sum);
        }

        /// <summary>
        /// No duel happens: duels are off, or (CheckEscapeRule.AutoSuccess) the side to move is in check
        /// and this capture takes a checking piece. Caller is responsible for the move being legal on success.
        /// </summary>
        public static bool IsAutoSuccess(Position pos, Move m, RuleSet r)
        {
            if (!r.DuelsEnabled) return true;
            if (r.CheckEscapeRule != CheckEscapeRule.AutoSuccess) return false;
            Side us = pos.SideToMove;
            int king = pos.KingSquare(us);
            if (king < 0) return false;
            var checkers = new List<int>(2);
            Attacks.CollectAttackers(pos, king, us.Opponent(), checkers);
            return checkers.Contains(m.VictimSquare);
        }

        /// <summary>
        /// A non-king piece is pinned for support purposes if moving it onto <paramref name="target"/>
        /// would open any new attack on its own king.
        /// </summary>
        public static bool IsPinnedAgainst(Position pos, int sq, int target)
        {
            Piece p = pos[sq];
            if (p.Type == PieceType.King) return false;
            Position trial = pos.Clone();
            trial.Clear(sq);
            trial.Set(target, p);
            return Attacks.AddsKingAttacker(pos, trial, p.Side);
        }
    }
}
