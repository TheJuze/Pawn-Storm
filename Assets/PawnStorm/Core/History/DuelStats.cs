using System.Collections.Generic;

namespace PawnStorm.Core
{
    /// <summary>One side's duel results over a game. A tie counts for neither side.</summary>
    public struct SideDuelStats
    {
        public int Attacks, AttacksWon, AttackTies;
        public int Defenses, DefensesHeld, DefenseTies;
        /// <summary>Sum of the win chances the player had: attack success as attacker, attack failure as defender.</summary>
        public float ExpectedWins;

        public int Duels => Attacks + Defenses;
        public int Wins => AttacksWon + DefensesHeld;
        public int Ties => AttackTies + DefenseTies;
    }

    /// <summary>Duel statistics for the end of the game: who won how many duels and how lucky that was.</summary>
    public static class DuelStats
    {
        public static SideDuelStats[] Compute(IEnumerable<TurnRecord> turns)
        {
            var s = new SideDuelStats[2];
            foreach (TurnRecord turn in turns)
                foreach (PlyRecord ply in turn.Attempts)
                {
                    TurnResult t = ply.Turn;
                    if (!t.HadDuel) continue;
                    int a = (int)t.MoverSide, d = (int)t.MoverSide.Opponent();
                    DuelOdds odds = ply.Odds;
                    s[a].Attacks++;
                    s[d].Defenses++;
                    s[a].ExpectedWins += odds.Success;
                    s[d].ExpectedWins += odds.Fail;
                    switch (t.Verdict)
                    {
                        case DuelVerdict.Success: s[a].AttacksWon++; break;
                        case DuelVerdict.Draw: s[a].AttackTies++; s[d].DefenseTies++; break;
                        default: s[d].DefensesHeld++; break;
                    }
                }
            return s;
        }
    }
}
