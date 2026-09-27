using System.Collections.Generic;
using System.Text;

namespace PawnStorm.Core
{
    /// <summary>Standard Algebraic Notation plus Pawn Storm duel marks (✓43%, ✗43% ⇄f3 / ↩ / † / ⚕).</summary>
    public static class San
    {
        public static char PieceLetter(PieceType t) => t switch
        {
            PieceType.Knight => 'N', PieceType.Bishop => 'B', PieceType.Rook => 'R',
            PieceType.Queen => 'Q', PieceType.King => 'K', _ => ' '
        };

        /// <summary>SAN of <paramref name="m"/> without check marks. <paramref name="legal"/> = legal moves in <paramref name="before"/> (for disambiguation).</summary>
        public static string Core(Position before, Move m, IReadOnlyList<Move> legal)
        {
            if ((m.Flags & MoveFlags.CastleKing) != 0) return "O-O";
            if ((m.Flags & MoveFlags.CastleQueen) != 0) return "O-O-O";

            Piece p = before[m.From];
            var sb = new StringBuilder(8);
            if (p.Type == PieceType.Pawn)
            {
                if (m.IsCapture) sb.Append((char)('a' + Squares.File(m.From))).Append('x');
                sb.Append(Squares.Name(m.To));
                if (m.IsPromotion) sb.Append('=').Append(PieceLetter(m.Promotion));
                return sb.ToString();
            }

            sb.Append(PieceLetter(p.Type));
            AppendDisambiguation(sb, before, m, p, legal);
            if (m.IsCapture) sb.Append('x');
            sb.Append(Squares.Name(m.To));
            return sb.ToString();
        }

        static void AppendDisambiguation(StringBuilder sb, Position before, Move m, Piece p, IReadOnlyList<Move> legal)
        {
            bool ambiguous = false, sameFile = false, sameRank = false;
            var seen = new HashSet<int>();
            foreach (Move o in legal)
            {
                if (o.To != m.To || o.From == m.From || !seen.Add(o.From)) continue;
                Piece q = before[o.From];
                if (q.Type != p.Type || q.Side != p.Side) continue;
                ambiguous = true;
                if (Squares.File(o.From) == Squares.File(m.From)) sameFile = true;
                if (Squares.Rank(o.From) == Squares.Rank(m.From)) sameRank = true;
            }
            if (!ambiguous) return;
            if (!sameFile) sb.Append((char)('a' + Squares.File(m.From)));
            else if (!sameRank) sb.Append((char)('1' + Squares.Rank(m.From)));
            else sb.Append(Squares.Name(m.From));
        }

        /// <summary>"#" if the mover just mated, "+" if the mover's opponent is now in check, else "".</summary>
        public static string CheckSuffix(Position after, Side mover, GameStatus statusAfter)
        {
            Side opp = mover.Opponent();
            if (statusAfter.Reason == GameEndReason.Checkmate && after.SideToMove == opp) return "#";
            return Attacks.InCheck(after, opp) ? "+" : "";
        }

        /// <summary>Duel mark for one attempt, e.g. "✓43%", "✗43% ⇄f3", "✗43% ⇄a1=N", "½43% ††" (tie, both died). Empty when no duel was fought.</summary>
        public static string DuelMark(TurnResult t, float chance)
        {
            if (!t.HadDuel) return "";
            int pct = (int)System.Math.Round(chance * 100f);
            if (t.Verdict == DuelVerdict.Success) return $"✓{pct}%";
            if (t.Verdict == DuelVerdict.Draw) return $"½{pct}% ††";
            string tail = t.Failure.Result switch
            {
                FailResult.DefenderTookSquare => "⇄" + Squares.Name(t.Failure.DefenderTo)
                    + (t.Failure.DefenderPromotion != PieceType.None ? "=" + PieceLetter(t.Failure.DefenderPromotion) : ""),
                FailResult.Bounced => "↩",
                FailResult.KingBounced => "↩",
                FailResult.AttackerDied => "†",
                FailResult.DefenderPinnedStayed => "†",
                FailResult.AttackerWounded => "⚕",
                _ => ""
            };
            return $"✗{pct}% {tail}";
        }
    }
}
