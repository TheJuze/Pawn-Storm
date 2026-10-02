using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using PawnStorm.Core;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

namespace PawnStorm.Game
{
    /// <summary>Entry point on the scene's PanelRenderer: owns the current screen and ticks it.</summary>
    [RequireComponent(typeof(PanelRenderer), typeof(Sfx))]
    public sealed class AppRoot : MonoBehaviour
    {
        [SerializeField] GameAssets assets;

        PanelRenderer _panel;
        /// <summary>The panel's root element; null until the PanelRenderer has built its UI.</summary>
        VisualElement _root;
        IScreen _screen;
        /// <summary>Creates the screen shown now; used again when the panel is rebuilt.</summary>
        Func<IScreen> _createScreen;

        public GameAssets Assets => assets;
        public Sfx Sfx { get; private set; }
        /// <summary>User preferences (rules, sound, display, last time control), persisted as JSON.</summary>
        public UserSettings Settings { get; private set; }
        /// <summary>Finished games kept on this device.</summary>
        public GameHistoryStore History { get; private set; }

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
            _panel = GetComponent<PanelRenderer>();
            _panel.RegisterUIReloadCallback(OnUIReload);
            OnlineService.Instance.SetupReceived += OnOnlineSetup;
            OnlineService.Instance.RematchStarting += OnOnlineRematch;
            Sfx = GetComponent<Sfx>();
            StartCoroutine(Boot());
        }

        IEnumerator Boot()
        {
            yield return LocalizationSettings.InitializationOperation;
            SettingsStore.CopyFromOldProductFolder(SettingsStore.DefaultPath);
            Settings = SettingsStore.Load(SettingsStore.DefaultPath, CreateDefaultRules());
            History = new GameHistoryStore(GameHistoryStore.DefaultDir);
            ApplyLocale();
            yield return L.Load();
            Sfx.Enabled = Settings.sound;
            while (_root == null) yield return null;
            if (Settings.welcomeSeen) ShowMainMenu();
            else ShowWelcome();
        }

        /// <summary>
        /// Called by the PanelRenderer when the callback is registered and each time it rebuilds the panel (a UXML/USS
        /// live reload in the Editor, a Panel Settings change). A rebuild releases every element of the old tree, so
        /// the current screen is created anew; a game screen starts a new game with the same settings.
        /// </summary>
        void OnUIReload(PanelRenderer panel, VisualElement root, int version)
        {
            _root = root;
            if (assets.styles != null && !root.styleSheets.Contains(assets.styles)) root.styleSheets.Add(assets.styles);
            if (assets.font != null) root.style.unityFontDefinition = FontDefinition.FromSDFFont(assets.font);
            root.AddToClassList("app");
            if (_createScreen != null) Show(_createScreen);
        }

        void OnDisable()
        {
            if (_panel != null) _panel.UnregisterUIReloadCallback(OnUIReload);
            OnlineService.Instance.SetupReceived -= OnOnlineSetup;
            OnlineService.Instance.RematchStarting -= OnOnlineRematch;
            StopAllCoroutines(); // boot or a language switch must not show a screen while disabled
            _screen?.Root.RemoveFromHierarchy(); // the panel may stay up; its buttons must not reach this AppRoot
            _root = null;
            _createScreen = null;
            _screen?.Dispose();
            _screen = null;
        }

        void Update() => _screen?.Tick();

        /// <summary>
        /// Rules for a new game: the user's saved rules. Outside developer mode duels are always the dice
        /// (the other mini-games are not released yet).
        /// </summary>
        public RuleSet CreateRules()
        {
            RuleSet r = Settings.rules.Clone();
            if (!Settings.devMode)
            {
                r.MiniGameMode = MiniGameMode.Specific;
                r.MiniGameId = InstantResolver.IdValue;
            }
            return r;
        }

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

        /// <summary>Available UI languages, in the order of the Localization settings.</summary>
        public IEnumerable<Locale> Languages => LocalizationSettings.AvailableLocales.Locales;

        /// <summary>Switches the UI language and saves it; <paramref name="onReady"/> runs once the new strings are loaded.</summary>
        public void SetLanguage(string code, Action onReady)
        {
            Settings.language = code;
            ApplyLocale();
            SaveSettings();
            StartCoroutine(AfterLoad(onReady));
        }

        static IEnumerator AfterLoad(Action onReady)
        {
            yield return L.Load();
            onReady?.Invoke();
        }

        /// <summary>
        /// Applies the language the player chose. Without one, the locale picked at startup by the Localization
        /// settings' selectors (-language= argument, then the system language, then English) stays.
        /// </summary>
        void ApplyLocale()
        {
            if (string.IsNullOrEmpty(Settings.language)) return;
            Locale locale = LocalizationSettings.AvailableLocales.Locales.FirstOrDefault(l => l.Identifier.Code == Settings.language);
            if (locale != null) LocalizationSettings.SelectedLocale = locale;
        }

        public void ShowMainMenu()
        {
            // The menu is outside any online game: leave it (a host closes the session for both).
            if (OnlineService.Instance.InSession) _ = OnlineService.Instance.LeaveAsync();
            Show(() => new MainMenuScreen(this));
        }

        /// <summary>
        /// Guest: the host sent the game, on joining or after a reconnect. A fresh game screen replays the host's log;
        /// the old one (if any) only steps aside.
        /// </summary>
        void OnOnlineSetup(OnlineSetup setup)
        {
            if (_root == null) return;
            if (_screen is GameScreen old) old.HandOver();
            StartGame(GameConfig.ForOnline(setup, host: false));
        }

        /// <summary>Host: both players want a rematch; the finished game's screen gives way to the new game.</summary>
        void OnOnlineRematch(OnlineSetup setup)
        {
            if (_root == null) return;
            StartGame(GameConfig.ForOnline(setup, host: true));
        }

        /// <summary>This player's name for the opponent: the nickname from the settings, or the localized default.</summary>
        public string PlayerName => string.IsNullOrWhiteSpace(Settings.nickname) ? L.T("player.default") : Settings.nickname.Trim();

        void OnApplicationQuit()
        {
            if (OnlineService.Instance.InSession) _ = OnlineService.Instance.LeaveAsync();
        }

        public void ShowWelcome() => Show(() => new WelcomeScreen(this));

        public void ShowSettings() => Show(() => new SettingsScreen(this));

        public void StartGame(GameConfig config) => Show(() => new GameScreen(this, config));

        public void ShowHistory() => Show(() => new HistoryScreen(this));

        /// <summary>Opens a saved game read-only in the game screen.</summary>
        public void ReviewGame(PgnGame game) => StartGame(new GameConfig { Review = game });

        void Show(Func<IScreen> create)
        {
            IScreen old = _screen;
            _screen = null;
            old?.Dispose();
            _root.Clear();
            _createScreen = create;
            _screen = create();
            _root.Add(_screen.Root);
        }
    }
}
