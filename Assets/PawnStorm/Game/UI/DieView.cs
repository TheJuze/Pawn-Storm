using UnityEngine;
using UnityEngine.UIElements;

namespace PawnStorm.Game
{
    /// <summary>
    /// A tabletop-style die drawn with Painter2D: the silhouette follows the number of sides like real dice
    /// (d2 coin, d4 triangle, d6 square, d8 diamond, d10 kite, d12 pentagon, d20 and up hexagon with a facet),
    /// the rolled number in the middle and "dN" underneath.
    /// </summary>
    public sealed class DieView : VisualElement
    {
        public enum Tone { Attack, Defense, Winner, Loser, Tie }

        readonly VisualElement _face;
        readonly Label _value;
        readonly int _sides;
        Color _fill, _stroke;

        public DieView(int sides, Tone tone)
        {
            _sides = sides;
            AddToClassList("die-view");
            _face = Ui.El("die-face", this);
            _face.generateVisualContent += Draw;
            _value = Ui.Lbl("?", "die-value", _face);
            Ui.Lbl("d" + sides, "die-caption", this);
            SetTone(tone);
        }

        public string Value { set => _value.text = value; }

        /// <summary>Tilt of the die face in degrees (tumbling while it rolls).</summary>
        public float Tilt { set => _face.style.rotate = new Rotate(new Angle(value)); }

        public void SetTone(Tone tone)
        {
            (_fill, _stroke) = tone switch
            {
                Tone.Attack => (new Color32(0xcf, 0xe8, 0xb5, 0xff), new Color32(0x4f, 0x7f, 0x23, 0xff)),
                Tone.Defense => (new Color32(0xf1, 0xc4, 0xc4, 0xff), new Color32(0x8a, 0x2d, 0x2d, 0xff)),
                Tone.Winner => (new Color32(0xff, 0xe0, 0x82, 0xff), new Color32(0xc8, 0x8a, 0x10, 0xff)),
                Tone.Loser => (new Color32(0x9a, 0x9a, 0x9a, 0xff), new Color32(0x5a, 0x5a, 0x5a, 0xff)),
                _ => (new Color32(0xd9, 0xd9, 0xd9, 0xff), new Color32(0x77, 0x77, 0x77, 0xff)),
            };
            EnableInClassList("loser", tone == Tone.Loser);
            _face.MarkDirtyRepaint();
        }

        void Draw(MeshGenerationContext mgc)
        {
            Rect r = _face.contentRect;
            if (r.width < 1f || r.height < 1f) return;
            Painter2D p = mgc.painter2D;
            p.lineJoin = LineJoin.Round;
            p.fillColor = _fill;
            p.strokeColor = _stroke;
            p.lineWidth = 3f;

            Vector2 P(float x, float y) => new Vector2(r.x + x * r.width, r.y + y * r.height);

            if (_sides <= 2)
            {
                p.BeginPath();
                p.Arc(P(0.5f, 0.5f), r.width * 0.46f, 0f, 360f);
                p.Fill();
                p.Stroke();
                p.lineWidth = 1.5f;
                p.strokeColor = WithAlpha(_stroke, 0.5f);
                p.BeginPath();
                p.Arc(P(0.5f, 0.5f), r.width * 0.37f, 0f, 360f);
                p.Stroke();
                return;
            }

            Vector2[] outline, facet = null;
            if (_sides <= 4)
                outline = new[] { P(0.5f, 0.04f), P(0.96f, 0.88f), P(0.04f, 0.88f) };
            else if (_sides <= 6)
            {
                outline = new[] { P(0.08f, 0.08f), P(0.92f, 0.08f), P(0.92f, 0.92f), P(0.08f, 0.92f) };
                facet = new[] { P(0.16f, 0.16f), P(0.84f, 0.16f), P(0.84f, 0.84f), P(0.16f, 0.84f) };
            }
            else if (_sides <= 8)
            {
                outline = new[] { P(0.5f, 0.02f), P(0.96f, 0.5f), P(0.5f, 0.98f), P(0.04f, 0.5f) };
                facet = new[] { P(0.5f, 0.02f), P(0.82f, 0.66f), P(0.18f, 0.66f) };
            }
            else if (_sides <= 10)
            {
                outline = new[] { P(0.5f, 0.02f), P(0.96f, 0.46f), P(0.5f, 0.98f), P(0.04f, 0.46f) };
                facet = new[] { P(0.5f, 0.02f), P(0.78f, 0.62f), P(0.5f, 0.76f), P(0.22f, 0.62f) };
            }
            else if (_sides <= 12)
            {
                outline = Regular(P, 5, 0.47f, 0.53f);
                facet = Regular(P, 5, 0.27f, 0.53f);
            }
            else
            {
                outline = Regular(P, 6, 0.48f, 0.5f);
                facet = new[] { P(0.5f, 0.2f), P(0.8f, 0.7f), P(0.2f, 0.7f) };
            }

            Polygon(p, outline);
            p.Fill();
            p.Stroke();
            if (facet == null) return;

            p.lineWidth = 1.5f;
            p.strokeColor = WithAlpha(_stroke, 0.55f);
            p.fillColor = WithAlpha(Color.white, 0.25f);
            Polygon(p, facet);
            p.Fill();
            p.Stroke();
            // Edges from the facet to the outline give the die its 3D look.
            p.BeginPath();
            foreach (Vector2 f in facet)
            {
                Vector2 nearest = outline[0];
                foreach (Vector2 o in outline) if ((o - f).sqrMagnitude < (nearest - f).sqrMagnitude) nearest = o;
                p.MoveTo(f);
                p.LineTo(nearest);
            }
            p.Stroke();
        }

        static Vector2[] Regular(System.Func<float, float, Vector2> P, int n, float radius, float cy)
        {
            var pts = new Vector2[n];
            for (int i = 0; i < n; i++)
            {
                float a = (-90f + i * 360f / n) * Mathf.Deg2Rad;
                pts[i] = P(0.5f + radius * Mathf.Cos(a), cy + radius * Mathf.Sin(a));
            }
            return pts;
        }

        static void Polygon(Painter2D p, Vector2[] pts)
        {
            p.BeginPath();
            p.MoveTo(pts[0]);
            for (int i = 1; i < pts.Length; i++) p.LineTo(pts[i]);
            p.ClosePath();
        }

        static Color WithAlpha(Color c, float a) => new Color(c.r, c.g, c.b, a);
    }
}
