using System;
using System.Threading;
using System.Threading.Tasks;
using PawnStorm.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace PawnStorm.Game
{
    /// <summary>Tiny builders for UI Toolkit elements.</summary>
    public static class Ui
    {
        public static VisualElement El(string classes = null, VisualElement parent = null)
        {
            var e = new VisualElement();
            AddClasses(e, classes);
            parent?.Add(e);
            return e;
        }

        public static Label Lbl(string text, string classes = null, VisualElement parent = null)
        {
            var l = new Label(text);
            AddClasses(l, classes);
            parent?.Add(l);
            return l;
        }

        public static Button Btn(string text, Action onClick, string classes = null, VisualElement parent = null)
        {
            var b = new Button(onClick) { text = text };
            AddClasses(b, classes);
            parent?.Add(b);
            return b;
        }

        public static VisualElement PieceIcon(GameAssets assets, PieceType type, Side side, string classes = "piece-icon", VisualElement parent = null)
        {
            var e = El(classes, parent);
            e.style.backgroundImage = assets.Piece(type, side);
            return e;
        }

        static void AddClasses(VisualElement e, string classes)
        {
            if (string.IsNullOrEmpty(classes)) return;
            foreach (string c in classes.Split(' ')) if (c.Length > 0) e.AddToClassList(c);
        }

        /// <summary>Completes when the button is clicked (or throws on cancellation).</summary>
        public static async Task WaitClick(Button b, CancellationToken ct)
        {
            var tcs = new TaskCompletionSource<bool>();
            void Handler() => tcs.TrySetResult(true);
            b.clicked += Handler;
            try
            {
                using (ct.Register(() => tcs.TrySetCanceled()))
                    await tcs.Task;
            }
            finally
            {
                b.clicked -= Handler; // nothing keeps the button alive after the wait
            }
        }

        public static async Task Delay(float seconds, CancellationToken ct)
        {
            if (seconds <= 0f) return;
            await Awaitable.WaitForSecondsAsync(seconds, ct);
        }
    }

    /// <summary>Russian UI strings that depend on game state.</summary>
    public static class UiText
    {
        public static string SideNom(Side s) => s == Side.White ? "Белые" : "Чёрные";
        public static string SideGen(Side s) => s == Side.White ? "белых" : "чёрных";
        public static string SideIns(Side s) => s == Side.White ? "белыми" : "чёрными";

        public static string Result(GameStatus s) => s.Result switch
        {
            GameResult.WhiteWins => "Белые победили",
            GameResult.BlackWins => "Чёрные победили",
            GameResult.Draw when s.Reason == GameEndReason.Aborted => "Партия прервана",
            GameResult.Draw => "Ничья",
            _ => ""
        };

        public static string Reason(GameEndReason r) => r switch
        {
            GameEndReason.Checkmate => "мат",
            GameEndReason.Stalemate => "пат",
            GameEndReason.ThreefoldRepetition => "троекратное повторение",
            GameEndReason.FiftyMoveRule => "правило 50 ходов",
            GameEndReason.InsufficientMaterial => "недостаточно материала",
            GameEndReason.Timeout => "время истекло",
            GameEndReason.TimeoutVsLoneKing => "время истекло, но у соперника только король",
            GameEndReason.Resignation => "сдача",
            GameEndReason.DrawAgreement => "по соглашению",
            GameEndReason.Aborted => "до первых ходов",
            _ => ""
        };

        public static string ResultLine(GameStatus s) => $"{Result(s)} · {Reason(s.Reason)}";

        public static string FailText(FailureReport f) => f.Result switch
        {
            FailResult.DefenderTookSquare => "атакующий погиб, защитник занял " + Squares.Name(f.DefenderTo)
                + (f.DefenderPromotion != PieceType.None ? $" и превратился в: {PieceNames.Ru(f.DefenderPromotion)}" : ""),
            FailResult.DefenderPinnedStayed => "атакующий погиб, связанный защитник остался на месте",
            FailResult.Bounced => "отскок, ход потрачен",
            FailResult.KingBounced => "король отскочил",
            FailResult.AttackerDied => "атакующий погиб",
            FailResult.BothDestroyed => "ничья — обе фигуры погибли",
            FailResult.AttackerWounded => f.WoundApplied ? "атакующий ранен (−1 сила)" : "атакующий ранен, но сила уже минимальна",
            _ => "провал"
        };

        /// <summary>"Конь e3 × пешка d5: провал (43%) — атакующий погиб, защитник занял e3".</summary>
        public static string DuelSummary(PlyRecord p)
        {
            TurnResult t = p.Turn;
            int pct = Mathf.RoundToInt(p.Chance * 100f);
            string head = $"{PieceNames.Ru(t.Mover.Type)} {Squares.Name(t.Move.From)} × {PieceNames.RuAccusative(t.Victim.Type)} {Squares.Name(t.Move.VictimSquare)}";
            if (t.Verdict == DuelVerdict.Success) return $"{head}: успех ({pct}%)";
            if (t.Verdict == DuelVerdict.Draw) return $"{head}: ничья ({Mathf.RoundToInt(p.DrawChance * 100f)}%) — обе фигуры погибли";
            return $"{head}: провал ({pct}%) — {FailText(t.Failure)}";
        }
    }
}
