using System.Collections.Generic;

namespace PawnStorm.Core
{
    /// <summary>Core side of a duel mini-game: identity and the chance its mechanics can actually represent.</summary>
    public interface IDuelResolver
    {
        string Id { get; }
        string DisplayName { get; }
        /// <summary>A mini-game may round the chance to fit its mechanics; the UI shows exactly this chance.</summary>
        float EffectiveChance(float attackerChance);
    }

    /// <summary>"Мгновенно": one roll, exact chance.</summary>
    public sealed class InstantResolver : IDuelResolver
    {
        public const string IdValue = "instant";
        public string Id => IdValue;
        public string DisplayName => "Мгновенно";
        public float EffectiveChance(float attackerChance) => attackerChance;

        public static DuelVerdict Roll(float effectiveChance, IRandom rng) =>
            rng.NextDouble() < effectiveChance ? DuelVerdict.Success : DuelVerdict.Fail;
    }

    public static class DuelResolvers
    {
        /// <summary>Resolver the rules name (Specific mode), or null in RandomEachDuel mode / when the id is unknown.</summary>
        public static IDuelResolver Preferred(RuleSet r, IReadOnlyList<IDuelResolver> available)
        {
            if (r.MiniGameMode == MiniGameMode.RandomEachDuel) return null;
            foreach (IDuelResolver x in available)
                if (x.Id == r.MiniGameId) return x;
            return null;
        }

        /// <summary>Resolver for the next duel: the configured one, a random one, or the first available as fallback.</summary>
        public static IDuelResolver Pick(RuleSet r, IReadOnlyList<IDuelResolver> available, IRandom rng)
        {
            if (available == null || available.Count == 0) return new InstantResolver();
            if (r.MiniGameMode == MiniGameMode.RandomEachDuel) return available[rng.NextInt(available.Count)];
            return Preferred(r, available) ?? available[0];
        }
    }
}
