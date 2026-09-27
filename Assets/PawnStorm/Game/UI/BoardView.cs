using System;
using System.Collections.Generic;
using PawnStorm.Core;
using UnityEngine;
using UnityEngine.UIElements;
using Position = PawnStorm.Core.Position;

namespace PawnStorm.Game
{
    /// <summary>8×8 board in UI Toolkit: squares, pieces with wound badges, coordinates, highlights, click and hover.</summary>
    public sealed class BoardView : VisualElement
    {
        readonly GameAssets _assets;
        readonly VisualElement[] _squares = new VisualElement[64];
        readonly VisualElement[] _pieces = new VisualElement[64];
        readonly Label[] _wounds = new Label[64];
        readonly Label[] _badges = new Label[64];
        readonly Label[] _fileLabels = new Label[64];
        readonly Label[] _rankLabels = new Label[64];
        bool _flipped;
        bool _showCoords = true;

        public event Action<int> SquareClicked;
        /// <summary>Square under the pointer, -1 when it leaves the board. Second argument: pointer position in panel space.</summary>
        public event Action<int, Vector2> SquareHovered;

        public BoardView(GameAssets assets)
        {
            _assets = assets;
            AddToClassList("board");
            for (int sq = 0; sq < 64; sq++)
            {
                int s = sq;
                var cell = Ui.El(Squares.IsLight(sq) ? "square light" : "square dark", this);
                cell.RegisterCallback<PointerDownEvent>(e => { if (e.button == 0) SquareClicked?.Invoke(s); });
                cell.RegisterCallback<PointerEnterEvent>(e => SquareHovered?.Invoke(s, e.position));
                _squares[sq] = cell;

                // Move hint drawn over any square colour: a dot for a quiet move, a ring for a capture (lichess style).
                var hint = Ui.El("hint", cell);
                hint.pickingMode = PickingMode.Ignore;

                _fileLabels[sq] = Ui.Lbl(((char)('a' + Squares.File(sq))).ToString(), "coord coord-file", cell);
                _rankLabels[sq] = Ui.Lbl(((char)('1' + Squares.Rank(sq))).ToString(), "coord coord-rank", cell);

                var piece = Ui.El("piece", cell);
                piece.pickingMode = PickingMode.Ignore;
                _pieces[sq] = piece;
                _wounds[sq] = Ui.Lbl("", "wound-badge", piece);
                _badges[sq] = Ui.Lbl("", "odds-badge", cell);
                _badges[sq].pickingMode = PickingMode.Ignore;
                _badges[sq].style.display = DisplayStyle.None;
            }
            RegisterCallback<PointerLeaveEvent>(e => SquareHovered?.Invoke(-1, e.position));
            Layout();
        }

        public bool Flipped
        {
            get => _flipped;
            set { _flipped = value; Layout(); }
        }

        public bool ShowCoordinates
        {
            get => _showCoords;
            set { _showCoords = value; Layout(); }
        }

        void Layout()
        {
            for (int sq = 0; sq < 64; sq++)
            {
                int col = _flipped ? 7 - Squares.File(sq) : Squares.File(sq);
                int row = _flipped ? Squares.Rank(sq) : 7 - Squares.Rank(sq);
                var s = _squares[sq].style;
                s.left = Length.Percent(col * 12.5f);
                s.top = Length.Percent(row * 12.5f);
                _fileLabels[sq].style.display = _showCoords && row == 7 ? DisplayStyle.Flex : DisplayStyle.None;
                _rankLabels[sq].style.display = _showCoords && col == 0 ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }

        public void SetPosition(Position pos)
        {
            for (int sq = 0; sq < 64; sq++)
            {
                Piece p = pos[sq];
                _pieces[sq].style.backgroundImage = p.IsNone ? null : _assets.Piece(p.Type, p.Side);
                _wounds[sq].text = p.Wounds > 0 ? "⚕" + (p.Wounds > 1 ? p.Wounds.ToString() : "") : "";
                _wounds[sq].style.display = p.Wounds > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }

        static readonly string[] HighlightClasses = { "selected", "target", "target-capture", "target-blocked", "target-risky", "last-move", "in-check", "hovered", "no-moves" };

        public void ClearHighlights()
        {
            foreach (var cell in _squares)
                foreach (string c in HighlightClasses) cell.RemoveFromClassList(c);
            foreach (Label b in _badges) b.style.display = DisplayStyle.None;
        }

        /// <summary>Baldur's Gate style hit chance in the corner of a target square.</summary>
        public void Badge(int sq, string text, string cls)
        {
            if (sq < 0 || sq >= 64) return;
            Label b = _badges[sq];
            b.text = text;
            b.ClearClassList();
            b.AddToClassList("odds-badge");
            if (!string.IsNullOrEmpty(cls)) b.AddToClassList(cls);
            b.style.display = DisplayStyle.Flex;
        }

        /// <summary>"Poof": the destroyed piece swells and fades while a ring of smoke puffs flies apart.</summary>
        public void Puff(int sq, Piece ghost)
        {
            if (sq < 0 || sq >= 64) return;
            var fx = Ui.El("puff", this);
            fx.pickingMode = PickingMode.Ignore;
            fx.style.left = _squares[sq].style.left;
            fx.style.top = _squares[sq].style.top;

            VisualElement image = null;
            if (!ghost.IsNone)
            {
                image = Ui.El("puff-ghost", fx);
                image.style.backgroundImage = _assets.Piece(ghost.Type, ghost.Side);
            }
            const int dots = 9;
            var puffs = new VisualElement[dots];
            var dirs = new Vector2[dots];
            for (int i = 0; i < dots; i++)
            {
                puffs[i] = Ui.El("puff-dot", fx);
                float a = (i + 0.5f) * Mathf.PI * 2f / dots;
                dirs[i] = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
            }

            const float duration = 0.7f;
            float start = Time.realtimeSinceStartup;
            IVisualElementScheduledItem item = null;
            item = fx.schedule.Execute(() =>
            {
                float k = Mathf.Clamp01((Time.realtimeSinceStartup - start) / duration);
                float ease = 1f - (1f - k) * (1f - k);
                if (image != null)
                {
                    image.style.scale = new Scale(Vector2.one * (1f + 0.45f * ease));
                    image.style.opacity = 1f - ease;
                }
                for (int i = 0; i < dots; i++)
                {
                    puffs[i].style.translate = new Translate(Length.Percent(dirs[i].x * 260f * ease), Length.Percent(dirs[i].y * 260f * ease));
                    puffs[i].style.scale = new Scale(Vector2.one * (0.6f + 1.2f * ease));
                    puffs[i].style.opacity = 0.9f * (1f - k);
                }
                if (k >= 1f)
                {
                    item.Pause();
                    fx.RemoveFromHierarchy();
                }
            }).Every(16);
        }

        public void Mark(int sq, string cls)
        {
            if (sq >= 0 && sq < 64) _squares[sq].AddToClassList(cls);
        }

        public void MarkAll(IEnumerable<int> squares, string cls)
        {
            foreach (int sq in squares) Mark(sq, cls);
        }
    }

    /// <summary>Name, status dot, clock, captured pieces and material advantage of one player.</summary>
    public sealed class PlayerPanel : VisualElement
    {
        readonly GameAssets _assets;
        readonly VisualElement _dot;
        readonly Label _name;
        readonly Label _clock;
        readonly VisualElement _captured;
        readonly Label _advantage;
        /// <summary>The "+N" material label (the screen hangs its explanation tooltip on it).</summary>
        public Label Advantage => _advantage;
        string _capturedKey = "";

        public PlayerPanel(GameAssets assets)
        {
            _assets = assets;
            AddToClassList("player-panel");
            VisualElement top = Ui.El("player-top", this);
            _dot = Ui.El("status-dot", top);
            _name = Ui.Lbl("", "player-name", top);
            _clock = Ui.Lbl("", "clock", top);
            VisualElement bottom = Ui.El("player-bottom", this);
            _captured = Ui.El("captured", bottom);
            _advantage = Ui.Lbl("", "advantage", bottom);
        }

        public void SetPlayer(string name, bool active, bool thinking)
        {
            _name.text = name;
            _dot.EnableInClassList("active", active);
            _dot.EnableInClassList("thinking", thinking);
            EnableInClassList("active", active);
        }

        public void SetClock(string text, bool running, bool low, bool visible)
        {
            _clock.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            _clock.text = text;
            _clock.EnableInClassList("running", running);
            _clock.EnableInClassList("low", low);
        }

        /// <summary><paramref name="capturedSide"/> is the colour of the captured pieces (the opponent's).</summary>
        public void SetMaterial(List<(PieceType type, int count)> captured, Side capturedSide, string advantage)
        {
            _advantage.text = advantage;
            string key = capturedSide + ":" + string.Join(",", captured);
            if (key == _capturedKey) return;
            _capturedKey = key;
            _captured.Clear();
            foreach (var (type, count) in captured)
            {
                VisualElement group = Ui.El("captured-group", _captured);
                for (int i = 0; i < count; i++) Ui.PieceIcon(_assets, type, capturedSide, "captured-icon", group);
            }
        }
    }

    /// <summary>Two-column SAN list with move numbers; click selects a turn, hover shows the duel breakdown.</summary>
    public sealed class MoveListView : VisualElement
    {
        readonly ScrollView _scroll;
        readonly List<Label> _cells = new List<Label>();
        int _builtTurns = -1;
        int _highlight = -2;

        public event Action<int> TurnClicked;
        public event Action<int, Vector2> TurnHovered;

        public MoveListView()
        {
            AddToClassList("move-list");
            _scroll = new ScrollView(ScrollViewMode.Vertical);
            _scroll.AddToClassList("move-scroll");
            Add(_scroll);
            RegisterCallback<PointerLeaveEvent>(e => TurnHovered?.Invoke(-1, e.position));
        }

        public void Rebuild(IReadOnlyList<TurnRecord> turns, int highlight)
        {
            bool grew = turns.Count != _builtTurns;
            if (grew || NotationChanged(turns))
            {
                _scroll.Clear();
                _cells.Clear();
                VisualElement row = null;
                for (int i = 0; i < turns.Count; i++)
                {
                    TurnRecord t = turns[i];
                    if (row == null || t.Side == Side.White)
                    {
                        row = Ui.El("move-row", _scroll);
                        Ui.Lbl(t.MoveNumber + ".", "move-no", row);
                        if (t.Side == Side.Black) Ui.Lbl("…", "move-cell empty", row);
                    }
                    int index = i;
                    Label cell = Ui.Lbl(t.Notation, "move-cell", row);
                    if (t.HadDuel) cell.AddToClassList("duel");
                    cell.RegisterCallback<PointerDownEvent>(_ => TurnClicked?.Invoke(index));
                    cell.RegisterCallback<PointerEnterEvent>(e => TurnHovered?.Invoke(index, e.position));
                    _cells.Add(cell);
                }
                _builtTurns = turns.Count;
                _highlight = -2;
            }

            if (highlight != _highlight)
            {
                for (int i = 0; i < _cells.Count; i++) _cells[i].EnableInClassList("current", i == highlight);
                _highlight = highlight;
                if (highlight >= 0 && highlight < _cells.Count) _scroll.schedule.Execute(() => _scroll.ScrollTo(_cells[highlight]));
            }
            if (grew) _scroll.schedule.Execute(() => _scroll.scrollOffset = new Vector2(0, float.MaxValue));
        }

        bool NotationChanged(IReadOnlyList<TurnRecord> turns)
        {
            // An unfinished MustMoveAgain turn gains attempts without adding a turn.
            return turns.Count > 0 && _cells.Count == turns.Count && _cells[turns.Count - 1].text != turns[turns.Count - 1].Notation;
        }
    }
}
