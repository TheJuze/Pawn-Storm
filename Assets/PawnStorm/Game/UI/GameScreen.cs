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

    public enum GameMode { HotSeat, VsAI, Online }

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
        /// <summary>A finished game from the history, shown read-only; null = a new game.</summary>
        public PgnGame Review;
        /// <summary>Online: the game as the host set it up (rules, clock, colours, names).</summary>
        public OnlineSetup Online;
        /// <summary>Online: this device hosts the game (else it joined it).</summary>
        public bool OnlineHost;

        public static GameConfig ForOnline(OnlineSetup setup, bool host) => new GameConfig
        {
            Mode = GameMode.Online,
            Online = setup,
            OnlineHost = host,
            TimeControl = setup.TimeControl,
            Rules = setup.rules,
            HumanSide = host ? setup.HostSide : setup.HostSide.Opponent(),
        };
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
        int _seenAttempts;
        bool _endShown;
        readonly bool[] _lowBeeped = new bool[2];
        CancellationTokenSource _drawDialog, _takebackDialog, _picker;
        /// <summary>Online game, or null.</summary>
        OnlineSession _online;
        Label _onlineBanner;
        /// <summary>Online: chat and reactions; null otherwise.</summary>
        ChatView _chat;
        /// <summary>Portrait (phone): the chat hides behind this button, which counts the opponent's unread lines.</summary>
        Button _chatToggle;
        /// <summary>Portrait: reactions in two taps (this row opens from a button beside the chat button).</summary>
        VisualElement _reactPicker;
        VisualElement _side, _actions;
        bool? _chatPortrait;
        Label _chatUnread;
        int _unread;
        CancellationTokenSource _rematchDialog;
        readonly VisualElement _turnDisc;
        readonly Label _turnText;
        /// <summary>Online: this screen is replaced by a fresh one for the same game (a reconnect); the game goes on.</summary>
        bool _handedOver;

        public VisualElement Root { get; }

        public GameScreen(AppRoot app, GameConfig config)
        {
            _app = app;
            _assets = app.Assets;
            _config = config;

            Root = Ui.El("game-screen");
            VisualElement boardArea = Ui.El("board-area", Root);
            Root.RegisterCallback<GeometryChangedEvent>(e =>
            {
                bool portrait = e.newRect.width < e.newRect.height;
                Root.EnableInClassList("portrait", portrait);
                if (!portrait && _unread > 0)
                {
                    _unread = 0; // landscape shows the chat beside the board: nothing is hidden
                    UpdateUnread();
                }
                PlaceChat(portrait);
                // Portrait: no taller than the full-width square, so the leftover height goes to the side panel.
                boardArea.style.maxHeight = portrait ? new StyleLength(Root.contentRect.width) : new StyleLength(StyleKeyword.Null);
            });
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

            VisualElement turn = Ui.El("turn-status", side);
            _turnDisc = Ui.El("turn-disc", turn);
            _turnText = Ui.Lbl("", "turn-text", turn);

            // Text after the box (not the field label, whose fixed label column left a gap before the box).
            var autoStart = new Toggle { text = L.T("duel.auto_start"), value = config.Rules.DuelAutoStart };
            autoStart.AddToClassList("duel-autostart");
            autoStart.RegisterValueChangedCallback(e => SaveAutoStart(e.newValue));
            // A reviewed game is read-only: its rules and the player's settings stay as they are. Classic chess has no duels.
            if (config.Review != null || !config.Rules.DuelsEnabled) autoStart.style.display = DisplayStyle.None;
            side.Add(autoStart);

            VisualElement movesBox = Ui.El("moves-box", side);
            _moves = new MoveListView();
            movesBox.Add(_moves);
            VisualElement nav = Ui.El("nav-row", movesBox);
            Ui.Btn("⏮", () => SetView(-1), "btn nav", nav);
            Ui.Btn("◀", () => StepView(-1), "btn nav", nav);
            Ui.Btn("▶", () => StepView(+1), "btn nav", nav);
            Ui.Btn("⏭", () => SetView(Live), "btn nav", nav);

            _side = side;
            VisualElement actions = _actions = Ui.El("actions-row", side);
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

            // Always shown (disabled until the first duel), so browsing the history never resizes the panel.
            _openDuel = Ui.Btn(L.T("action.open_duel"), OpenShownDuel, "btn info-open-duel", side);
            if (!config.Rules.DuelsEnabled) _openDuel.style.display = DisplayStyle.None;

            _onlineBanner = Ui.Lbl("", "online-banner", boardArea);
            _onlineBanner.pickingMode = PickingMode.Ignore;

            VisualElement overlay = Ui.El("overlay", Root);
            overlay.pickingMode = PickingMode.Ignore;
            _dialogs = new Dialogs(overlay, _assets);
            _dialogs.ShowElementTooltips(Root);
            _host = new MiniGameHost(_assets, overlay, app.transform, _dialogs);

            _s = CreateSession(config, _host);
            if (_online != null)
            {
                OnlineSocial social = OnlineService.Instance.Social;
                _chat = new ChatView(social, _online.LocalSide);
                _chat.NotSent += OnChatNotSent;
                side.Add(_chat);
                _chatToggle = Ui.Btn("", ToggleChat, "btn action chat-toggle", actions);
                _chatToggle.tooltip = L.T("chat.title");
                _chatToggle.Add(new ChatIcon());
                _chatUnread = Ui.Lbl("", "chat-unread", _chatToggle);
                _chatUnread.pickingMode = PickingMode.Ignore;
                UpdateUnread();

                Button reactToggle = Ui.Btn("", () => Root.EnableInClassList("reacting", !Root.ClassListContains("reacting")),
                    "btn action reaction-toggle", actions);
                reactToggle.tooltip = L.T("chat.reactions");
                reactToggle.Add(new ReactionFace(Reaction.Calm));
                _reactPicker = Ui.El("reaction-picker");
                side.Insert(side.IndexOf(actions) + 1, _reactPicker);
                foreach (Reaction r in Enum.GetValues(typeof(Reaction)))
                {
                    Reaction kind = r;
                    Button b = Ui.Btn("", () => { if (_chat.React(kind)) Root.RemoveFromClassList("reacting"); }, "btn", _reactPicker);
                    b.tooltip = L.T(ReactionFace.NameKey(kind));
                    b.Add(new ReactionFace(kind));
                }
                social.LineAdded += OnChatLine;
                social.RematchChanged += OnRematchChanged;
                social.RematchDeclined += OnRematchDeclined;
            }
            _s.Changed += Refresh;
            _s.Notice += OnNotice;
            if (IsReview)
            {
                // A saved game opens on its final position, silently: no end sounds, no result window, not saved again.
                _endShown = true;
                _seenAttempts = _s.Record.Turns.Sum(t => t.Attempts.Count);
            }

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

        bool IsReview => _config.Review != null;

        IGameSession CreateSession(GameConfig c, IDuelInteraction host)
        {
            List<IDuelResolver> resolvers = _app.Resolvers();
            if (c.Review != null) return new ReplaySession(c.Review, resolvers);
            var random = new SeededRandom((ulong)DateTime.Now.Ticks);
            var time = new StopwatchTimeSource();
            if (c.Mode == GameMode.Online)
            {
                OnlineService net = OnlineService.Instance;
                OnlineSetup o = c.Online;
                _online = new OnlineSession(o.rules, o.TimeControl, time, host, resolvers, net, c.OnlineHost, c.HumanSide,
                    o.whiteName, o.blackName, seed: (ulong)DateTime.Now.Ticks ^ (ulong)Environment.TickCount, catchUpSeq: c.OnlineHost ? 0 : o.logLength);
                _online.Problem += Debug.LogError;
                net.Failed += OnOnlineFailed;
                net.Game = _online;
                return _online;
            }
            if (c.Mode == GameMode.VsAI)
                return new VsAISession(c.Rules, c.TimeControl, time, random, host, c.HumanSide, c.AiLevel, resolvers,
                    humanName: Nickname(_app.Settings.nickname, "player.default"), aiName: L.T("player.ai_level", c.AiLevel), start: Start(c),
                    runner: MainThreadAiRunner.ForPlatform);
            return new LocalHotSeatSession(c.Rules, c.TimeControl, time, random, host, resolvers,
                whiteName: Nickname(_app.Settings.nickname, "player.default"),
                blackName: Nickname(_app.Settings.nickname2, "player.default2"), start: Start(c));
        }

        /// <summary>A nickname from the settings, or the localized default name when it is empty.</summary>
        static string Nickname(string saved, string defaultKey) => string.IsNullOrWhiteSpace(saved) ? L.T(defaultKey) : saved.Trim();

        static Position Start(GameConfig c) => string.IsNullOrEmpty(c.StartFen) ? null : Fen.Parse(c.StartFen);

        void OnNotice(Msg message) => _dialogs.Toast(L.T(message));

        void OnOnlineFailed(string key) => _dialogs.Toast(L.T(key), 6f);

        // ---- online: chat, reactions, rematch ----

        void OnChatNotSent() => _dialogs.Toast(L.T("chat.not_sent"), 4f);

        /// <summary>
        /// A reaction (either player's) shows for a moment next to its sender's name; an opponent's line counts as
        /// unread while the chat is folded away (portrait).
        /// </summary>
        void OnChatLine(ChatLine line)
        {
            if (line.Reaction.HasValue) (line.Side == BottomSide ? _bottom : _top).ShowReaction(line.Reaction.Value);
            if (line.Mine || ChatVisible) return;
            _unread++;
            UpdateUnread();
        }

        bool Portrait => Root.ClassListContains("portrait");
        bool ChatOpen => Root.ClassListContains("chat-open");
        bool ChatVisible => !Portrait || ChatOpen;

        /// <summary>Portrait: the open chat sits right under the buttons (in the move list's place); landscape: at the end.</summary>
        void PlaceChat(bool portrait)
        {
            if (_chat == null || _chatPortrait == portrait) return;
            _chatPortrait = portrait;
            _chat.RemoveFromHierarchy();
            if (portrait) _side.Insert(_side.IndexOf(_reactPicker) + 1, _chat);
            else _side.Add(_chat);
        }

        /// <summary>Portrait: the chat takes the move list's place, or gives it back.</summary>
        void ToggleChat()
        {
            Root.EnableInClassList("chat-open", !ChatOpen);
            if (ChatOpen)
            {
                _unread = 0;
                UpdateUnread();
            }
            else _chat.StopTyping();
        }

        void UpdateUnread()
        {
            _chatUnread.text = _unread > 9 ? "9+" : _unread.ToString();
            _chatUnread.style.display = _unread > 0 ? DisplayStyle.Flex : DisplayStyle.None;
        }

        void OnRematchChanged()
        {
            OnlineSocial social = OnlineService.Instance.Social;
            // A guest still replaying the last duel is asked once its game ends here (Refresh calls this again).
            // One window at a time: an open result window has the rematch button, which accepts the request.
            if (social.RematchAsked && _rematchDialog == null && _s.Phase == SessionPhase.GameOver)
            {
                if (_endDialogOpen) _dialogs.Toast(L.T("dialog.rematch.text", _s.Player(_online.LocalSide.Opponent()).Name), 5f);
                else _ = AskRematch();
            }
            else if (!social.RematchAsked) _rematchDialog?.Cancel();
        }

        void OnRematchDeclined() => _dialogs.Toast(L.T("online.rematch_declined"), 4f);

        async Task AskRematch()
        {
            _rematchDialog = CancellationTokenSource.CreateLinkedTokenSource(_life.Token);
            try
            {
                Side opponent = _online.LocalSide.Opponent();
                bool yes = await _dialogs.Confirm(L.T("dialog.rematch.title"), L.T("dialog.rematch.text", _s.Player(opponent).Name),
                    L.T("action.accept"), L.T("action.decline"), _rematchDialog.Token);
                if (_rematchDialog.IsCancellationRequested) return;
                if (yes) RequestRematch();
                else OnlineService.Instance.Social.DeclineRematch();
            }
            catch (OperationCanceledException) { }
            finally { _rematchDialog.Dispose(); _rematchDialog = null; }
        }

        /// <summary>Asks for (or accepts) a rematch. The host may start the new game right here, replacing this screen.</summary>
        void RequestRematch()
        {
            OnlineService net = OnlineService.Instance;
            bool accepting = net.Social.RematchAsked;
            if (!net.RequestRematch())
            {
                if (!_life.IsCancellationRequested) _dialogs.Toast(L.T("online.rematch_unavailable"), 4f);
                return;
            }
            if (!_life.IsCancellationRequested && !accepting) _dialogs.Toast(L.T("online.rematch_sent"), 4f);
        }

        /// <summary>Online: this screen gives way to a fresh one for the same game (after a reconnect), so it must not end it.</summary>
        public void HandOver() => _handedOver = true;

        /// <summary>
        /// Connection trouble over the board: this device offline ("reconnecting"), the host gone while this guest waits
        /// for the game to come to it, or the opponent gone with the time left for them to come back.
        /// </summary>
        void UpdateOnlineBanner()
        {
            bool over = _online.Phase == SessionPhase.GameOver;
            TimeSpan? away = over ? null : _online.OpponentAway;
            string text = null;
            if (!over && !OnlineService.Instance.Online) text = L.T("online.self_offline");
            else if (away.HasValue && !_online.IsHost) text = L.T("online.host_away");
            else if (away.HasValue)
            {
                TimeSpan left = OnlineSession.Grace - away.Value;
                if (left < TimeSpan.Zero) left = TimeSpan.Zero;
                text = L.T("online.opponent_away", $"{(int)left.TotalMinutes}:{left.Seconds:00}");
            }
            _onlineBanner.style.display = text != null ? DisplayStyle.Flex : DisplayStyle.None;
            if (text != null) _onlineBanner.text = text;
        }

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
                // Allowed captures whose failure could mate you (WarnMate) or lose the game (LoseOnCheck): orange ring;
                // a click asks before attacking, so it works without hover too.
                foreach (Move m in _s.Match.LegalMoves.Where(m => m.From == _selected && m.IsCapture && _s.Match.RiskWarning(m) != null))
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
                // Where it could go if it were its turn, in grey: it cannot move now.
                PieceThreats.Moves(_s.Match, _inspected, _threats, _threatsBlocked, out _threatPos);
                _board.Mark(_inspected, "inspected");
                foreach (Move m in _threatsBlocked) _board.Mark(m.To, "target-blocked");
                foreach (Move m in _threats)
                {
                    if (!m.IsCapture)
                    {
                        _board.Mark(m.To, "ghost");
                        continue;
                    }
                    _board.Mark(m.To, "ghost-capture");
                    OddsBadge(m.VictimSquare, _s.PreviewOdds(_threatPos, m));
                }
            }
            if (_hover >= 0) _board.Mark(_hover, "hovered");

            UpdateTurnStatus();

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

            RefreshOpenDuel();
            PlaySounds();
            HandlePendingRequests();
            if (over) _picker?.Cancel(); // an open promotion picker is meaningless now
            if (over && !_endShown)
            {
                _endShown = true;
                _app.Sfx.GameEnd();
                SaveToHistory();
                ShowEndDialog();
                if (_online != null) OnRematchChanged();
            }
        }

        /// <summary>Which colour moves, and for a single local player whether it is their move; the result once it is over.</summary>
        void UpdateTurnStatus()
        {
            bool over = _s.Phase == SessionPhase.GameOver;
            Side stm = SideToMove;
            _turnDisc.style.display = over ? DisplayStyle.None : DisplayStyle.Flex;
            _turnDisc.EnableInClassList("black", stm == Side.Black);
            if (over)
            {
                _turnText.text = UiText.Result(_s.Match.Status);
                return;
            }
            string side = UiText.SideNom(stm);
            Side? me = SingleHuman;
            _turnText.text = me == null ? L.T("turn.to_move", side) : L.T(me == stm ? "turn.yours" : "turn.theirs", side);
        }

        /// <summary>Attack chance in the corner of the target, coloured for the attacker; none in classic chess.</summary>
        void OddsBadge(int sq, DuelOdds odds)
        {
            if (!_s.Rules.DuelsEnabled) return;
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

        /// <summary>The "Open last duel" button: enabled once there is a duel up to the shown move, which it names on hover.</summary>
        void RefreshOpenDuel()
        {
            var duel = DuelForView();
            _openDuel.SetEnabled(duel.HasValue);
            _openDuel.tooltip = duel.HasValue ? UiText.DuelSummary(duel.Value.ply) : null;
        }

        /// <summary>Whose win / lose the duel windows show: the local human, or on a shared device the attacker.</summary>
        Side Me(Side attacker) => SingleHuman ?? attacker;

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
            if (IsReview) return;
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
                Msg risk = _s.Match.RiskWarning(move);
                if (risk != null)
                {
                    bool sure = await _dialogs.ConfirmDanger(L.T("dialog.risky_capture.title"),
                        L.T(risk), L.T("action.attack"), L.T("action.cancel"), _life.Token);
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
            VisualElement tooltip = BlockedTooltip();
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
        /// Hovered target the rules forbid capturing (from the selected or inspected piece): why. Allowed captures
        /// show nothing but the chance badge on the board.
        /// </summary>
        VisualElement BlockedTooltip()
        {
            if (_hover < 0 || !IsLive) return null;
            // Capture destinations count too (en passant lands on an empty square).
            bool Aims(Move m) => m.To == _hover || m.VictimSquare == _hover;
            if (_inspected >= 0)
            {
                if (_threats.Any(m => m.IsCapture && Aims(m))) return null;
                Move blockedThreat = _threatsBlocked.FirstOrDefault(Aims);
                return blockedThreat.IsCapture ? BreakdownView.Blocked(WhyIllegal(_threatPos, blockedThreat)) : null;
            }
            if (_s.Phase != SessionPhase.AwaitingMove || !_s.CanMove(SideToMove) || _selected < 0) return null;
            bool FromSelected(Move m) => m.IsCapture && m.From == _selected && Aims(m);
            if (_s.Match.LegalMoves.Any(FromSelected)) return null;
            Move blocked = BlockedCapturesFrom(_selected).FirstOrDefault(FromSelected);
            return blocked.IsCapture ? BreakdownView.Blocked(WhyIllegal(blocked)) : null;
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
                box.Add(BreakdownView.Build(_assets, a.Turn.Duel, a.Turn.MoverSide, a.Odds, Me(a.Turn.MoverSide)));
                Ui.Lbl(UiText.DuelSummary(a), "tooltip-result " + DuelUi.ResultClass(a.Turn.Verdict, a.Turn.MoverSide, Me(a.Turn.MoverSide)), box);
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
                    await _dialogs.ShowPanel(DuelReplayView.Build(_assets, a, Me(a.Turn.MoverSide), _dialogs), _life.Token);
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
            bool yes = await _dialogs.ConfirmDanger(L.T("dialog.resign.title"), null, L.T("action.resign"), L.T("action.cancel"), _life.Token);
            if (yes) _s.Resign(side);
        }

        async void OnMenu()
        {
            string sound = L.T(_app.Sfx.Enabled ? "menu.sound_on" : "menu.sound_off");
            string coords = L.T(_board.ShowCoordinates ? "menu.coords_on" : "menu.coords_off");
            // Classic chess has no duel statistics; its menu skips that item.
            bool duels = _s.Rules.DuelsEnabled;
            var items = new List<string> { L.T("menu.flip_board"), sound, coords, L.T("menu.export_pgn") };
            if (duels) items.Add(L.T("menu.duel_stats"));
            items.Add(L.T("menu.exit_to_menu"));
            items.Add(L.T("action.close"));
            int pick = await _dialogs.Choice(L.T("menu.title"), null, _life.Token, items.ToArray());
            if (!duels && pick >= 4) pick++;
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

        /// <summary>
        /// This game as PGN, the same for the export and the history: players, clocks, mode. A reviewed game keeps the
        /// date it was played.
        /// </summary>
        string GamePgn(DateTime date)
        {
            ChessClock c = _s.Clock;
            return Pgn.Write(_s.Record, new PgnInfo
            {
                Date = _config.Review?.PlayedAt ?? date,
                White = _s.Player(Side.White).Name,
                Black = _s.Player(Side.Black).Name,
                TimeControl = c.Control,
                Mode = _config.Mode == GameMode.Online ? SessionMode.Online : SingleHuman != null ? SessionMode.VsAI : SessionMode.HotSeat,
                HumanSide = SingleHuman ?? Side.White,
                AiLevel = _config.Review?.AiLevel ?? _config.AiLevel,
                WhiteLeft = c.IsUnlimited ? (TimeSpan?)null : c.Remaining(Side.White),
                BlackLeft = c.IsUnlimited ? (TimeSpan?)null : c.Remaining(Side.Black),
            });
        }

        void ExportPgn()
        {
            try
            {
                string pgn = GamePgn(DateTime.Now);
                string dir = Path.Combine(Application.persistentDataPath, "pgn");
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, $"chanchess_{DateTime.Now:yyyyMMdd_HHmmss}.pgn");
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
                    L.T("dialog.draw_offer.text", _s.Player(to.Opponent()).Name, _s.Player(to).Name), L.T("action.accept"), L.T("action.decline"), _drawDialog.Token);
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
                    L.T("dialog.takeback_request.text", _s.Player(to.Opponent()).Name, _s.Player(to).Name), L.T("action.accept"), L.T("action.decline"), _takebackDialog.Token);
                if (!_takebackDialog.IsCancellationRequested && _s.PendingTakebackTo == to) _s.RespondTakeback(yes);
            }
            finally { _takebackDialog.Dispose(); _takebackDialog = null; }
        }

        /// <summary>The local player's column on the left (White on a shared device), the opponent's on the right.</summary>
        VisualElement DuelStatsElement()
        {
            Side left = SingleHuman ?? Side.White;
            return DuelStatsView.Build(DuelStats.Compute(_s.Record.Turns), left, _s.Player(left).Name, _s.Player(left.Opponent()).Name);
        }

        async void ShowDuelStats()
        {
            VisualElement panel = Ui.El("duel-panel");
            Ui.Lbl(L.T("stats.title"), "duel-title", panel);
            panel.Add(DuelStatsElement());
            try { await _dialogs.ShowPanel(panel, _life.Token); }
            catch (OperationCanceledException) { }
        }

        /// <summary>A finished game goes to the local history (not an abort, not a game without moves).</summary>
        void SaveToHistory()
        {
            GameStatus st = _s.Match.Status;
            if (st.Reason == GameEndReason.Aborted || _s.Record.Turns.Count == 0 || _app.History == null) return;
            DateTime now = DateTime.Now;
            _app.History.Save(GamePgn(now), now);
        }

        bool _endDialogOpen;

        /// <summary>The result window: at the end of the game (after a short pause) and again on Esc while analysing.</summary>
        async void ShowEndDialog(float delay = 0.4f)
        {
            if (_endDialogOpen) return;
            _endDialogOpen = true;
            _rematchDialog?.Cancel(); // the result window's rematch button answers the request instead
            int pick;
            try
            {
                await Ui.Delay(delay, _life.Token);
                GameStatus st = _s.Match.Status;
                string title = st.Reason switch
                {
                    GameEndReason.OpponentLeft => $"{UiText.Result(st)}\n{L.T("online.opponent_left")}",
                    GameEndReason.FailedCaptureCheck => $"{UiText.Result(st)}\n{L.T("result.failed_capture_check")}",
                    _ => UiText.Result(st)
                };
                // Online, a rematch needs both players: the button asks for it, or accepts the opponent's request.
                OnlineSocial social = _online != null ? OnlineService.Instance.Social : null;
                string rematch = social == null ? L.T("action.rematch")
                    : social.RematchAsked ? L.T("online.rematch_accept")
                    : social.RematchSent ? L.T("online.rematch_waiting")
                    : L.T("action.rematch");
                pick = await _dialogs.Choice(title, null, _s.Rules.DuelsEnabled ? DuelStatsElement() : null, _life.Token,
                    rematch, L.T("action.analysis"), L.T("menu.export_pgn"), L.T("menu.exit_to_menu"));
            }
            catch (OperationCanceledException) { return; }
            finally { _endDialogOpen = false; }
            switch (pick)
            {
                case 0 when _online != null:
                    RequestRematch();
                    break;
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
            if (_online != null) UpdateOnlineBanner();

            if (_input == null) return;
            bool back = _input.Back.WasPressedThisFrame();
            if (_chat != null && _chat.Typing)
            {
                // Keys belong to the text field (arrows, letters); Esc only leaves it.
                if (back) _chat.StopTyping();
                return;
            }
            if (back && Root.ClassListContains("reacting") && _dialogs.OpenCount == 0 && !_host.DuelOpen)
            {
                Root.RemoveFromClassList("reacting");
                return;
            }
            if (back && _chat != null && Portrait && ChatOpen && _dialogs.OpenCount == 0 && !_host.DuelOpen)
            {
                ToggleChat();
                return;
            }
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
            if (back)
            {
                if (IsReview) _app.ShowHistory();
                else if (_s.Phase == SessionPhase.GameOver) ShowEndDialog(0f);
                else OnMenu();
                return;
            }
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
            if (_online != null)
            {
                OnlineService.Instance.Failed -= OnOnlineFailed;
                OnlineSocial social = OnlineService.Instance.Social;
                social.LineAdded -= OnChatLine;
                social.RematchChanged -= OnRematchChanged;
                social.RematchDeclined -= OnRematchDeclined;
                _chat.Dispose();
                if (_handedOver)
                {
                    _online.Close(); // the next screen plays on; nothing ends and nothing is saved here
                    return;
                }
            }
            // Ends a running game cleanly so pending mini-games and timers stop.
            if (_s.Phase != SessionPhase.GameOver)
            {
                if (_s.CanAbort) _s.Abort();
                else _s.Resign(ActorForOffers);
            }
            // Leaving a running game resigns it (Refresh no longer listens): it still goes to the history, once.
            if (!_endShown && _s.Phase == SessionPhase.GameOver)
            {
                _endShown = true;
                SaveToHistory();
            }
            _online?.Close(); // a guest's resignation is only sent: its duel in flight is cancelled here
        }
    }
}
