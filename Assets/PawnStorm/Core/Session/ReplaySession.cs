using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace PawnStorm.Core
{
    /// <summary>
    /// A finished game from the local history, shown read-only: the game is over, nobody can move or make offers, the
    /// clocks show how the game ended. Lets the game screen browse, reopen duels and export it like a live game.
    /// </summary>
    public sealed class ReplaySession : IGameSession
    {
        readonly PlayerInfo[] _players;
        readonly IReadOnlyList<IDuelResolver> _resolvers;

        /// <param name="game">A game read in full by <see cref="PgnReader.Read"/>.</param>
        public ReplaySession(PgnGame game, IReadOnlyList<IDuelResolver> resolvers)
        {
            if (game?.Record == null) throw new ArgumentException("The game must be read in full", nameof(game));
            _resolvers = resolvers != null && resolvers.Count > 0 ? resolvers : new IDuelResolver[] { new InstantResolver() };
            Record = game.Record;
            PlayerKind KindOf(Side s) => game.Mode == SessionMode.VsAI && s != game.HumanSide ? PlayerKind.AI : PlayerKind.Human;
            _players = new[] { new PlayerInfo(game.White, KindOf(Side.White)), new PlayerInfo(game.Black, KindOf(Side.Black)) };
            Clock = new ChessClock(game.TimeControl, new StopwatchTimeSource());
            Clock.Restore(new ClockSnapshot { White = game.ClockLeft(Side.White), Black = game.ClockLeft(Side.Black), Running = -1 });
            LastDuel = Record.Turns.SelectMany(t => t.Attempts).LastOrDefault(a => a.Turn.HadDuel);
        }

        public GameRecord Record { get; }
        public Match Match => Record.Match;
        public RuleSet Rules => Record.Rules;
        public ChessClock Clock { get; }
        public SessionPhase Phase => SessionPhase.GameOver;
        public PlayerInfo Player(Side side) => _players[(int)side];
        public PlyRecord LastDuel { get; }
        public Side? PendingDrawOfferTo => null;
        public Side? PendingTakebackTo => null;

        // Nothing changes in a finished game.
        public event Action Changed { add { } remove { } }
        public event Action<Msg> Notice { add { } remove { } }

        public void Start() { }
        public bool CanMove(Side side) => false;
        public Task<bool> SubmitMove(Move move) => Task.FromResult(false);
        public DuelOdds PreviewOdds(Move capture) => DuelResolvers.Expected(Rules, _resolvers, Match.Preview(capture));
        public DuelOdds PreviewOdds(Position pos, Move capture) => DuelResolvers.Expected(Rules, _resolvers, DuelMath.Compute(pos, capture, Rules));

        public bool CanOfferDraw(Side side) => false;
        public void OfferDraw(Side side) { }
        public void RespondDraw(bool accept) { }
        public bool CanRequestTakeback(Side side) => false;
        public void RequestTakeback(Side side) { }
        public void RespondTakeback(bool accept) { }
        public bool CanAbort => false;
        public void Abort() { }
        public void Resign(Side side) { }
        public void Tick() { }
    }
}
