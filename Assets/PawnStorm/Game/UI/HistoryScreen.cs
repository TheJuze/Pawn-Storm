using System;
using System.Globalization;
using PawnStorm.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace PawnStorm.Game
{
    /// <summary>
    /// Finished games kept on this device, newest first: result, players, date, time control, moves and duels.
    /// A row opens the game read-only in the game screen. Layout: UI/History.uxml; the rows are built here.
    /// </summary>
    public sealed class HistoryScreen : IScreen
    {
        readonly AppRoot _app;
        readonly GameInput _input = GameInput.Create();

        public VisualElement Root { get; }

        public HistoryScreen(AppRoot app)
        {
            _app = app;
            Root = Ui.Layout(app.Assets.historyScreen);
            Ui.OnClick(Root, "back", app.ShowMainMenu);

            var list = Ui.Get<ScrollView>(Root, "list");
            var entries = app.History.List();
            Ui.Get<Label>(Root, "empty").style.display = entries.Count == 0 ? DisplayStyle.Flex : DisplayStyle.None;
            foreach (HistoryEntry e in entries) list.Add(Row(e));
        }

        VisualElement Row(HistoryEntry entry)
        {
            PgnGame g = entry.Header;
            Button row = Ui.Btn("", () => Open(entry), "history-row");

            var (text, cls) = Outcome(g);
            Ui.Lbl(text, "history-result " + cls, row).pickingMode = PickingMode.Ignore;

            VisualElement middle = Ui.El("history-main", row);
            middle.pickingMode = PickingMode.Ignore;
            Ui.Lbl($"{g.White} — {g.Black}", "history-players", middle).pickingMode = PickingMode.Ignore;
            string date = g.PlayedAt?.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture) ?? "";
            Ui.Lbl($"{date} · {TimeName(g.TimeControl)}", "history-meta", middle).pickingMode = PickingMode.Ignore;

            int moves = (g.PlyCount + 1) / 2;
            string counts = g.IsClassic ? L.T("history.counts_classic", moves) : L.T("history.counts", moves, g.DuelCount);
            Ui.Lbl(counts, "history-counts", row).pickingMode = PickingMode.Ignore;
            return row;
        }

        /// <summary>"Win" / "Loss" / "Draw" for the human against the AI; on a shared device, who won.</summary>
        static (string text, string cls) Outcome(PgnGame g)
        {
            if (g.Result == GameResult.Draw) return (L.T("history.result.draw"), "draw");
            Side winner = g.Result == GameResult.WhiteWins ? Side.White : Side.Black;
            if (g.Mode == SessionMode.VsAI)
                return winner == g.HumanSide ? (L.T("history.result.win"), "win") : (L.T("history.result.loss"), "loss");
            return (L.T(winner == Side.White ? "result.white_wins" : "result.black_wins"), "win");
        }

        static string TimeName(TimeControl tc) => tc.IsUnlimited ? L.T("menu.no_clock") : tc.Name;

        void Open(HistoryEntry entry)
        {
            PgnGame game;
            try { game = _app.History.Load(entry); }
            catch (Exception e)
            {
                // A damaged file is reported here instead of breaking the game screen.
                Debug.LogWarning($"[Pawn Storm] This saved game cannot be replayed: {e.Message}");
                return;
            }
            _app.ReviewGame(game);
        }

        /// <summary>Esc goes back to the main menu.</summary>
        public void Tick()
        {
            if (_input != null && _input.Back.WasPressedThisFrame()) _app.ShowMainMenu();
        }

        public void Dispose() { }
    }
}
