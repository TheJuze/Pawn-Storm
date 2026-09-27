using System.Collections.Generic;
using PawnStorm.Core;
using UnityEngine;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

namespace PawnStorm.Game
{
    /// <summary>Entry point on the scene's UIDocument: owns the current screen and ticks it.</summary>
    [RequireComponent(typeof(UIDocument), typeof(Sfx))]
    public sealed class AppRoot : MonoBehaviour
    {
        [SerializeField] GameAssets assets;

        UIDocument _doc;
        IScreen _screen;

        public GameAssets Assets => assets;
        public Sfx Sfx { get; private set; }
        /// <summary>User preferences (rules, sound, display, last time control), persisted as JSON.</summary>
        public UserSettings Settings { get; private set; }

        void Awake()
        {
            // Clocks keep ticking (and flags fall) while the window is in the background.
            Application.runInBackground = true;
        }

        void OnEnable()
        {
            if (assets == null)
            {
                Debug.LogError("[Pawn Storm] AppRoot has no GameAssets. Run Pawn Storm ▸ Setup Project Assets.", this);
                enabled = false;
                return;
            }
            _doc = GetComponent<UIDocument>();
            Sfx = GetComponent<Sfx>();
            Settings = SettingsStore.Load(SettingsStore.DefaultPath, CreateDefaultRules());
            Sfx.Enabled = Settings.sound;
            VisualElement root = _doc.rootVisualElement;
            if (assets.styles != null && !root.styleSheets.Contains(assets.styles)) root.styleSheets.Add(assets.styles);
            if (assets.font != null) root.style.unityFontDefinition = FontDefinition.FromSDFFont(assets.font);
            root.AddToClassList("app");
            ShowMainMenu();
        }

        void OnDisable()
        {
            _screen?.Dispose();
            _screen = null;
        }

        void Update() => _screen?.Tick();

        /// <summary>Rules for a new game: the user's saved rules.</summary>
        public RuleSet CreateRules() => Settings.rules.Clone();

        /// <summary>Factory defaults from the RulesConfig asset.</summary>
        public RuleSet CreateDefaultRules() => assets.rules != null ? assets.rules.CreateRules() : new RuleSet();

        public List<IDuelResolver> Resolvers()
        {
            List<IDuelResolver> list = assets.miniGames != null ? assets.miniGames.Resolvers() : new List<IDuelResolver>();
            if (list.Count == 0) list.Add(new InstantResolver());
            return list;
        }

        public void SaveSettings()
        {
            try { SettingsStore.Save(SettingsStore.DefaultPath, Settings); }
            catch (System.Exception e) { Debug.LogException(e); }
        }

        public void ShowMainMenu() => Show(new MainMenuScreen(this));

        public void ShowSettings() => Show(new SettingsScreen(this));

        public void StartGame(GameConfig config) => Show(new GameScreen(this, config));

        void Show(IScreen screen)
        {
            IScreen old = _screen;
            _screen = null;
            old?.Dispose();
            VisualElement root = _doc.rootVisualElement;
            root.Clear();
            _screen = screen;
            root.Add(screen.Root);
        }
    }
}
