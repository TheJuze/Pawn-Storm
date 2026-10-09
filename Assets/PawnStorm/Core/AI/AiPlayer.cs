using System;
using System.Collections.Generic;
using System.Threading;

namespace PawnStorm.Core
{
    /// <summary>
    /// Expectimax search: move nodes alternate with duel chance nodes. A capture that needs a duel is worth
    /// S·value(success) + T·value(tie: both die) + F·value(failure) with the mini-game odds, the failure played by the current
    /// rules (defender relocation, bounce, wounds…; a promoting defender becomes a queen).
    /// Depth = plies (difficulty 1, 2, 3). Terminal positions (mate, stalemate, 50-move rule, threefold repetition,
    /// dead draw, a LoseOnCheck loss) are recognised at every node, including the horizon. MustMoveAgain retries keep their exclusions.
    /// Thread-safe per call: all search state lives in a per-call context over a private copy of the position.
    /// </summary>
    public sealed class AiPlayer
    {
        public const float MateScore = 1000f;

        readonly RuleSet _rules;
        readonly IRandom _random;
        readonly Func<DuelBreakdown, DuelOdds> _odds;
        readonly OpeningBook _book;
        readonly float _variety;
        readonly object _randomLock = new object();

        public int Depth { get; }
        /// <summary>Nodes visited by the last completed search (for tests and tuning).</summary>
        public long Nodes { get; private set; }

        /// <param name="odds">Odds the mini-games actually play with (dice ties, Cards rounding…);
        /// the plain DuelMath chance with no ties if null.</param>
        /// <param name="book">Opening book played from while the position is in it; none if null.</param>
        /// <param name="variety">Moves up to this many pawns worse than the best may be picked, weighted toward the best,
        /// so games do not repeat; 0 = only the best (ties within 0.01).</param>
        public AiPlayer(RuleSet rules, int depth, IRandom random, Func<DuelBreakdown, DuelOdds> odds = null,
                        OpeningBook book = null, float variety = 0f)
        {
            _book = book;
            _variety = Math.Max(0f, variety);
            _rules = rules.Clone();
            Depth = Math.Max(1, depth);
            _random = random;
            _odds = odds ?? (b => b.IsAutoSuccess ? DuelOdds.Certain : DuelOdds.Binary(b.Chance));
        }

        sealed class Context
        {
            public CancellationToken Ct;
            public IReadOnlyDictionary<ulong, int> History;
            /// <summary>Recorded duel results (ReplayRecorded): such captures are certain, not a gamble.</summary>
            public DuelLedger Ledger;
            public readonly List<ulong> Path = new List<ulong>();
            public long Nodes;
        }

        /// <summary>
        /// Best move among <paramref name="candidates"/> (the session's legal moves). <paramref name="excluded"/> are
        /// this turn's failed MustMoveAgain captures; <paramref name="history"/> the game's repetition counts.
        /// A book move is played while the position is in the book; otherwise a random move within the variety margin of
        /// the best, the closer to the best the likelier (ties within 0.01 pawn always count as equal).
        /// </summary>
        public Move ChooseMove(Position position, IReadOnlyList<Move> candidates, CancellationToken ct = default,
                               IReadOnlyCollection<Move> excluded = null, IReadOnlyDictionary<ulong, int> history = null,
                               DuelLedger ledger = null)
        {
            if (candidates.Count == 0) throw new InvalidOperationException("No legal moves");
            if (_book != null && (excluded == null || excluded.Count == 0))
                lock (_randomLock)
                    if (_book.TryPick(position, candidates, _rules, _random, out Move bookMove)) return bookMove;
            var ctx = new Context
            {
                Ct = ct,
                History = history,
                Ledger = _rules.TakebackDuelPolicy == TakebackDuelPolicy.ReplayRecorded ? ledger : null,
            };
            Position root = position.Clone();
            var values = new float[candidates.Count];
            float bestValue = float.NegativeInfinity;
            for (int i = 0; i < candidates.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                values[i] = MoveValue(ctx, root, candidates[i], Depth, excluded);
                bestValue = Math.Max(bestValue, values[i]);
            }
            Nodes = ctx.Nodes;

            // Weight falls linearly from the best move to zero at the margin; ties get full weight.
            float margin = Math.Max(0.01f, _variety);
            var weights = new float[candidates.Count];
            float total = 0f;
            for (int i = 0; i < candidates.Count; i++)
            {
                float loss = bestValue - values[i];
                if (loss > margin) continue;
                weights[i] = loss <= 0.01f ? 1f : 1f - loss / margin;
                total += weights[i];
            }
            float r;
            lock (_randomLock) r = _random.NextInt(1 << 24) / (float)(1 << 24) * total;
            for (int i = 0; i < candidates.Count; i++)
            {
                if (weights[i] <= 0f) continue;
                if (r < weights[i]) return candidates[i];
                r -= weights[i];
            }
            for (int i = candidates.Count - 1; ; i--) if (weights[i] > 0f) return candidates[i]; // float rounding
        }

        /// <summary>Expected value of playing <paramref name="m"/> for the side to move, searching <paramref name="depth"/> plies.</summary>
        public float MoveValue(Position pos, Move m, int depth, CancellationToken ct = default) =>
            MoveValue(new Context { Ct = ct }, pos, m, depth, null);

        float MoveValue(Context ctx, Position pos, Move m, int depth, IReadOnlyCollection<Move> excluded)
        {
            Side us = pos.SideToMove;
            Position success = pos.Clone();
            success.MakeMove(m);
            float successValue = -SearchTurn(ctx, success, depth - 1);

            if (!m.IsCapture || DuelMath.IsAutoSuccess(pos, m, _rules)) return successValue;

            // A recorded duel (ReplayRecorded) will replay its verdict: no chance node.
            DuelOdds odds;
            PieceType defenderPromotion = PieceType.Queen;
            if (ctx.Ledger != null && ctx.Ledger.TryGet(pos.Hash, m, out DuelLedger.Entry recorded))
            {
                if (recorded.Verdict == DuelVerdict.Success) return successValue;
                odds = recorded.Verdict == DuelVerdict.Draw ? new DuelOdds(0f, 1f) : new DuelOdds(0f, 0f);
                defenderPromotion = recorded.DefenderPromotion;
            }
            else odds = _odds(DuelMath.Compute(pos, m, _rules));

            bool inCheck = _rules.CheckEscapeRule == CheckEscapeRule.MustMoveAgain && Attacks.InCheck(pos, us);
            float value = odds.Success * successValue;

            if (odds.Fail > 1e-6f)
            {
                Position failure = pos.Clone();
                DuelApplier.ApplyFailure(failure, m, _rules, defenderPromotion, passTurn: !inCheck);
                value += odds.Fail * AfterAttempt(ctx, failure, m, depth, excluded, retry: inCheck);
            }

            if (odds.Draw > 1e-6f && pos[m.From].Type != PieceType.King)
            {
                // Tie: both pieces die; still in check under MustMoveAgain = another go.
                Position tie = pos.Clone();
                DuelApplier.ApplyDraw(tie, m, passTurn: false);
                bool retry = inCheck && Attacks.InCheck(tie, us);
                if (!retry) tie.PassTurn();
                value += odds.Draw * AfterAttempt(ctx, tie, m, depth, excluded, retry);
            }
            return value;
        }

        /// <summary>Value for the attacker after a capture attempt that did not succeed.</summary>
        float AfterAttempt(Context ctx, Position after, Move m, int depth, IReadOnlyCollection<Move> excluded, bool retry)
        {
            if (!retry)
            {
                // LoseOnCheck: handing the move over with one's own king in check loses the game.
                if (_rules.RiskyCapturePolicy == RiskyCapturePolicy.LoseOnCheck && Attacks.InCheck(after, after.SideToMove.Opponent()))
                    return -MateScore - depth;
                return -SearchTurn(ctx, after, depth - 1);
            }
            // Same side moves again and may not repeat this capture (nor earlier failed ones).
            var more = excluded != null ? new List<Move>(excluded) : new List<Move>();
            more.Add(m);
            return Search(ctx, after, depth - 1, more);
        }

        /// <summary>A position at a turn boundary: checks threefold repetition against game history plus the search path.</summary>
        float SearchTurn(Context ctx, Position pos, int depth)
        {
            ulong h = pos.Hash;
            int seen = 0;
            if (ctx.History != null) ctx.History.TryGetValue(h, out seen);
            foreach (ulong x in ctx.Path) if (x == h) seen++;
            if (seen + 1 >= 3) return 0f;

            ctx.Path.Add(h);
            try { return Search(ctx, pos, depth, null); }
            finally { ctx.Path.RemoveAt(ctx.Path.Count - 1); }
        }

        /// <summary>Value of <paramref name="pos"/> for its side to move (negamax convention).</summary>
        float Search(Context ctx, Position pos, int depth, IReadOnlyCollection<Move> excluded)
        {
            ctx.Nodes++;
            if ((ctx.Nodes & 1023) == 0) ctx.Ct.ThrowIfCancellationRequested();

            if (StatusEvaluator.IsInsufficientMaterial(pos)) return 0f;

            if (depth <= 0)
            {
                // Terminal test at the horizon: cheap early-exit legality check.
                if (!LegalMoves.HasAny(pos, _rules, excluded)) return NoMoves(pos, 0);
                if (pos.HalfmoveClock >= 100) return 0f;
                return Evaluator.Evaluate(pos, pos.SideToMove, _rules);
            }

            List<Move> moves = LegalMoves.Generate(pos, _rules, excluded);
            if (moves.Count == 0) return NoMoves(pos, depth);
            if (pos.HalfmoveClock >= 100) return 0f; // mate outranks the 50-move rule, checked first above

            float best = float.NegativeInfinity;
            foreach (Move m in moves)
            {
                float v = MoveValue(ctx, pos, m, depth, excluded);
                if (v > best) best = v;
            }
            return best;
        }

        /// <summary>Mated (sooner = worse: the remaining depth rewards the quickest mate) or stalemate.</summary>
        static float NoMoves(Position pos, int depth) =>
            Attacks.InCheck(pos, pos.SideToMove) ? -MateScore - depth : 0f;

        /// <summary>Static evaluation for draw offers: the AI accepts when this is ≤ −1 for its side.</summary>
        public static float StaticEvaluation(Position pos, Side side, RuleSet rules) => Evaluator.Evaluate(pos, side, rules);
    }
}
