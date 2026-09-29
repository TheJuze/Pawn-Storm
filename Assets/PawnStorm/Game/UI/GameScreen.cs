using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PawnStorm.Core;
using UnityEngine;
using UnityEngine.UIElements;
using Position = PawnStorm.Core.Position;

namespace PawnStorm.Game
{
    public interface IScreen
    {
        VisualElement Root { get; }
        void Tick();
        void Dispose();
    }

    public enum GameMode { HotSeat, VsAI }

    /// <summary>How to (re)start a game.</summary>
    public sealed class GameConfig
    {
        public GameMode Mode = GameMode.HotSeat;
        public TimeControl TimeControl = TimeControl.Minutes(10);
        public RuleSet Rules = new RuleSet();
        public Side HumanSide = Side.White;
        public int AiLevel = 2;
        /// <summary>Optional start position (FEN); null = standard start.</summary>
        public string StartFen;
    }

    /// <summary>
    /// The game screen (lichess-like): board, player panels with clocks, move list with navigation, game buttons,
    /// info block, dialogs and the mini-game overlay. Talks to the game only through <see cref="IGameSession"/>.
    /// </summary>
    public sealed class GameScreen : IScreen
    {
        const int Live = int.MaxValue;

        readonly AppRoot _app;
        readonly GameAssets _assets;
        readonly GameConfig _config;
        readonly IGameSession _s;
        readonly Dialogs _dialogs;
        readonly MiniGameHost _host;
        readonly CancellationTokenSource _life = new CancellationTokenSource();
        readonly GameInput _input = GameInput.Create();

        readonly BoardView _board;
        readonly PlayerPanel _top, _bottom;
        readonly MoveListView _moves;
        readonly Label _infoTurn, _infoCheck, _infoDuel, _infoHover;
        readonly Button _takeback, _abort, _draw, _resign, _openDuel;

        bool _flipped;
        int _view = Live;
        int _selected = -1;
        /// <summary>The selected piece was pressed again: a release without dragging unselects it.</summary>
        bool _deselectOnRelease;
        /// <summary>Piece looked at without moving it (enemy, or any piece off your turn): its capture chances.</summary>
        int _inspected = -1;
        Side _inspectedSide;
        readonly List<Move> _threats = new List<Move>(), _threatsBlocked = new List<Move>();
        Position _threatPos;
        int _hover = -1;
        Vector2 _hoverPos;
        int _seenAttempts;
        bool _endShown;
        readonly bool[] _lowBeeped = new bool[2];
        CancellationTokenSource _drawDialog, _takebackDialog, _picker;

        public VisualElement Root { get; }

        public GameScreen(AppRoot app, GameConfig config)
        {
            _app = app;
            _assets = app.Assets;
            _config = config;

            Root = Ui.El("game-screen");
            Root.RegisterCallback<GeometryChangedEvent>(e => Root.EnableInClassList("portrait", e.newRect.width < e.newRect.height));

            VisualElement boardArea = Ui.El("board-area", Root);
            VisualElement boardWrap = Ui.El("board-wrap", boardArea);
            _board = new BoardView(_assets) { ShowCoordinates = app.Settings.coordinates };
            boardWrap.Add(_board);
            boardWrap.RegisterCallback<GeometryChangedEvent>(e =>
            {
                float size = Mathf.Floor(Mathf.Min(e.newRect.width, e.newRect.height));
                _board.style.width = size;
                _board.style.height = size;
            });

            VisualElement side = Ui.El("side-panel", Root);
            _top = new PlayerPanel(_assets);
            side.Add(_top);

            VisualElement movesBox = Ui.El("moves-box", side);
            _moves = new MoveListView();
            movesBox.Add(_moves);
            VisualElement nav = Ui.El("nav-row", movesBox);
            Ui.Btn("⏮", () => SetView(-1), "btn nav", nav);
            Ui.Btn("◀", () => StepView(-1), "btn nav", nav);
            Ui.Btn("▶", () => StepView(+1), "btn nav", nav);
            Ui.Btn("⏭", () => SetView(Live), "btn nav", nav);

            VisualElement actions = Ui.El("actions-row", side);
            _takeback = Ui.Btn("↶", OnTakeback, "btn action", actions);
            _takeback.tooltip = L.T("action.takeback");
            _abort = Ui.Btn("✖", () => _s.Abort(), "btn action", actions);
            _abort.tooltip = L.T("action.abort");
            _draw = Ui.Btn("½", () => _s.OfferDraw(ActorForOffers), "btn action", actions);
            _draw.tooltip = L.T("action.offer_draw");
            _resign = Ui.Btn("⚑", OnResign, "btn action", actions);
            _resign.tooltip = L.T("action.resign");
            Button menu = Ui.Btn("≡", OnMenu, "btn action", actions);
            menu.tooltip = L.T("action.menu");

            _bottom = new PlayerPanel(_assets);
            side.Add(_bottom);
            foreach (PlayerPanel p in new[] { _top, _bottom })
            {
                p.Advantage.RegisterCallback<PointerEnterEvent>(e => _dialogs.ShowTooltip(MaterialHint(), e.position));
                p.Advantage.RegisterCallback<PointerLeaveEvent>(_ => _dialogs.HideTooltip());
            }

            VisualElement info = Ui.El("info-box", side);
            _infoTurn = Ui.Lbl("", "info-turn", info);
            _infoCheck = Ui.Lbl("", "info-check", info);
            _infoDuel = Ui.Lbl("", "info-duel", info);
            _openDuel = Ui.Btn(L.T("action.open_duel"), OpenShownDuel, "btn info-open-duel", info);
            _infoHover = Ui.Lbl("", "info-hover", info);

            VisualElement overlay = Ui.El("overlay", Root);
            overlay.pickingMode = PickingMode.Ignore;
            _dialogs = new Dialogs(overlay, _assets);
            _dialogs.ShowElementTooltips(Root);
            _host = new MiniGameHost(_assets, overlay, app.transform, _dialogs, SaveAutoStart);

            _s = CreateSession(config, _host);
            _s.Changed += Refresh;
            _s.Notice += OnNotice;

            _board.SquareClicked += OnSquareClicked;
            _board.SquareHovered += OnSquareHovered;
            _board.CanDrag = sq => sq == _selected && IsLive && _dialogs.OpenCount == 0 && _s.CanMove(SideToMove);
            _board.PieceDropped += OnPieceDropped;
            _board.PressReleased += OnPressReleased;
            _moves.TurnClicked += OnTurnClicked;
            _moves.TurnHovered += OnTurnHovered;

            Refresh();
            _s.Start(); // an AI playing white moves now
        }

        IGameSession CreateSession(GameConfig c, IDuelInteraction host)
        {
            List<IDuelResolver> resolvers = _app.Resolvers();
            var random = new SeededRandom((ulong)DateTime.Now.Ticks);
            var time = new StopwatchTimeSource();
            if (c.Mode == GameMode.VsAI)
                return new VsAISession(c.Rules, c.TimeControl, time, random, host, c.HumanSide, c.AiLevel, resolvers,
                    humanName: L.T("player.you"), aiName: L.T("player.ai_level", c.AiLevel), start: Start(c),
                    runner: MainThreadAiRunner.ForPlatform);
            return new LocalHotSeatSession(c.Rules, c.TimeControl, time, random, host, resolvers,
                whiteName: L.T("side.white"), blackName: L.T("side.black"), start: Start(c));
        }

        static Position Start(GameConfig c) => string.IsNullOrEmpty(c.StartFen) ? null : Fen.Parse(c.StartFen);

        void OnNotice(Msg message) => _dialogs.Toast(L.T(message));

        // ---- who acts from this device ----

        Side? SingleHuman
        {
            get
            {
                bool w = _s.Player(Side.White).Kind == PlayerKind.Human, b = _s.Player(Side.Black).Kind == PlayerKind.Human;
                return w && !b ? Side.White : b && !w ? Side.Black : (Side?)null;
            }
        }

        Side SideToMove => _s.Match.Position.SideToMove;
        /// <summary>Draw offers and resignation come from the local human, or on a shared device from the side to move.</summary>
        Side ActorForOffers => SingleHuman ?? SideToMove;
        /// <summary>A takeback is asked by the player who just moved.</summary>
        Side ActorForTakeback => SingleHuman ?? SideToMove.Opponent();
        Side BottomSide => _flipped ? (SingleHuman ?? Side.White).Opponent() : SingleHuman ?? Side.White;
        bool IsLive => _view == Live || _view >= _s.Record.Turns.Count - 1;

        // ---- refresh ----

        void Refresh()
        {
            IReadOnlyList<TurnRecord> turns = _s.Record.Turns;
            bool live = IsLive;
            int shownTurn = live ? turns.Count - 1 : _view;
            Position shown = live ? _s.Match.Position : _s.Record.PositionAfter(_view);
            if (!live || !_s.CanMove(SideToMove)) _selected = -1;

            _board.Flipped = BottomSide == Side.Black; // the bottom player's pieces sit at the bottom
            _board.SetPosition(shown);
            _board.ClearHighlights();
            if (shownTurn >= 0)
            {
                TurnResult last = turns[shownTurn].Attempts[turns[shownTurn].Attempts.Count - 1].Turn;
                _board.Mark(last.Move.From, "last-move");
                _board.Mark(last.Move.To, "last-move");
            }
            // Both kings: a failed attack can leave the attacker's own king in check while the opponent moves.
            foreach (Side s in new[] { Side.White, Side.Black })
                if (shown.KingSquare(s) >= 0 && Attacks.InCheck(shown, s)) _board.Mark(shown.KingSquare(s), "in-check");
            if (_selected >= 0)
            {
                _board.Mark(_selected, "selected");
                foreach (Move m in _s.Match.LegalMoves.Where(m => m.From == _selected))
                    _board.Mark(m.To, m.IsCapture ? "target-capture" : "target");
                // Captures the rules forbid: red ring; hover/click tells why.
                // Allowed captures whose failure could mate you: orange ring.
                foreach (Move m in _s.Match.LegalMoves.Where(m => m.From == _selected && m.IsCapture && _s.Match.MateWarning(m) != null))
                    _board.Mark(m.To, "target-risky");
                foreach (Move m in BlockedCapturesFrom(_selected))
                    _board.Mark(m.To, "target-blocked");
                // Baldur's Gate style: chance to win each capture in the corner of the target.
                foreach (Move m in _s.Match.LegalMoves.Where(m => m.From == _selected && m.IsCapture))
                    OddsBadge(m.VictimSquare, _s.PreviewOdds(m));
                if (!_s.Match.LegalMoves.Any(m => m.From == _selected)) _board.Mark(_selected, "no-moves");
            }
            Piece inspected = _inspected >= 0 ? _s.Match.Position[_inspected] : Piece.None;
            if (_inspected >= 0 && (!live || inspected.IsNone || inspected.Side != _inspectedSide))
                _inspected = -1; // the piece has gone
            if (_inspected >= 0)
            {
                PieceThreats.Captures(_s.Match, _inspected, _threats, _threatsBlocked, out _threatPos);
                _board.Mark(_inspected, "inspected");
                foreach (Move m in _threatsBlocked) _board.Mark(m.To, "target-blocked");
                foreach (Move m in _threats)
                {
                    _board.Mark(m.To, "target-capture");
                    OddsBadge(m.VictimSquare, _s.PreviewOdds(_threatPos, m));
                }
            }
            if (_hover >= 0) _board.Mark(_hover, "hovered");

            List<TurnRecord> upTo = turns.Take(shownTurn + 1).ToList();
            FillPanel(_bottom, BottomSide, shown, upTo);
            FillPanel(_top, BottomSide.Opponent(), shown, upTo);
            UpdateClocks();

            _moves.Rebuild(turns, live ? turns.Count - 1 : _view);

            bool over = _s.Phase == SessionPhase.GameOver;
            _takeback.SetEnabled(!over && _s.CanRequestTakeback(ActorForTakeback));
            _abort.SetEnabled(_s.CanAbort);
            _draw.SetEnabled(!over && _s.CanOfferDraw(ActorForOffers));
            _resign.SetEnabled(!over);

            RefreshInfo(live);
            PlaySounds();
            HandlePendingRequests();
            if (over) _picker?.Cancel(); // an open promotion picker is meaningless now
            if (over && !_endShown)
            {
                _endShown = true;
                _app.Sfx.GameEnd();
                ShowEndDialog();
            }
        }

        /// <summary>Attack chance in the corner of the target, coloured for the attacker.</summary>
        void OddsBadge(int sq, DuelOdds odds)
        {
            int pct = Mathf.RoundToInt(odds.Success * 100f);
            _board.Badge(sq, pct + "%", pct >= 60 ? "good" : pct >= 35 ? "even" : "bad");
        }

        void FillPanel(PlayerPanel panel, Side side, Position shown, List<TurnRecord> turns)
        {
            bool over = _s.Phase == SessionPhase.GameOver;
            bool toMove = !over && _s.Match.Position.SideToMove == side;
            panel.SetPlayer(_s.Player(side).Name, toMove, toMove && _s.Phase == SessionPhase.AiThinking);
            var captured = MaterialBalance.Grouped(MaterialBalance.CapturedBy(turns, side));
            panel.SetMaterial(captured, side.Opponent(), MaterialBalance.FormatAdvantage(MaterialBalance.Advantage(shown, side, _s.Rules)));
        }

        string MaterialHint()
        {
            RuleSet r = _s.Rules;
            return L.T("hint.material", F(r.PawnPower), F(r.KnightPower), F(r.BishopPower), F(r.RookPower), F(r.QueenPower));
        }

        static string F(float v) => v.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);

        void UpdateClocks()
        {
            ChessClock c = _s.Clock;
            foreach (Side side in new[] { Side.White, Side.Black })
            {
                PlayerPanel panel = side == BottomSide ? _bottom : _top;
                TimeSpan left = c.Remaining(side);
                bool running = c.Running == side;
                bool low = !c.IsUnlimited && ClockFormat.IsLow(left);
                panel.SetClock(ClockFormat.Format(left), running, low, !c.IsUnlimited);

                if (low && running && !_lowBeeped[(int)side])
                {
                    _lowBeeped[(int)side] = true;
                    _app.Sfx.LowTime();
                }
                else if (!low) _lowBeeped[(int)side] = false;
            }
        }

        void RefreshInfo(bool live)
        {
            GameStatus st = _s.Match.Status;
            Side stm = SideToMove;
            string turn;
            if (_s.Phase == SessionPhase.GameOver) turn = UiText.ResultLine(st);
            else if (SingleHuman is Side h) turn = L.T("status.you_play", UiText.SideIns(h), L.T(stm == h ? "status.your_move" : "status.opponent_move"));
            else turn = L.T("status.side_to_move", UiText.SideGen(stm));
            if (_s.Phase == SessionPhase.Dueling) turn += " · " + L.T("status.dueling");
            else if (_s.Phase == SessionPhase.AwaitingPromotion) turn += " · " + L.T("status.choosing_promotion");
            else if (_s.Match.IsRetry && _s.Phase != SessionPhase.GameOver) turn += " · " + L.T("status.retry");
            if (!live) turn = L.T("status.history_view", turn);
            _infoTurn.text = turn;
            Position now = _s.Match.Position;
            Side other = stm.Opponent();
            _infoCheck.text = _s.Phase == SessionPhase.GameOver ? ""
                : st.InCheck ? L.T("status.check")
                : now.KingSquare(other) >= 0 && Attacks.InCheck(now, other) ? L.T("status.check_to", UiText.SideGen(other)) : "";
            var duel = DuelForView();
            bool ownTurn = !live && duel.HasValue && duel.Value.turn == _view;
            _infoDuel.text = duel.HasValue ? L.T(ownTurn ? "status.duel_this_turn" : "status.last_duel", UiText.DuelSummary(duel.Value.ply)) : "";
            _openDuel.style.display = duel.HasValue ? DisplayStyle.Flex : DisplayStyle.None;
            _infoHover.text = HoverText(out _);
        }

        void PlaySounds()
        {
            int attempts = _s.Record.Turns.Sum(t => t.Attempts.Count);
            if (attempts > _seenAttempts && attempts > 0)
            {
                TurnRecord lastTurn = _s.Record.Turns[_s.Record.Turns.Count - 1];
                TurnResult t = lastTurn.Attempts[lastTurn.Attempts.Count - 1].Turn;
                if (t.HadDuel) { if (t.Verdict == DuelVerdict.Success) _app.Sfx.DuelWon(); else _app.Sfx.DuelLost(); }
                else if (t.Move.IsCapture) _app.Sfx.Capture();
                else _app.Sfx.Move();
                if (IsLive) PuffDestroyed(t);
                _board.ClearAnnotations(); // the plan was for the previous position
                if (_view != Live) _view = Live; // a new move brings the view back to the game
            }
            _seenAttempts = attempts;
        }

        /// <summary>"Poof" on every square where a piece died in this attempt.</summary>
        void PuffDestroyed(TurnResult t)
        {
            if (!t.Move.IsCapture) return;
            if (t.Verdict == DuelVerdict.Success || t.Verdict == DuelVerdict.Draw) _board.Puff(t.Move.VictimSquare, t.Victim);
            bool attackerDied = t.Verdict == DuelVerdict.Draw
                || t.Failure.Result is FailResult.DefenderTookSquare or FailResult.DefenderPinnedStayed or FailResult.AttackerDied;
            if (attackerDied) _board.Puff(t.Move.From, t.Mover);
        }

        // ---- board input ----

        void OnSquareClicked(int sq)
        {
            _deselectOnRelease = false;
            if (!IsLive) { SetView(Live); return; }
            if (_dialogs.OpenCount > 0) return;
            Side stm = SideToMove;
            Piece p = _s.Match.Position[sq];
            if (!_s.CanMove(stm)) { Inspect(sq); return; }

            if (_selected >= 0 && MoveOrExplain(_selected, sq)) return;
            if (!p.IsNone && p.Side != stm) { Inspect(sq); return; }
            // Pressing the selected piece again may start a drag: it is let go only on a plain click (release).
            if (sq == _selected) { _deselectOnRelease = true; return; }
            // Any own piece can be selected; one without moves is marked and says why.
            _inspected = -1;
            _selected = !p.IsNone ? sq : -1;
            if (_selected >= 0 && !_s.Match.LegalMoves.Any(m => m.From == sq)) _dialogs.Toast(NoMovesReason(sq), 3f);
            Refresh();
        }

        /// <summary>
        /// Plays <paramref name="from"/>→<paramref name="to"/> if legal, or explains why a capture there is forbidden.
        /// False when the square is neither (the click or drop means something else).
        /// </summary>
        bool MoveOrExplain(int from, int to)
        {
            if (_s.Match.LegalMoves.Any(m => m.From == from && m.To == to))
            {
                _ = TryMove(from, to);
                return true;
            }
            Move blocked = BlockedCapturesFrom(from).FirstOrDefault(m => m.To == to);
            if (!blocked.IsCapture) return false;
            _dialogs.Toast($"{BreakdownView.BlockedIcon} {WhyIllegal(blocked)}", 6f);
            return true;
        }

        /// <summary>A dragged piece released over a square: the same as clicking that square, except it never selects.</summary>
        void OnPieceDropped(int from, int to)
        {
            _deselectOnRelease = false;
            if (to < 0 || to == from || from != _selected || !IsLive || _dialogs.OpenCount > 0 || !_s.CanMove(SideToMove)) return;
            MoveOrExplain(from, to);
        }

        void OnPressReleased(int sq)
        {
            if (!_deselectOnRelease || sq != _selected) return;
            _deselectOnRelease = false;
            _selected = -1;
            Refresh();
        }

        /// <summary>The auto-start checkbox of a duel window: kept for this game and saved for the next ones.</summary>
        void SaveAutoStart(bool on)
        {
            _s.Rules.DuelAutoStart = on;
            _app.Settings.rules.DuelAutoStart = on;
            _app.SaveSettings();
        }

        /// <summary>Shows (or, clicked again, hides) the capture chances of a piece that is not being moved.</summary>
        void Inspect(int sq)
        {
            Piece p = _s.Match.Position[sq];
            _selected = -1;
            _inspected = !p.IsNone && sq != _inspected ? sq : -1;
            _inspectedSide = p.Side;
            Refresh();
        }

        async Task TryMove(int from, int to)
        {
            try
            {
                List<Move> candidates = _s.Match.LegalMoves.Where(m => m.From == from && m.To == to).ToList();
                Move move = candidates[0];
                if (candidates.Count > 1)
                {
                    _picker = CancellationTokenSource.CreateLinkedTokenSource(_life.Token);
                    PieceType choice;
                    try { choice = await _dialogs.PickPromotion(SideToMove, L.T("dialog.promotion.title"), _picker.Token); }
                    finally
                    {
                        bool cancelled = _picker.IsCancellationRequested;
                        _picker.Dispose();
                        _picker = null;
                        if (cancelled) choice = PieceType.None;
                    }
                    if (choice == PieceType.None) return; // game ended while choosing
                    move = candidates.FirstOrDefault(m => m.Promotion == choice);
                    if (!_s.Match.LegalMoves.Contains(move)) return;
                }
                _selected = -1;
                _hover = -1;
                _dialogs.HideTooltip();
                Msg mate = _s.Match.MateWarning(move);
                if (mate != null)
                {
                    bool sure = await _dialogs.Confirm(L.T("dialog.risky_capture.title"),
                        L.T("dialog.risky_capture.text", L.T(mate)), L.T("action.attack"), L.T("action.cancel"), _life.Token);
                    if (!sure) return;
                }
                await _s.SubmitMove(move);
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { Debug.LogException(e); }
            finally
            {
                if (!_life.IsCancellationRequested) Refresh();
            }
        }

        void OnSquareHovered(int sq, Vector2 pos)
        {
            _hover = sq;
            _hoverPos = pos;
            string text = HoverText(out VisualElement tooltip);
            _infoHover.text = text;
            if (tooltip != null) _dialogs.ShowTooltip(tooltip, pos); else _dialogs.HideTooltip();
            Refresh();
        }

        /// <summary>Pseudo-legal captures from <paramref name="from"/> that the rules forbid.</summary>
        List<Move> BlockedCapturesFrom(int from)
        {
            var pseudo = new List<Move>();
            MoveGenerator.GeneratePseudoLegal(_s.Match.Position, pseudo);
            return pseudo.Where(m => m.From == from && m.IsCapture && !_s.Match.LegalMoves.Contains(m)).ToList();
        }

        /// <summary>"No moves: …" with the rule that stops the piece (pin, check, blocked capture) if there is one.</summary>
        string NoMovesReason(int from)
        {
            var pseudo = new List<Move>();
            MoveGenerator.GeneratePseudoLegal(_s.Match.Position, pseudo);
            Move first = pseudo.FirstOrDefault(m => m.From == from);
            return first.From == from && first.To != first.From
                ? $"{BreakdownView.BlockedIcon} {L.T("hint.no_moves_reason", WhyIllegal(first))}"
                : $"{BreakdownView.BlockedIcon} {L.T("hint.no_moves_none")}";
        }

        string WhyIllegal(Move m) => WhyIllegal(_s.Match.Position, m);

        string WhyIllegal(Position pos, Move m)
        {
            // Retry exclusions belong to the live position only.
            IReadOnlyCollection<Move> excluded = pos == _s.Match.Position ? _s.Match.ExcludedThisTurn : null;
            Msg reason = LegalityExplainer.WhyIllegal(pos, m, _s.Rules, excluded);
            return reason != null ? L.T(reason) : L.T("illegal.unavailable");
        }

        /// <summary>
        /// Hovered enemy piece: the visual breakdown of the best legal capture (or the selected piece's),
        /// or — if every capture of it is forbidden — the rule that forbids it.
        /// </summary>
        string HoverText(out VisualElement tooltip)
        {
            tooltip = null;
            if (_hover < 0 || !IsLive) return "";
            if (_inspected >= 0) return InspectHoverText(out tooltip);
            if (_s.Phase != SessionPhase.AwaitingMove) return "";
            Side stm = SideToMove;
            Position pos = _s.Match.Position;
            // Chances only for the selected piece: nothing is shown before a piece is chosen.
            if (!_s.CanMove(stm) || _selected < 0) return "";
            // Its capture destinations count too (en passant lands on an empty square).
            bool Aims(Move m) => m.IsCapture && m.From == _selected && (m.To == _hover || m.VictimSquare == _hover);

            var captures = _s.Match.LegalMoves.Where(Aims).ToList();
            if (captures.Count == 0)
            {
                var pseudo = new List<Move>();
                MoveGenerator.GeneratePseudoLegal(pos, pseudo);
                Move blocked = pseudo.FirstOrDefault(Aims);
                if (!blocked.IsCapture) return "";
                string reason = WhyIllegal(blocked);
                tooltip = BreakdownView.Blocked(reason);
                return $"{BreakdownView.BlockedIcon} {L.T("hint.blocked_capture", L.T(PieceNames.Name(pos[blocked.From].Type)), Squares.Name(blocked.From), Squares.Name(_hover), reason)}";
            }
            Move best = captures.OrderByDescending(m => _s.PreviewOdds(m).Success).First();
            DuelOdds odds = _s.PreviewOdds(best);
            Piece attacker = pos[best.From];
            DuelBreakdown b = _s.Match.Preview(best);
            tooltip = BreakdownView.Build(_assets, b, stm, odds, _s.Match.MateWarning(best));
            return OddsLine(b, odds, attacker.Type, best.From);
        }

        /// <summary>Hover over a target of the inspected piece: the same breakdown, from that piece's side.</summary>
        string InspectHoverText(out VisualElement tooltip)
        {
            tooltip = null;
            bool Aims(Move m) => m.To == _hover || m.VictimSquare == _hover;
            var captures = _threats.Where(Aims).ToList();
            if (captures.Count == 0)
            {
                Move blocked = _threatsBlocked.FirstOrDefault(Aims);
                if (!blocked.IsCapture) return "";
                string reason = WhyIllegal(_threatPos, blocked);
                tooltip = BreakdownView.Blocked(reason);
                return $"{BreakdownView.BlockedIcon} {L.T("hint.blocked_capture", L.T(PieceNames.Name(_threatPos[blocked.From].Type)), Squares.Name(blocked.From), Squares.Name(_hover), reason)}";
            }
            Move best = captures.OrderByDescending(m => _s.PreviewOdds(_threatPos, m).Success).First();
            DuelOdds odds = _s.PreviewOdds(_threatPos, best);
            DuelBreakdown b = DuelMath.Compute(_threatPos, best, _s.Rules);
            tooltip = BreakdownView.Build(_assets, b, _inspectedSide, odds);
            return OddsLine(b, odds, _threatPos[best.From].Type, best.From);
        }

        static string OddsLine(DuelBreakdown b, DuelOdds odds, PieceType attacker, int from)
        {
            string who = $"{L.T(PieceNames.Name(attacker))} {Squares.Name(from)}";
            return b.IsAutoSuccess
                ? L.T("hint.auto_success_takes", who)
                : $"{L.T("duel.odds.attack")} {BreakdownView.Pct(odds.Success)}"
                  + (odds.Draw > 0.0005f ? $" · {L.T("duel.odds.tie")} {BreakdownView.Pct(odds.Draw)}" : "")
                  + $" · {L.T("duel.odds.defense")} {BreakdownView.Pct(odds.Fail)} ({who})";
        }

        void OnTurnHovered(int index, Vector2 pos)
        {
            if (index < 0 || index >= _s.Record.Turns.Count) { _dialogs.HideTooltip(); return; }
            var duels = _s.Record.Turns[index].Attempts.Where(a => a.Turn.HadDuel).ToList();
            if (duels.Count == 0) { _dialogs.HideTooltip(); return; }
            VisualElement box = Ui.El("tooltip-stack");
            foreach (PlyRecord a in duels)
            {
                Ui.Lbl(a.Notation, "tooltip-heading", box);
                box.Add(BreakdownView.Build(_assets, a.Turn.Duel, a.Turn.MoverSide, a.Odds));
                string cls = a.Turn.Verdict == DuelVerdict.Success ? "win" : a.Turn.Verdict == DuelVerdict.Draw ? "tie" : "lose";
                Ui.Lbl(UiText.DuelSummary(a), "tooltip-result " + cls, box);
            }
            _dialogs.ShowTooltip(box, pos);
        }

        // ---- history navigation ----

        /// <summary>Duel to show in the info box: the shown turn's (history view) or the latest one up to it.</summary>
        (PlyRecord ply, int turn)? DuelForView()
        {
            IReadOnlyList<TurnRecord> turns = _s.Record.Turns;
            int last = IsLive ? turns.Count - 1 : _view;
            for (int i = last; i >= 0; i--)
                for (int j = turns[i].Attempts.Count - 1; j >= 0; j--)
                    if (turns[i].Attempts[j].Turn.HadDuel) return (turns[i].Attempts[j], i);
            return null;
        }

        void OpenShownDuel()
        {
            var duel = DuelForView();
            if (duel.HasValue) _ = OpenDuel(duel.Value.turn);
        }

        /// <summary>Reopens the duel window(s) of a turn from the history, read-only.</summary>
        async Task OpenDuel(int turn)
        {
            if (_host.DuelOpen || _dialogs.OpenCount > 0) return;
            TurnRecord t = _s.Record.Turns[turn];
            try
            {
                foreach (PlyRecord a in t.Attempts.Where(x => x.Turn.HadDuel).ToList())
                    await _dialogs.ShowPanel(DuelReplayView.Build(_assets, a, t.MoveNumber), _life.Token);
            }
            catch (OperationCanceledException) { }
        }

        /// <summary>Click on a move: shows that position; a second click on the shown move with a duel opens the duel.</summary>
        void OnTurnClicked(int index)
        {
            int shown = IsLive ? _s.Record.Turns.Count - 1 : _view;
            if (index == shown && index >= 0 && _s.Record.Turns[index].HadDuel) { _ = OpenDuel(index); return; }
            SetView(index);
        }

        void SetView(int index)
        {
            int count = _s.Record.Turns.Count;
            _view = index >= count - 1 ? Live : Math.Max(-1, index);
            _selected = -1;
            _inspected = -1;
            Refresh();
        }

        void StepView(int delta)
        {
            int count = _s.Record.Turns.Count;
            int current = _view == Live ? count - 1 : _view;
            SetView(current + delta);
        }

        // ---- buttons ----

        void OnTakeback() => _s.RequestTakeback(ActorForTakeback);

        async void OnResign()
        {
            Side side = ActorForOffers;
            bool yes = await _dialogs.Confirm(L.T("dialog.resign.title"), L.T("dialog.resign.text", UiText.SideNom(side)), L.T("action.resign"), L.T("action.cancel"), _life.Token);
            if (yes) _s.Resign(side);
        }

        async void OnMenu()
        {
            string sound = L.T(_app.Sfx.Enabled ? "menu.sound_on" : "menu.sound_off");
            string coords = L.T(_board.ShowCoordinates ? "menu.coords_on" : "menu.coords_off");
            int pick = await _dialogs.Choice(L.T("menu.title"), null, _life.Token,
                L.T("menu.flip_board"), sound, coords, L.T("menu.export_pgn"), L.T("menu.duel_stats"), L.T("menu.exit_to_menu"), L.T("action.close"));
            switch (pick)
            {
                case 0: _flipped = !_flipped; Refresh(); break;
                case 1: _app.Sfx.Enabled = _app.Settings.sound = !_app.Sfx.Enabled; _app.SaveSettings(); break;
                case 2: _board.ShowCoordinates = _app.Settings.coordinates = !_board.ShowCoordinates; _app.SaveSettings(); break;
                case 3: ExportPgn(); break;
                case 4: ShowDuelStats(); break;
                case 5: _app.ShowMainMenu(); break;
            }
        }

        void ExportPgn()
        {
            try
            {
                string pgn = Pgn.Write(_s.Record, new PgnInfo
                {
                    White = _s.Player(Side.White).Name,
                    Black = _s.Player(Side.Black).Name,
                    TimeControl = _s.Clock.Control,
                });
                string dir = Path.Combine(Application.persistentDataPath, "pgn");
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, $"pawnstorm_{DateTime.Now:yyyyMMdd_HHmmss}.pgn");
                File.WriteAllText(path, pgn);
                GUIUtility.systemCopyBuffer = pgn;
                _dialogs.Toast(L.T("toast.pgn_saved", path), 5f);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                _dialogs.Toast(L.T("toast.pgn_save_failed", e.Message), 5f);
            }
        }

        // ---- requests from the other player (same device) ----

        void HandlePendingRequests()
        {
            if (_s.PendingDrawOfferTo is Side drawTo && _drawDialog == null && _s.Player(drawTo).Kind == PlayerKind.Human)
                _ = AskDraw(drawTo);
            else if (_s.PendingDrawOfferTo == null && _drawDialog != null) _drawDialog.Cancel();

            if (_s.PendingTakebackTo is Side tbTo && _takebackDialog == null && _s.Player(tbTo).Kind == PlayerKind.Human)
                _ = AskTakeback(tbTo);
            else if (_s.PendingTakebackTo == null && _takebackDialog != null) _takebackDialog.Cancel();
        }

        async Task AskDraw(Side to)
        {
            _drawDialog = CancellationTokenSource.CreateLinkedTokenSource(_life.Token);
            try
            {
                bool yes = await _dialogs.Confirm(L.T("dialog.draw_offer.title"),
                    L.T("dialog.draw_offer.text", UiText.SideNom(to.Opponent()), UiText.SideNom(to)), L.T("action.accept"), L.T("action.decline"), _drawDialog.Token);
                if (!_drawDialog.IsCancellationRequested && _s.PendingDrawOfferTo == to) _s.RespondDraw(yes);
            }
            finally { _drawDialog.Dispose(); _drawDialog = null; }
        }

        async Task AskTakeback(Side to)
        {
            _takebackDialog = CancellationTokenSource.CreateLinkedTokenSource(_life.Token);
            try
            {
                bool yes = await _dialogs.Confirm(L.T("dialog.takeback_request.title"),
                    L.T("dialog.takeback_request.text", UiText.SideNom(to.Opponent()), UiText.SideNom(to)), L.T("action.accept"), L.T("action.decline"), _takebackDialog.Token);
                if (!_takebackDialog.IsCancellationRequested && _s.PendingTakebackTo == to) _s.RespondTakeback(yes);
            }
            finally { _takebackDialog.Dispose(); _takebackDialog = null; }
        }

        VisualElement DuelStatsElement() =>
            DuelStatsView.Build(DuelStats.Compute(_s.Record.Turns), _s.Player(Side.White).Name, _s.Player(Side.Black).Name);

        async void ShowDuelStats()
        {
            VisualElement panel = Ui.El("duel-panel");
            Ui.Lbl(L.T("stats.title"), "duel-title", panel);
            panel.Add(DuelStatsElement());
            try { await _dialogs.ShowPanel(panel, _life.Token); }
            catch (OperationCanceledException) { }
        }

        async void ShowEndDialog()
        {
            try { await Ui.Delay(0.4f, _life.Token); }
            catch (OperationCanceledException) { return; }
            GameStatus st = _s.Match.Status;
            int pick = await _dialogs.Choice(UiText.Result(st), UiText.Reason(st.Reason), DuelStatsElement(), _life.Token,
                L.T("action.rematch"), L.T("action.analysis"), L.T("menu.export_pgn"), L.T("menu.exit_to_menu"));
            switch (pick)
            {
                case 0:
                    var again = new GameConfig
                    {
                        Mode = _config.Mode, TimeControl = _config.TimeControl, Rules = _config.Rules.Clone(),
                        HumanSide = _config.HumanSide.Opponent(), AiLevel = _config.AiLevel, StartFen = _config.StartFen,
                    };
                    _app.StartGame(again);
                    break;
                case 2: ExportPgn(); break;
                case 3: _app.ShowMainMenu(); break;
                // 1 = analysis: stay and browse the history.
            }
        }

        // ---- per frame ----

        public void Tick()
        {
            _s.Tick();
            UpdateClocks();

            if (_input == null) return;
            bool back = _input.Back.WasPressedThisFrame();
            if (_host.DuelOpen)
            {
                if (back) _host.RequestWithdraw();
                return;
            }
            if (_dialogs.OpenCount > 0)
            {
                if (back) _dialogs.CloseTop();
                return;
            }
            if (back && (_selected >= 0 || _inspected >= 0)) { _selected = _inspected = -1; Refresh(); return; }
            if (_input.PreviousMove.WasPressedThisFrame()) StepView(-1);
            else if (_input.NextMove.WasPressedThisFrame()) StepView(+1);
            else if (_input.FirstMove.WasPressedThisFrame()) SetView(-1);
            else if (_input.LastMove.WasPressedThisFrame()) SetView(Live);
            else if (_input.FlipBoard.WasPressedThisFrame()) { _flipped = !_flipped; Refresh(); }
        }

        public void Dispose()
        {
            _s.Changed -= Refresh;
            _s.Notice -= OnNotice;
            _life.Cancel();
            _life.Dispose();
            // Ends a running game cleanly so pending mini-games and timers stop.
            if (_s.Phase != SessionPhase.GameOver)
            {
                if (_s.CanAbort) _s.Abort();
                else _s.Resign(ActorForOffers);
            }
        }
    }
}
