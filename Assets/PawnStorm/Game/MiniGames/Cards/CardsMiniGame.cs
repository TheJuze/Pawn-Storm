using System.Threading.Tasks;
using PawnStorm.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace PawnStorm.Game
{
    /// <summary>
    /// "Карты": 20 face-down cards, round(P·20) swords and the rest shields, shuffled at random;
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
            DuelUi.Frame f = DuelUi.Build(ctx, "Карты",
                $"В колоде {swords} {Sword} мечей и {CardsResolver.DeckSize - swords} {Shield} щитов. {attacker} тянут одну карту: меч — атака удалась.");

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
                f.Status.text = $"{attacker}: выберите карту";
                foreach (var c in cards) c.AddToClassList("pickable");
                pick = await DuelUi.WaitPick(cards, ct);
                foreach (var c in cards) c.RemoveFromClassList("pickable");
            }
            else
            {
                f.Status.text = $"{attacker} тянут карту…";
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
            return await DuelUi.Finish(ctx, f, CardsResolver.Resolve(deck, pick) == DuelVerdict.Success);
        }

        static void Reveal(VisualElement card, bool sword)
        {
            card.AddToClassList("face");
            card.AddToClassList(sword ? "sword" : "shield");
            card.Q<Label>().text = sword ? Sword : Shield;
        }
    }
}
