using System.Threading;
using System.Threading.Tasks;
using PawnStorm.Core;
using UnityEngine.UIElements;

namespace PawnStorm.Game
{
    public readonly struct DuelOutcome
    {
        /// <summary>Null = the attacker withdrew before anything was decided.</summary>
        public readonly DuelVerdict? Verdict;
        public DuelOutcome(DuelVerdict verdict) { Verdict = verdict; }
        DuelOutcome(bool _) { Verdict = null; }

        public static readonly DuelOutcome Withdrawn = new DuelOutcome(false);
        public bool AttackWon => Verdict == DuelVerdict.Success;
    }

    /// <summary>What a mini-game gets for one duel.</summary>
    public sealed class DuelContext
    {
        readonly TaskCompletionSource<bool> _withdraw = new TaskCompletionSource<bool>();

        public DuelRequest Request;
        /// <summary>Empty full-screen layer the mini-game builds its UI into; removed afterwards.</summary>
        public VisualElement Root;
        public GameAssets Assets;
        public CancellationToken Cancellation;

        public DuelBreakdown Breakdown => Request.Breakdown;
        public IRandom Random => Request.Random;
        public float Chance => Request.EffectiveChance;
        public DuelOdds Odds => Request.Odds;
        public Side Attacker => Request.AttackerSide;
        public Side Defender => Request.AttackerSide.Opponent();
        public bool AttackerIsHuman => Request.AttackerKind == PlayerKind.Human;
        public bool DefenderIsHuman => Request.DefenderKind == PlayerKind.Human;
        /// <summary>Animation time multiplier: 1 = normal, 0 = instant (RuleSet.DuelAnimationSeconds relative to its default).</summary>
        public float Speed => Request.AnimationSeconds / RuleSet.DefaultDuelAnimation;
        /// <summary>Saves the auto-start choice made in the duel window (settings and the running game).</summary>
        public System.Action<bool> AutoStartChanged;

        /// <summary>Only a human attacker may call the attack off, and only before committing.</summary>
        public bool CanWithdraw => AttackerIsHuman;
        /// <summary>Completes when the attacker asks to withdraw (button or Esc).</summary>
        public Task Withdrawn => _withdraw.Task;
        public void RequestWithdraw()
        {
            if (CanWithdraw) _withdraw.TrySetResult(true);
        }
    }

    /// <summary>
    /// Unity side of a duel mini-game, implemented by a MonoBehaviour on a prefab listed in <see cref="MiniGameRegistry"/>.
    /// Contract: when at least one side chooses randomly (AI or automatic), the result frequencies equal Resolver.Odds.
    /// A human attacker may withdraw (<see cref="DuelOutcome.Withdrawn"/>) until their first commitment.
    /// </summary>
    public interface IDuelMiniGame
    {
        IDuelResolver Resolver { get; }
        Task<DuelOutcome> Play(DuelContext ctx);
    }
}
