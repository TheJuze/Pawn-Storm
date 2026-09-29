using System.Threading;
using System.Threading.Tasks;
using PawnStorm.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace PawnStorm.Game
{
    /// <summary>
    /// <see cref="IDuelInteraction"/> for this device: spawns the mini-game prefab for the chosen resolver,
    /// lets it run in an overlay layer and hands the verdict (or a withdrawal) back to the session.
    /// </summary>
    public sealed class MiniGameHost : IDuelInteraction
    {
        readonly MiniGameRegistry _registry;
        readonly GameAssets _assets;
        readonly VisualElement _overlay;
        readonly Transform _parent;
        readonly Dialogs _dialogs;
        readonly System.Action<bool> _autoStartChanged;
        DuelContext _current;

        public MiniGameHost(GameAssets assets, VisualElement overlay, Transform parent, Dialogs dialogs, System.Action<bool> autoStartChanged)
        {
            _assets = assets;
            _registry = assets.miniGames;
            _overlay = overlay;
            _parent = parent;
            _dialogs = dialogs;
            _autoStartChanged = autoStartChanged;
        }

        public bool DuelOpen => _current != null;

        /// <summary>Esc: the attacker calls the attack off (ignored once committed or for an AI attacker).</summary>
        public void RequestWithdraw() => _current?.RequestWithdraw();

        public async Task<DuelVerdict?> ResolveDuelAsync(DuelRequest request, CancellationToken ct)
        {
            GameObject prefab = _registry != null ? _registry.PrefabFor(request.Resolver.Id) : null;
            if (prefab == null)
            {
                Debug.LogWarning($"No mini-game prefab for '{request.Resolver.Id}', rolling instantly.");
                return InstantResolver.Roll(request.Breakdown, request.Random);
            }

            GameObject instance = Object.Instantiate(prefab, _parent);
            VisualElement layer = Ui.El("minigame-layer", _overlay);
            var ctx = new DuelContext { Request = request, Root = layer, Assets = _assets, Cancellation = ct, AutoStartChanged = _autoStartChanged };
            _current = ctx;
            try
            {
                var game = instance.GetComponent<IDuelMiniGame>();
                DuelOutcome outcome = await game.Play(ctx);
                return outcome.Verdict;
            }
            finally
            {
                if (_current == ctx) _current = null;
                layer.RemoveFromHierarchy();
                if (instance != null) Object.Destroy(instance);
            }
        }

        public Task<PieceType> ChooseDefenderPromotionAsync(Side owner, int square, CancellationToken ct) =>
            _dialogs.PickPromotion(owner, L.T("dialog.defender_promotion.title", UiText.SideNom(owner), Squares.Name(square)), ct);
    }
}
