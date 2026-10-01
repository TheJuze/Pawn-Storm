using PawnStorm.Core;
using UnityEngine.UIElements;

namespace PawnStorm.Game
{
    /// <summary>
    /// First-launch intro: the core mechanics in four short points. Also opened from the main menu.
    /// Layout: UI/Welcome.uxml; the knight icon and the rule-dependent failure point are filled here.
    /// </summary>
    public sealed class WelcomeScreen : IScreen
    {
        public VisualElement Root { get; }

        public WelcomeScreen(AppRoot app)
        {
            Root = Ui.Layout(app.Assets.welcomeScreen);
            // "Regular chess" point: a white knight in its circle.
            VisualElement piece = Root.Q(className: "welcome-piece");
            if (piece != null) piece.style.backgroundImage = app.Assets.Piece(PieceType.Knight, Side.White);
            Ui.Get<Label>(Root, "fail-text").text = FailText(app.CreateRules());
            Ui.OnClick(Root, "start", () =>
            {
                app.Settings.welcomeSeen = true;
                app.SaveSettings();
                app.ShowMainMenu();
            });
        }

        /// <summary>
        /// What a lost (or tied) duel costs and how a checking piece is captured, under the player's saved rules.
        /// </summary>
        static string FailText(RuleSet r)
        {
            string fail = r.FailedAttackOutcome switch
            {
                FailedAttackOutcome.Bounce => "welcome.fail.bounce",
                FailedAttackOutcome.AttackerDies => "welcome.fail.attacker_dies",
                FailedAttackOutcome.Wounded => "welcome.fail.wounded",
                _ => "welcome.fail.winner_takes_square"
            };
            string text = L.T(fail);
            if (r.DrawsPossible) text += " " + L.T("welcome.tie");
            string check = r.CheckEscapeRule == CheckEscapeRule.AutoSuccess ? "welcome.check.auto" : "welcome.check.duel";
            return text + " " + L.T(check);
        }

        public void Tick() { }
        public void Dispose() { }
    }
}
