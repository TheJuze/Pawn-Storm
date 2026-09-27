using System.Collections.Generic;
using PawnStorm.Core;
using UnityEngine;

namespace PawnStorm.Game
{
    /// <summary>
    /// List of mini-game prefabs. Each prefab has a component implementing <see cref="IDuelMiniGame"/>.
    /// Adding a mini-game = new prefab + an entry here; no other code changes.
    /// </summary>
    [CreateAssetMenu(menuName = "Pawn Storm/Mini-Game Registry", fileName = "MiniGameRegistry")]
    public sealed class MiniGameRegistry : ScriptableObject
    {
        public List<GameObject> prefabs = new List<GameObject>();

        public List<IDuelResolver> Resolvers()
        {
            var list = new List<IDuelResolver>();
            foreach (GameObject p in prefabs)
            {
                IDuelMiniGame game = p != null ? p.GetComponent<IDuelMiniGame>() : null;
                if (game != null) list.Add(game.Resolver);
            }
            return list;
        }

        public GameObject PrefabFor(string id)
        {
            foreach (GameObject p in prefabs)
            {
                IDuelMiniGame game = p != null ? p.GetComponent<IDuelMiniGame>() : null;
                if (game != null && game.Resolver.Id == id) return p;
            }
            return null;
        }
    }
}
