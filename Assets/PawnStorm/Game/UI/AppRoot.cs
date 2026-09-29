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
            StartCoroutine(Boot());
        }

        IEnumerator Boot()
        {
            yield return LocalizationSettings.InitializationOperation;
            Settings = SettingsStore.Load(SettingsStore.DefaultPath, CreateDefaultRules());
            ApplyLocale();
            yield return L.Load();
            Sfx.Enabled = Settings.sound;
            VisualElement root = _doc.rootVisualElement;
            if (assets.styles != null && !root.styleSheets.Contains(assets.styles)) root.styleSheets.Add(assets.styles);
            if (assets.font != null) root.style.unityFontDefinition = FontDefinition.FromSDFFont(assets.font);
            root.AddToClassList("app");
            if (Settings.welcomeSeen) ShowMainMenu();
            else ShowWelcome();
        }

        void OnDisable()
        {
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

        /// <summary>Available UI languages as (locale code, native name), in a fixed order.</summary>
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

        void ApplyLocale()
        {
            string code = string.IsNullOrEmpty(Settings.language)
                ? (Application.systemLanguage == SystemLanguage.Russian ? "ru" : "en")
                : Settings.language;
            Locale locale = LocalizationSettings.AvailableLocales.Locales.FirstOrDefault(l => l.Identifier.Code == code)
                             ?? LocalizationSettings.AvailableLocales.Locales.FirstOrDefault();
            if (locale != null) LocalizationSettings.SelectedLocale = locale;
        }

        public void ShowMainMenu() => Show(new MainMenuScreen(this));

        public void ShowWelcome() => Show(new WelcomeScreen(this));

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
