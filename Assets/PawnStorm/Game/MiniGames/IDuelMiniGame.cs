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
        /// <summary>The screen's dialogs: pointer tooltips above the duel window.</summary>
        public Dialogs Dialogs;
        public CancellationToken Cancellation;

        public DuelBreakdown Breakdown => Request.Breakdown;
        public IRandom Random => Request.Random;
        public float Chance => Request.EffectiveChance;
        public DuelOdds Odds => Request.Odds;
        public Side Attacker => Request.AttackerSide;
        public Side Defender => Request.AttackerSide.Opponent();
        /// <summary>A person makes the attacker's choices (here or on the other device); false = the AI, i.e. random.</summary>
        public bool AttackerIsHuman => Request.AttackerKind != PlayerKind.AI;
        /// <summary>A person makes the defender's choices (here or on the other device).</summary>
        public bool DefenderIsHuman => Request.DefenderKind != PlayerKind.AI;
        /// <summary>The side's choices are made on this device (its buttons are shown here).</summary>
        public bool IsLocal(Side side) => (side == Attacker ? Request.AttackerKind : Request.DefenderKind) == PlayerKind.Human;
        /// <summary>An online game is being replayed after a reconnect: no animation, no UI.</summary>
        public bool FastForward => Request.Inputs != null && Request.Inputs.FastForward;
        /// <summary>Animation time multiplier: 1 = normal, 0 = instant (RuleSet.DuelAnimationSeconds relative to its default).</summary>
        public float Speed => FastForward ? 0f : Request.AnimationSeconds / RuleSet.DefaultDuelAnimation;
        /// <summary>Whose win / tie / lose the window shows: this device's player, or the attacker when both or neither are here.</summary>
        public Side Me => IsLocal(Attacker) ? Attacker : IsLocal(Defender) ? Defender : Attacker;

        /// <summary>Only an attacker playing on this device may call the attack off, and only before committing.</summary>
        public bool CanWithdraw => IsLocal(Attacker);

        /// <summary>
        /// A person's decision: asked from this device's UI by <paramref name="chooseHere"/> when the side plays here,
        /// otherwise received from the other device. Offline it is just <paramref name="chooseHere"/>.
        /// </summary>
        public Task<int> Decide(Side side, System.Func<CancellationToken, Task<int>> chooseHere, System.Func<int, bool> valid = null) =>
            Request.Inputs != null ? Request.Inputs.Decide(side, chooseHere, valid, Cancellation) : chooseHere(Cancellation);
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
