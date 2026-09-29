using System.Threading.Tasks;
using PawnStorm.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace PawnStorm.Game
{
    /// <summary>
    /// "Cards": 20 face-down cards, round(P·20) swords and the rest shields, shuffled at random;
    /// the attacker draws one. Sword → attack wins. The shuffle makes P(win) = swords/20 for any pick.
    /// </summary>
    public sealed class CardsMiniGame : MonoBehaviour, IDuelMiniGame
    {
        const string Sword = "🗡";
        const string Shield = "🛡";
        static readonly CardsResolver SharedResolver = new CardsResolver();
        public IDuelResolver Resolver => SharedResolver;

        public async Task<DuelOutcome> Play(DuelContext ctx)
        {
            var ct = ctx.Cancellation;
            int swords = CardsResolver.Swords(ctx.Breakdown.Chance);
            string attacker = UiText.SideNom(ctx.Attacker);
            DuelUi.Frame f = DuelUi.Build(ctx, L.T(SharedResolver.NameKey),
                L.T("cards.rules", swords, Sword, CardsResolver.DeckSize - swords, Shield, attacker));

            bool[] deck = CardsResolver.Shuffle(swords, ctx.Random);
            VisualElement grid = Ui.El("cards-grid", f.Body);
            var cards = new VisualElement[CardsResolver.DeckSize];
            for (int i = 0; i < cards.Length; i++)
            {
                cards[i] = Ui.El("card", grid);
                Ui.Lbl("", "card-face", cards[i]);
            }

            int pick;
            if (ctx.AttackerIsHuman)
            {
                ctx.Request.SetActor(ctx.Attacker);
                f.Status.text = L.T("cards.pick_prompt", attacker);
                foreach (var c in cards) c.AddToClassList("pickable");
                var (committed, chosen) = await DuelUi.CommitOrWithdrawPick(ctx, f, t => DuelUi.WaitPick(cards, t));
                if (!committed) return DuelOutcome.Withdrawn;
                pick = chosen;
                foreach (var c in cards) c.RemoveFromClassList("pickable");
            }
            else
            {
                DuelUi.Committed(f);
                f.Status.text = L.T("cards.drawing", attacker);
                await Ui.Delay(0.6f * ctx.Speed, ct);
                pick = ctx.Random.NextInt(CardsResolver.DeckSize);
            }
            ctx.Request.SetActor(null);

            Reveal(cards[pick], deck[pick]);
            cards[pick].AddToClassList("picked");
            await Ui.Delay(0.5f * ctx.Speed, ct);
            for (int i = 0; i < cards.Length; i++)
                if (i != pick)
                {
                    Reveal(cards[i], deck[i]);
                    cards[i].AddToClassList("dim");
                }
            DuelVerdict cardVerdict = CardsResolver.Resolve(deck, pick);
            return await DuelUi.Finish(ctx, f, cardVerdict, L.T("cards.drawn", pick + 1, L.T(deck[pick] ? "cards.sword" : "cards.shield")));
        }

        static void Reveal(VisualElement card, bool sword)
        {
            card.AddToClassList("face");
            card.AddToClassList(sword ? "sword" : "shield");
            card.Q<Label>().text = sword ? Sword : Shield;
        }
    }
}
