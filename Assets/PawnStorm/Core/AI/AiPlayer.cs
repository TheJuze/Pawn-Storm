using System;
using System.Collections.Generic;
using System.Threading;

namespace PawnStorm.Core
{
    /// <summary>
    /// Expectimax search: move nodes alternate with duel chance nodes. A capture that needs a duel is worth
    /// P·value(success) + (1−P)·value(failure), P from <see cref="DuelMath"/>, the failure played by the current
    /// rules (defender relocation, bounce, wounds…; a promoting defender becomes a queen).
    /// Depth = plies (difficulty 1, 2, 3). Terminal positions (mate, stalemate, 50-move rule, threefold repetition,
    /// dead draw) are recognised at every node, including the horizon. MustMoveAgain retries keep their exclusions.
    /// Thread-safe per call: all search state lives in a per-call context over a private copy of the position.
    /// </summary>
    public sealed class AiPlayer
    {
        public const float MateScore = 1000f;

        readonly RuleSet _rules;
        readonly IRandom _random;
        readonly Func<float, float> _effectiveChance;
        readonly object _randomLock = new object();

        public int Depth { get; }
        /// <summary>Nodes visited by the last completed search (for tests and tuning).</summary>
        public long Nodes { get; private set; }

        /// <param name="effectiveChance">Maps the DuelMath chance to the chance the mini-games actually play with
        /// (e.g. Cards rounds to 5%); identity if null.</param>
        public AiPlayer(RuleSet rules, int depth, IRandom random, Func<float, float> effectiveChance = null)
        {
            _rules = rules.Clone();
            Depth = Math.Max(1, depth);
            _random = random;
            _effectiveChance = effectiveChance ?? (p => p);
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
        /// Ties within 0.01 pawn are broken at random.
        /// </summary>
        public Move ChooseMove(Position position, IReadOnlyList<Move> candidates, CancellationToken ct = default,
                               IReadOnlyCollection<Move> excluded = null, IReadOnlyDictionary<ulong, int> history = null,
                               DuelLedger ledger = null)
        {
            if (candidates.Count == 0) throw new InvalidOperationException("No legal moves");
            var ctx = new Context
            {
                Ct = ct,
                History = history,
                Ledger = _rules.TakebackDuelPolicy == TakebackDuelPolicy.ReplayRecorded ? ledger : null,
            };
            Position root = position.Clone();
            var best = new List<Move>();
            float bestValue = float.NegativeInfinity;
            foreach (Move m in candidates)
            {
                ct.ThrowIfCancellationRequested();
                float v = MoveValue(ctx, root, m, Depth, excluded);
                if (v > bestValue + 0.01f)
                {
                    bestValue = v;
                    best.Clear();
                    best.Add(m);
                }
                else if (v >= bestValue - 0.01f) best.Add(m);
            }
            Nodes = ctx.Nodes;
            lock (_randomLock) return best[_random.NextInt(best.Count)];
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
            float p;
            PieceType defenderPromotion = PieceType.Queen;
            if (ctx.Ledger != null && ctx.Ledger.TryGet(pos.Hash, m, out DuelLedger.Entry recorded))
            {
                if (recorded.Verdict == DuelVerdict.Success) return successValue;
                p = 0f;
                defenderPromotion = recorded.DefenderPromotion;
            }
            else p = _effectiveChance(DuelMath.Compute(pos, m, _rules).Chance);

            bool retry = _rules.CheckEscapeRule == CheckEscapeRule.MustMoveAgain && Attacks.InCheck(pos, us);
            Position failure = pos.Clone();
            DuelApplier.ApplyFailure(failure, m, _rules, defenderPromotion, passTurn: !retry);

            float failureValue;
            if (retry)
            {
                // Same side moves again and may not repeat this capture (nor earlier failed ones).
                var more = excluded != null ? new List<Move>(excluded) : new List<Move>();
                more.Add(m);
                failureValue = Search(ctx, failure, depth - 1, more);
            }
            else failureValue = -SearchTurn(ctx, failure, depth - 1);

            return p * successValue + (1f - p) * failureValue;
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
