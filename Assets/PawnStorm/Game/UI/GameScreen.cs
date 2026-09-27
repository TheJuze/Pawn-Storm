using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PawnStorm.Core;
using UnityEngine;
using UnityEngine.InputSystem;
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
        readonly CancellationTokenSource _life = new CancellationTokenSource();

        readonly BoardView _board;
        readonly PlayerPanel _top, _bottom;
        readonly MoveListView _moves;
        readonly Label _infoTurn, _infoCheck, _infoDuel, _infoHover;
        readonly Button _takeback, _abort, _draw, _resign;

        bool _flipped;
        int _view = Live;
        int _selected = -1;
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
            _takeback.tooltip = "Отменить ход";
            _abort = Ui.Btn("✖", () => _s.Abort(), "btn action", actions);
            _abort.tooltip = "Прервать партию";
            _draw = Ui.Btn("½", () => _s.OfferDraw(ActorForOffers), "btn action", actions);
            _draw.tooltip = "Предложить ничью";
            _resign = Ui.Btn("⚑", OnResign, "btn action", actions);
            _resign.tooltip = "Сдаться";
            Button menu = Ui.Btn("≡", OnMenu, "btn action", actions);
            menu.tooltip = "Меню";

            _bottom = new PlayerPanel(_assets);
            side.Add(_bottom);

            VisualElement info = Ui.El("info-box", side);
            _infoTurn = Ui.Lbl("", "info-turn", info);
            _infoCheck = Ui.Lbl("", "info-check", info);
            _infoDuel = Ui.Lbl("", "info-duel", info);
            _infoHover = Ui.Lbl("", "info-hover", info);

            VisualElement overlay = Ui.El("overlay", Root);
            overlay.pickingMode = PickingMode.Ignore;
            _dialogs = new Dialogs(overlay, _assets);
            var host = new MiniGameHost(_assets, overlay, app.transform, _dialogs);

            _s = CreateSession(config, host);
            _s.Changed += Refresh;
            _s.Notice += OnNotice;

            _board.SquareClicked += OnSquareClicked;
            _board.SquareHovered += OnSquareHovered;
            _moves.TurnClicked += i => SetView(i);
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
                return new VsAISession(c.Rules, c.TimeControl, time, random, host, c.HumanSide, c.AiLevel, resolvers);
            return new LocalHotSeatSession(c.Rules, c.TimeControl, time, random, host, resolvers);
        }

        void OnNotice(string message) => _dialogs.Toast(message);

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
            if (Attacks.InCheck(shown, shown.SideToMove)) _board.Mark(shown.KingSquare(shown.SideToMove), "in-check");
            if (_selected >= 0)
            {
                _board.Mark(_selected, "selected");
                foreach (Move m in _s.Match.LegalMoves.Where(m => m.From == _selected))
                    _board.Mark(m.To, m.IsCapture ? "target-capture" : "target");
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

        void FillPanel(PlayerPanel panel, Side side, Position shown, List<TurnRecord> turns)
        {
            bool over = _s.Phase == SessionPhase.GameOver;
            bool toMove = !over && _s.Match.Position.SideToMove == side;
            panel.SetPlayer(_s.Player(side).Name, toMove, toMove && _s.Phase == SessionPhase.AiThinking);
            var captured = MaterialBalance.Grouped(MaterialBalance.CapturedBy(turns, side));
            panel.SetMaterial(captured, side.Opponent(), MaterialBalance.FormatAdvantage(MaterialBalance.Advantage(shown, side, _s.Rules)));
        }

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
            else if (SingleHuman is Side h) turn = $"Вы играете {UiText.SideIns(h)} · " + (stm == h ? "Ваш ход!" : "Ход соперника");
            else turn = $"Ход {UiText.SideGen(stm)}";
            if (_s.Phase == SessionPhase.Dueling) turn += " · дуэль…";
            else if (_s.Phase == SessionPhase.AwaitingPromotion) turn += " · выбор фигуры для превращения…";
            else if (_s.Match.IsRetry && _s.Phase != SessionPhase.GameOver) turn += " · взятие провалено, ходите ещё раз";
            if (!live) turn = $"Просмотр истории (только чтение) · {turn}";
            _infoTurn.text = turn;
            _infoCheck.text = _s.Phase != SessionPhase.GameOver && st.InCheck ? "Шах!" : "";
            _infoDuel.text = _s.LastDuel != null ? "Последняя дуэль: " + UiText.DuelSummary(_s.LastDuel) : "";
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
                if (_view != Live) _view = Live; // a new move brings the view back to the game
            }
            _seenAttempts = attempts;
        }

        // ---- board input ----

        void OnSquareClicked(int sq)
        {
            if (!IsLive) { SetView(Live); return; }
            Side stm = SideToMove;
            if (!_s.CanMove(stm) || _dialogs.OpenCount > 0) return;

            if (_selected >= 0 && _s.Match.LegalMoves.Any(m => m.From == _selected && m.To == sq))
            {
                _ = TryMove(_selected, sq);
                return;
            }
            Piece p = _s.Match.Position[sq];
            _selected = !p.IsNone && p.Side == stm && sq != _selected && _s.Match.LegalMoves.Any(m => m.From == sq) ? sq : -1;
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
                    try { choice = await _dialogs.PickPromotion(SideToMove, "Превращение пешки", _picker.Token); }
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
            string text = HoverText(out string tooltip);
            _infoHover.text = text;
            if (tooltip != null) _dialogs.ShowTooltip(tooltip, pos); else _dialogs.HideTooltip();
            Refresh();
        }

        /// <summary>Attack chance on the hovered enemy piece (best legal capture, or the selected piece's).</summary>
        string HoverText(out string tooltip)
        {
            tooltip = null;
            if (_hover < 0 || !IsLive || _s.Phase != SessionPhase.AwaitingMove) return "";
            Side stm = SideToMove;
            Piece target = _s.Match.Position[_hover];
            if (target.IsNone || target.Side == stm || !_s.CanMove(stm)) return "";

            var captures = _s.Match.LegalMoves.Where(m => m.IsCapture && m.VictimSquare == _hover && (_selected < 0 || m.From == _selected)).ToList();
            if (captures.Count == 0) return $"{PieceNames.Ru(target.Type)} {Squares.Name(_hover)}: сейчас не атаковать";
            Move best = captures.OrderByDescending(m => _s.PreviewChance(m)).First();
            float chance = _s.PreviewChance(best);
            Piece attacker = _s.Match.Position[best.From];
            DuelBreakdown b = _s.Match.Preview(best);
            tooltip = b.ToString();
            string who = $"{PieceNames.Ru(attacker.Type)} {Squares.Name(best.From)}";
            return b.IsAutoSuccess
                ? $"{who} берёт без дуэли (шах снимается)"
                : $"Шанс атаки: {Mathf.RoundToInt(chance * 100f)}% ({who})";
        }

        void OnTurnHovered(int index, Vector2 pos)
        {
            if (index < 0 || index >= _s.Record.Turns.Count) { _dialogs.HideTooltip(); return; }
            var lines = _s.Record.Turns[index].Attempts.Where(a => a.Turn.HadDuel)
                .Select(a => a.Notation + "\n" + a.Turn.Duel + "\n" + UiText.DuelSummary(a));
            string text = string.Join("\n\n", lines);
            if (text.Length > 0) _dialogs.ShowTooltip(text, pos); else _dialogs.HideTooltip();
        }

        // ---- history navigation ----

        void SetView(int index)
        {
            int count = _s.Record.Turns.Count;
            _view = index >= count - 1 ? Live : Math.Max(-1, index);
            _selected = -1;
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
            bool yes = await _dialogs.Confirm("Сдаться?", $"{UiText.SideNom(side)} признают поражение.", "Сдаться", "Отмена", _life.Token);
            if (yes) _s.Resign(side);
        }

        async void OnMenu()
        {
            string sound = _app.Sfx.Enabled ? "Звук: вкл" : "Звук: выкл";
            string coords = _board.ShowCoordinates ? "Координаты: вкл" : "Координаты: выкл";
            int pick = await _dialogs.Choice("Меню", null, _life.Token,
                "Перевернуть доску", sound, coords, "Экспорт PGN", "Выход в меню", "Закрыть");
            switch (pick)
            {
                case 0: _flipped = !_flipped; Refresh(); break;
                case 1: _app.Sfx.Enabled = _app.Settings.sound = !_app.Sfx.Enabled; _app.SaveSettings(); break;
                case 2: _board.ShowCoordinates = _app.Settings.coordinates = !_board.ShowCoordinates; _app.SaveSettings(); break;
                case 3: ExportPgn(); break;
                case 4: _app.ShowMainMenu(); break;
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
                _dialogs.Toast($"PGN сохранён и скопирован в буфер:\n{path}", 5f);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                _dialogs.Toast("Не удалось сохранить PGN: " + e.Message, 5f);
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
                bool yes = await _dialogs.Confirm("Предложение ничьей",
                    $"{UiText.SideNom(to.Opponent())} предлагают ничью. {UiText.SideNom(to)}, принимаете?", "Принять", "Отклонить", _drawDialog.Token);
                if (!_drawDialog.IsCancellationRequested && _s.PendingDrawOfferTo == to) _s.RespondDraw(yes);
            }
            finally { _drawDialog.Dispose(); _drawDialog = null; }
        }

        async Task AskTakeback(Side to)
        {
            _takebackDialog = CancellationTokenSource.CreateLinkedTokenSource(_life.Token);
            try
            {
                bool yes = await _dialogs.Confirm("Отмена хода",
                    $"{UiText.SideNom(to.Opponent())} просят отменить ход. {UiText.SideNom(to)}, согласны?", "Принять", "Отклонить", _takebackDialog.Token);
                if (!_takebackDialog.IsCancellationRequested && _s.PendingTakebackTo == to) _s.RespondTakeback(yes);
            }
            finally { _takebackDialog.Dispose(); _takebackDialog = null; }
        }

        async void ShowEndDialog()
        {
            try { await Ui.Delay(0.4f, _life.Token); }
            catch (OperationCanceledException) { return; }
            GameStatus st = _s.Match.Status;
            int pick = await _dialogs.Choice(UiText.Result(st), UiText.Reason(st.Reason), _life.Token,
                "Реванш", "Анализ", "Экспорт PGN", "В меню");
            switch (pick)
            {
                case 0:
                    var again = new GameConfig
                    {
                        Mode = _config.Mode, TimeControl = _config.TimeControl, Rules = _config.Rules.Clone(),
                        HumanSide = _config.HumanSide.Opponent(), AiLevel = _config.AiLevel,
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
            _dialogs.Tick();

            Keyboard kb = Keyboard.current;
            if (kb == null || _dialogs.OpenCount > 0) return;
            if (kb.leftArrowKey.wasPressedThisFrame) StepView(-1);
            else if (kb.rightArrowKey.wasPressedThisFrame) StepView(+1);
            else if (kb.homeKey.wasPressedThisFrame || kb.upArrowKey.wasPressedThisFrame) SetView(-1);
            else if (kb.endKey.wasPressedThisFrame || kb.downArrowKey.wasPressedThisFrame) SetView(Live);
            else if (kb.fKey.wasPressedThisFrame) { _flipped = !_flipped; Refresh(); }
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
