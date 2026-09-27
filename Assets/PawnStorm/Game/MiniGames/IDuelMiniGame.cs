using System.Threading;
using System.Threading.Tasks;
using PawnStorm.Core;
using UnityEngine.UIElements;

namespace PawnStorm.Game
{
    public readonly struct DuelOutcome
    {
        public readonly DuelVerdict Verdict;
        public DuelOutcome(DuelVerdict verdict) { Verdict = verdict; }
        public bool AttackWon => Verdict == DuelVerdict.Success;
    }

    /// <summary>What a mini-game gets for one duel.</summary>
    public sealed class DuelContext
    {
        public DuelRequest Request;
        /// <summary>Empty full-screen layer the mini-game builds its UI into; removed afterwards.</summary>
        public VisualElement Root;
        public GameAssets Assets;
        public CancellationToken Cancellation;

        public DuelBreakdown Breakdown => Request.Breakdown;
        public IRandom Random => Request.Random;
        public float Chance => Request.EffectiveChance;
        public Side Attacker => Request.AttackerSide;
        public Side Defender => Request.AttackerSide.Opponent();
        public bool AttackerIsHuman => Request.AttackerKind == PlayerKind.Human;
        public bool DefenderIsHuman => Request.DefenderKind == PlayerKind.Human;
        /// <summary>Animation time multiplier (AnimationsFast shortens everything).</summary>
        public float Speed => Request.AnimationsFast ? 0.35f : 1f;
    }

    /// <summary>
    /// Unity side of a duel mini-game, implemented by a MonoBehaviour on a prefab listed in <see cref="MiniGameRegistry"/>.
    /// Contract: when at least one side chooses randomly (AI or automatic), P(attack wins) == Resolver.EffectiveChance.
    /// </summary>
    public interface IDuelMiniGame
    {
        IDuelResolver Resolver { get; }
        Task<DuelOutcome> Play(DuelContext ctx);
    }
}
