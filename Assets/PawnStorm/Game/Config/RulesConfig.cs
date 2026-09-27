using PawnStorm.Core;
using UnityEngine;

namespace PawnStorm.Game
{
    /// <summary>Default rules as an asset. User overrides are stored separately as JSON (stage 5).</summary>
    [CreateAssetMenu(menuName = "Pawn Storm/Rules Config", fileName = "RulesConfig")]
    public sealed class RulesConfig : ScriptableObject
    {
        [SerializeField] RuleSet rules = new RuleSet();

        /// <summary>A fresh copy; games never mutate the asset.</summary>
        public RuleSet CreateRules() => rules.Clone();
    }
}
