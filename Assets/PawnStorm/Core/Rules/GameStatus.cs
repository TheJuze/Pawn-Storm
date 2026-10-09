namespace PawnStorm.Core
{
    public enum GameResult : byte { Ongoing, WhiteWins, BlackWins, Draw }

    public enum GameEndReason : byte
    {
        None,
        Checkmate,
        Stalemate,
        ThreefoldRepetition,
        FiftyMoveRule,
        InsufficientMaterial,
        Timeout,
        /// <summary>Flag fell but the opponent has only a king.</summary>
        TimeoutVsLoneKing,
        Resignation,
        DrawAgreement,
        Aborted,
        /// <summary>Online: the opponent lost the connection and did not come back in time.</summary>
        OpponentLeft,
        /// <summary>RiskyCapturePolicy.LoseOnCheck: a failed capture left the attacker's own king in check.</summary>
        FailedCaptureCheck,
    }

    public readonly struct GameStatus
    {
        public readonly GameResult Result;
        public readonly GameEndReason Reason;
        public readonly bool InCheck;

        public GameStatus(GameResult result, GameEndReason reason, bool inCheck)
        {
            Result = result;
            Reason = reason;
            InCheck = inCheck;
        }

        public bool IsOver => Result != GameResult.Ongoing;

        public static GameStatus Ongoing(bool inCheck) => new GameStatus(GameResult.Ongoing, GameEndReason.None, inCheck);
        public static GameStatus Win(Side winner, GameEndReason reason, bool inCheck = false) =>
            new GameStatus(winner == Side.White ? GameResult.WhiteWins : GameResult.BlackWins, reason, inCheck);
        public static GameStatus Draw(GameEndReason reason, bool inCheck = false) => new GameStatus(GameResult.Draw, reason, inCheck);

        public override string ToString() => IsOver ? $"{Result} ({Reason})" : InCheck ? "Ongoing (check)" : "Ongoing";
    }

    /// <summary>Decides whether a position ends the game. The caller supplies legal move count and repetition count.</summary>
    public static class StatusEvaluator
    {
        public static GameStatus Evaluate(Position pos, int legalMoveCount, int repetitionCount)
        {
            Side stm = pos.SideToMove;
            bool inCheck = Attacks.InCheck(pos, stm);

            if (legalMoveCount == 0)
                return inCheck ? GameStatus.Win(stm.Opponent(), GameEndReason.Checkmate, true)
                               : GameStatus.Draw(GameEndReason.Stalemate);
            if (IsInsufficientMaterial(pos)) return GameStatus.Draw(GameEndReason.InsufficientMaterial, inCheck);
            if (repetitionCount >= 3) return GameStatus.Draw(GameEndReason.ThreefoldRepetition, inCheck);
            if (pos.HalfmoveClock >= 100) return GameStatus.Draw(GameEndReason.FiftyMoveRule, inCheck);
            return GameStatus.Ongoing(inCheck);
        }

        /// <summary>
        /// Neither side can ever mate: K v K, K+minor v K, or only bishops left that all stand on one square colour.
        /// </summary>
        public static bool IsInsufficientMaterial(Position pos)
        {
            int minors = 0, knights = 0, lightBishops = 0, darkBishops = 0;
            for (int sq = 0; sq < 64; sq++)
            {
                Piece p = pos[sq];
                switch (p.Type)
                {
                    case PieceType.Pawn:
                    case PieceType.Rook:
                    case PieceType.Queen:
                        return false;
                    case PieceType.Knight:
                        minors++; knights++;
                        break;
                    case PieceType.Bishop:
                        minors++;
                        if (Squares.IsLight(sq)) lightBishops++; else darkBishops++;
                        break;
                }
            }
            if (minors <= 1) return true;
            return knights == 0 && (lightBishops == 0 || darkBishops == 0);
        }

        /// <summary>True if <paramref name="side"/> has nothing but its king (used for the timeout-draw rule).</summary>
        public static bool HasOnlyKing(Position pos, Side side)
        {
            for (int sq = 0; sq < 64; sq++)
            {
                Piece p = pos[sq];
                if (!p.IsNone && p.Side == side && p.Type != PieceType.King) return false;
            }
            return true;
        }
    }
}
