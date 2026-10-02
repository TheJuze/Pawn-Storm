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

        // Move planning (lichess style): right-drag draws an arrow, right-click circles a square, left click clears.
        readonly VisualElement _annotations;
        readonly Dictionary<(int from, int to), Color> _arrows = new Dictionary<(int, int), Color>();
        readonly Dictionary<int, Color> _circles = new Dictionary<int, Color>();
        int _dragFrom = -1, _dragTo = -1;
        Color _dragColor;

        // Moving a piece by dragging: left press on a square that CanDrag allows, then past DragThreshold.
        const float DragThreshold = 6f;
        readonly VisualElement _ghost;
        int _pressSq = -1, _pressPointer = -1, _overSq = -1;
        Vector2 _pressPos;
        bool _dragging;

        public event Action<int> SquareClicked;
        /// <summary>Square under the pointer, -1 when it leaves the board. Second argument: pointer position in panel space.</summary>
        public event Action<int, Vector2> SquareHovered;
        /// <summary>May the piece on this square be picked up? Asked right after <see cref="SquareClicked"/>.</summary>
        public Func<int, bool> CanDrag;
        /// <summary>A dragged piece was released: from, to (-1 = off the board).</summary>
        public event Action<int, int> PieceDropped;
        /// <summary>A left press that could have become a drag ended without moving (a plain click on that square).</summary>
        public event Action<int> PressReleased;

        public BoardView(GameAssets assets)
        {
            _assets = assets;
            AddToClassList("board");
            for (int sq = 0; sq < 64; sq++)
            {
                int s = sq;
                var cell = Ui.El(Squares.IsLight(sq) ? "square light" : "square dark", this);
                cell.RegisterCallback<PointerDownEvent>(e =>
                {
                    if (e.button == 0)
                    {
                        ClearAnnotations();
                        SquareClicked?.Invoke(s);
                        if (_pressSq < 0 && CanDrag != null && CanDrag(s)) BeginPress(s, e.pointerId, e.position);
                    }
                    else if (e.button == 1)
                    {
                        _dragFrom = _dragTo = s;
                        _dragColor = AnnotationColor(e.shiftKey, e.ctrlKey || e.commandKey, e.altKey);
                        _annotations.MarkDirtyRepaint();
                    }
                });
                cell.RegisterCallback<PointerEnterEvent>(e =>
                {
                    if (_dragFrom >= 0 && _dragTo != s) { _dragTo = s; _annotations.MarkDirtyRepaint(); }
                    SquareHovered?.Invoke(s, e.position);
                });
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
            // Over the pieces, under the poof effects.
            _annotations = Ui.El("board-annotations", this);
            _annotations.pickingMode = PickingMode.Ignore;
            _annotations.style.position = UnityEngine.UIElements.Position.Absolute;
            _annotations.style.left = 0;
            _annotations.style.top = 0;
            _annotations.style.right = 0;
            _annotations.style.bottom = 0;
            _annotations.generateVisualContent += DrawAnnotations;

            _ghost = Ui.El("drag-ghost", this);
            _ghost.pickingMode = PickingMode.Ignore;
            _ghost.style.display = DisplayStyle.None;

            RegisterCallback<PointerMoveEvent>(OnPointerMove);
            RegisterCallback<PointerUpEvent>(e =>
            {
                if (e.button == 1) FinishAnnotation();
                else if (e.button == 0 && e.pointerId == _pressPointer) EndPress(e.position);
            });
            RegisterCallback<PointerCaptureOutEvent>(_ => CancelPress());
            RegisterCallback<PointerLeaveEvent>(e =>
            {
                CancelAnnotation();
                SquareHovered?.Invoke(-1, e.position);
            });
            Layout();
        }

        // ---- dragging a piece ----

        void BeginPress(int sq, int pointerId, Vector2 pos)
        {
            _pressSq = sq;
            _pressPointer = pointerId;
            _pressPos = pos;
            _dragging = false;
            this.CapturePointer(pointerId); // moves and the release reach the board even outside it
        }

        void OnPointerMove(PointerMoveEvent e)
        {
            if (_pressSq < 0 || e.pointerId != _pressPointer) return;
            Vector2 pos = e.position;
            if (!_dragging)
            {
                if ((pos - _pressPos).sqrMagnitude < DragThreshold * DragThreshold) return;
                _dragging = true;
                _ghost.style.backgroundImage = _pieces[_pressSq].resolvedStyle.backgroundImage;
                _ghost.style.width = Length.Percent(12.5f);
                _ghost.style.height = Length.Percent(12.5f);
                _ghost.style.display = DisplayStyle.Flex;
                _ghost.BringToFront();
                _pieces[_pressSq].AddToClassList("dragged");
                AddToClassList("dragging");
            }
            Vector2 local = this.WorldToLocal(pos);
            float cell = contentRect.width / 8f;
            _ghost.style.left = local.x - cell * 0.5f;
            _ghost.style.top = local.y - cell * 0.5f;
            int over = SquareAt(local);
            if (over != _overSq)
            {
                if (_overSq >= 0) _squares[_overSq].RemoveFromClassList("drag-over");
                _overSq = over;
                if (over >= 0) _squares[over].AddToClassList("drag-over");
                SquareHovered?.Invoke(over, pos); // the capture chances follow the dragged piece
            }
        }

        void EndPress(Vector2 pos)
        {
            int from = _pressSq;
            bool dragged = _dragging;
            int to = SquareAt(this.WorldToLocal(pos));
            ReleasePress();
            if (dragged) PieceDropped?.Invoke(from, to);
            else PressReleased?.Invoke(from);
        }

        /// <summary>The press ends without a move (capture lost, e.g. the board was rebuilt).</summary>
        void CancelPress()
        {
            if (_pressSq < 0) return;
            ReleasePress();
        }

        void ReleasePress()
        {
            int pointer = _pressPointer;
            if (_pressSq >= 0) _pieces[_pressSq].RemoveFromClassList("dragged");
            if (_overSq >= 0) _squares[_overSq].RemoveFromClassList("drag-over");
            _pressSq = _pressPointer = _overSq = -1;
            _dragging = false;
            _ghost.style.display = DisplayStyle.None;
            RemoveFromClassList("dragging");
            if (pointer >= 0 && this.HasPointerCapture(pointer)) this.ReleasePointer(pointer);
        }

        /// <summary>Square at a board-local point, -1 outside the board.</summary>
        int SquareAt(Vector2 local)
        {
            Rect r = contentRect;
            if (r.width <= 0f || !r.Contains(local)) return -1;
            int col = Mathf.Clamp((int)(local.x / (r.width / 8f)), 0, 7);
            int row = Mathf.Clamp((int)(local.y / (r.height / 8f)), 0, 7);
            int file = _flipped ? 7 - col : col;
            int rank = _flipped ? row : 7 - row;
            return Squares.Make(file, rank);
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
            _annotations?.MarkDirtyRepaint();
        }

        public void SetPosition(Position pos)
        {
            for (int sq = 0; sq < 64; sq++)
            {
                Piece p = pos[sq];
                _pieces[sq].style.backgroundImage = p.IsNone ? null : _assets.Piece(p.Type, p.Side);
                _squares[sq].EnableInClassList("occupied", !p.IsNone);
                _wounds[sq].text = p.Wounds > 0 ? "⚕" + (p.Wounds > 1 ? p.Wounds.ToString() : "") : "";
                _wounds[sq].style.display = p.Wounds > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }

        static readonly string[] HighlightClasses = { "selected", "target", "target-capture", "target-blocked", "target-risky", "last-move", "in-check", "hovered", "no-moves", "inspected", "ghost", "ghost-capture" };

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

            // Fixed length whatever the duel animation setting: it runs on its own and never holds up the game.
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

        // ---- move planning: arrows and circles ----

        static readonly Color Green = new Color(0.08f, 0.47f, 0.11f, 0.8f);
        static readonly Color Red = new Color(0.53f, 0.13f, 0.13f, 0.8f);
        static readonly Color Blue = new Color(0.0f, 0.19f, 0.53f, 0.8f);
        static readonly Color Yellow = new Color(0.9f, 0.63f, 0.0f, 0.8f);

        /// <summary>Plain: green; Shift: red; Ctrl: blue; Alt: yellow.</summary>
        static Color AnnotationColor(bool shift, bool ctrl, bool alt) => shift ? Red : ctrl ? Blue : alt ? Yellow : Green;

        public void ClearAnnotations()
        {
            CancelAnnotation();
            if (_arrows.Count == 0 && _circles.Count == 0) return;
            _arrows.Clear();
            _circles.Clear();
            _annotations.MarkDirtyRepaint();
        }

        void CancelAnnotation()
        {
            if (_dragFrom < 0) return;
            _dragFrom = _dragTo = -1;
            _annotations.MarkDirtyRepaint();
        }

        /// <summary>Drawing the same mark again in the same colour erases it; another colour repaints it.</summary>
        void FinishAnnotation()
        {
            if (_dragFrom < 0) return;
            if (_dragFrom == _dragTo) Toggle(_circles, _dragFrom, _dragColor);
            else Toggle(_arrows, (_dragFrom, _dragTo), _dragColor);
            _dragFrom = _dragTo = -1;
            _annotations.MarkDirtyRepaint();
        }

        static void Toggle<TKey>(Dictionary<TKey, Color> marks, TKey key, Color color)
        {
            if (marks.TryGetValue(key, out Color old) && old == color) marks.Remove(key);
            else marks[key] = color;
        }

        Vector2 Center(int sq, float cell)
        {
            int col = _flipped ? 7 - Squares.File(sq) : Squares.File(sq);
            int row = _flipped ? Squares.Rank(sq) : 7 - Squares.Rank(sq);
            return new Vector2((col + 0.5f) * cell, (row + 0.5f) * cell);
        }

        void DrawAnnotations(MeshGenerationContext mgc)
        {
            float cell = _annotations.contentRect.width / 8f;
            if (cell <= 0f) return;
            Painter2D p = mgc.painter2D;
            foreach (var c in _circles) Circle(p, c.Key, c.Value, cell);
            foreach (var a in _arrows) Arrow(p, a.Key.from, a.Key.to, a.Value, cell);
            if (_dragFrom >= 0)
            {
                // The mark being drawn is paler until the button is released.
                Color preview = _dragColor;
                preview.a *= 0.6f;
                if (_dragTo == _dragFrom) Circle(p, _dragFrom, preview, cell);
                else if (_dragTo >= 0) Arrow(p, _dragFrom, _dragTo, preview, cell);
            }
        }

        void Circle(Painter2D p, int sq, Color color, float cell)
        {
            float width = cell * 0.07f;
            p.strokeColor = color;
            p.lineWidth = width;
            p.BeginPath();
            p.Arc(Center(sq, cell), cell * 0.5f - width * 0.5f, new Angle(0f, AngleUnit.Degree), new Angle(360f, AngleUnit.Degree));
            p.Stroke();
        }

        /// <summary>Straight arrow centre to centre; a knight jump bends into an L, first along the long leg.</summary>
        void Arrow(Painter2D p, int from, int to, Color color, float cell)
        {
            Vector2 a = Center(from, cell), b = Center(to, cell);
            int df = Math.Abs(Squares.File(to) - Squares.File(from)), dr = Math.Abs(Squares.Rank(to) - Squares.Rank(from));
            bool knight = df == 1 && dr == 2 || df == 2 && dr == 1;
            Vector2 corner = Mathf.Abs(b.x - a.x) > Mathf.Abs(b.y - a.y) ? new Vector2(b.x, a.y) : new Vector2(a.x, b.y);
            Vector2 last = knight ? corner : a;

            float head = cell * 0.42f, halfWidth = cell * 0.2f;
            Vector2 dir = (b - last).normalized;
            Vector2 tip = b - dir * cell * 0.1f;
            Vector2 baseMid = tip - dir * head;
            Vector2 normal = new Vector2(-dir.y, dir.x);

            p.strokeColor = color;
            p.lineWidth = cell * 0.16f;
            p.lineCap = LineCap.Butt;
            p.lineJoin = LineJoin.Miter;
            p.BeginPath();
            p.MoveTo(a);
            if (knight) p.LineTo(corner);
            p.LineTo(baseMid);
            p.Stroke();

            p.fillColor = color;
            p.BeginPath();
            p.MoveTo(tip);
            p.LineTo(baseMid + normal * halfWidth);
            p.LineTo(baseMid - normal * halfWidth);
            p.ClosePath();
            p.Fill();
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
        readonly VisualElement _reaction;
        int _reactionId;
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
            _reaction = Ui.El("panel-reaction", top);
            _reaction.pickingMode = PickingMode.Ignore;
            Ui.El("player-spacer", top);
            _clock = Ui.Lbl("", "clock", top);
            VisualElement bottom = Ui.El("player-bottom", this);
            _captured = Ui.El("captured", bottom);
            _advantage = Ui.Lbl("", "advantage", bottom);
        }

        public void SetPlayer(string name, bool active, bool thinking)
        {
            // Another player in this panel (the board was flipped): a reaction in flight belonged to the previous one.
            if (_name.text != name && _reaction.childCount > 0)
            {
                _reactionId++;
                _reaction.RemoveFromClassList("shown");
                _reaction.RemoveFromClassList("leaving");
                _reaction.Clear();
            }
            _name.text = name;
            _dot.EnableInClassList("active", active);
            _dot.EnableInClassList("thinking", thinking);
            EnableInClassList("active", active);
        }

        /// <summary>The player's reaction beside their name for a moment (a newer one replaces it).</summary>
        public void ShowReaction(Reaction reaction)
        {
            int id = ++_reactionId;
            _reaction.Clear();
            _reaction.RemoveFromClassList("shown");
            _reaction.RemoveFromClassList("leaving");
            _reaction.Add(new ReactionFace(reaction, "reaction-face panel-reaction-face"));
            // In: slides into place; after a while: drifts aside and fades (USS transitions); then back to the start pose.
            _reaction.schedule.Execute(() => { if (id == _reactionId) _reaction.AddToClassList("shown"); }).ExecuteLater(20);
            _reaction.schedule.Execute(() => { if (id == _reactionId) _reaction.AddToClassList("leaving"); }).ExecuteLater(2200);
            _reaction.schedule.Execute(() =>
            {
                if (id != _reactionId) return;
                _reaction.RemoveFromClassList("shown");
                _reaction.RemoveFromClassList("leaving");
                _reaction.Clear();
            }).ExecuteLater(3100);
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
            _captured.EnableInClassList("black", capturedSide == Side.Black);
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
