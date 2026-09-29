using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace PawnStorm.Core
{
    /// <summary>
    /// Human against the expectimax AI. The AI searches via <see cref="IAiRunner"/> (a background thread by default) over a copy of the position;
    /// its move is applied on the caller's synchronization context (Unity main thread) and dropped if the
    /// game moved on meanwhile. Takebacks are immediate (limited by TakebackLimitVsAI); draw offers are
    /// answered at once: accepted when the AI's static evaluation is ≤ −1.
    /// </summary>
    public sealed class VsAISession : GameSessionBase
    {
        public const float DrawAcceptThreshold = -1f;

        readonly Side _human;
        readonly Side _ai;
        readonly AiPlayer _player;
        readonly int _minThinkMs;
        readonly IAiRunner _runner;
        int _takebacksUsed;

        /// <summary>Last AI search task (tests await it).</summary>
        public Task AiTask { get; private set; } = Task.CompletedTask;
        public int TakebacksUsed => _takebacksUsed;
        public Side HumanSide => _human;

        public VsAISession(RuleSet rules, TimeControl timeControl, ITimeSource time, IRandom random, IDuelInteraction duels,
                           Side humanSide, int level, IReadOnlyList<IDuelResolver> resolvers = null,
                           string humanName = "You", string aiName = null, Position start = null, int minThinkMs = 350,
                           IAiRunner runner = null)
            : base(rules,
                   humanSide == Side.White ? new PlayerInfo(humanName, PlayerKind.Human) : new PlayerInfo(aiName ?? AiName(level), PlayerKind.AI),
                   humanSide == Side.Black ? new PlayerInfo(humanName, PlayerKind.Human) : new PlayerInfo(aiName ?? AiName(level), PlayerKind.AI),
                   timeControl, time, random, duels, resolvers, start)
        {
            _human = humanSide;
            _ai = humanSide.Opponent();
            int depth = Math.Max(1, Math.Min(3, level));
            _player = new AiPlayer(Rules, depth, new SeededRandom(unchecked((ulong)random.NextInt(int.MaxValue))),
                                   OddsFor(Rules, Resolvers), OpeningBook.Default, VarietyFor(depth));
            _minThinkMs = minThinkMs;
            _runner = runner ?? ThreadPoolAiRunner.Instance;
        }

        static string AiName(int level) => $"AI · level {level}";

        /// <summary>How much worse than the best (in pawns) a move may be and still get picked: weaker levels vary more.</summary>
        public static float VarietyFor(int depth) => depth switch { 1 => 0.4f, 2 => 0.2f, _ => 0.1f };

        /// <summary>Odds duels are really played with: the configured mini-game's, or the average in RandomEachDuel mode.</summary>
        public static Func<DuelBreakdown, DuelOdds> OddsFor(RuleSet rules, IReadOnlyList<IDuelResolver> resolvers) =>
            b => DuelResolvers.Expected(rules, resolvers, b);

        protected override void OnPositionReady()
        {
            if (Phase == SessionPhase.GameOver || Match.Position.SideToMove != _ai) return;
            AiTask = Think();
        }

        async Task Think()
        {
            int version = Version;
            CancellationToken ct = Cancellation;
            SetPhase(SessionPhase.AiThinking);

            Position snapshot = Match.Position.Clone();
            var candidates = new List<Move>(Match.LegalMoves);
            var excluded = new List<Move>(Match.ExcludedThisTurn);
            var history = new Dictionary<ulong, int>(Match.Repetitions);
            DuelLedger ledger = Record.Ledger.Clone();
            Move move;
            try
            {
                Task delay = _minThinkMs > 0 ? _runner.Delay(_minThinkMs, ct) : Task.CompletedTask;
                move = await _runner.Search(() => _player.ChooseMove(snapshot, candidates, ct, excluded, history, ledger), ct);
                await delay;
            }
            catch (OperationCanceledException) { return; }

            if (IsStale(version)) return;
            SetPhase(SessionPhase.AwaitingMove, notify: false);
            await PlayMove(move);
        }

        public override bool CanRequestTakeback(Side side)
        {
            if (side != _human) return false;
            if (Rules.TakebackLimitVsAI >= 0 && _takebacksUsed >= Rules.TakebackLimitVsAI) return false;
            return base.CanRequestTakeback(side);
        }

        /// <summary>Against the AI a takeback happens at once: the player's move and the AI's reply are undone.</summary>
        protected override void HandleTakebackRequest(Side from)
        {
            if (FlagFell()) return; // an expired clock is not undone by a takeback
            _takebacksUsed++;
            DoTakeback(from);
        }

        public override bool CanOfferDraw(Side side) => side == _human && base.CanOfferDraw(side);

        protected override void HandleDrawOffer(Side from)
        {
            if (FlagFell()) return; // timeout outranks an agreement
            float eval = AiPlayer.StaticEvaluation(Match.Position, _ai, Rules);
            if (eval <= DrawAcceptThreshold) Finish(GameStatus.Draw(GameEndReason.DrawAgreement));
            else
            {
                Notify(new Msg("notice.ai_declined_draw"));
                RaiseChanged();
            }
        }
    }
}
