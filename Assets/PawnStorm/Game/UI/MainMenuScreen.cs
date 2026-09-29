using PawnStorm.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace PawnStorm.Game
{
    /// <summary>
    /// Main menu: time control, game vs AI (colour, level), hot-seat game, settings.
    /// Layout: UI/MainMenu.uxml; the time-control chips come from <see cref="TimeControl.Presets"/>.
    /// </summary>
    public sealed class MainMenuScreen : IScreen
    {
        readonly AppRoot _app;
        readonly VisualElement _chips, _custom;
        readonly IntegerField _customMinutes, _customIncrement;
        readonly VisualElement _colorChips, _levelChips;
        int _selected = 3; // 10+0
        const int Custom = -1;

        public VisualElement Root { get; }

        public MainMenuScreen(AppRoot app)
        {
            _app = app;
            Root = Ui.Layout(app.Assets.mainMenuScreen);

            _chips = Ui.Get<VisualElement>(Root, "time-chips");
            for (int i = 0; i < TimeControl.Presets.Length; i++)
            {
                int index = i;
                TimeControl tc = TimeControl.Presets[i];
                Ui.Btn(tc.IsUnlimited ? L.T("menu.no_clock") : tc.Name, () => Select(index), "chip", _chips);
            }
            Ui.Btn(L.T("menu.custom_time"), () => Select(Custom), "chip", _chips);

            _custom = Ui.Get<VisualElement>(Root, "custom-tc");
            _customMinutes = Ui.Get<IntegerField>(Root, "custom-minutes");
            _customIncrement = Ui.Get<IntegerField>(Root, "custom-increment");
            _customMinutes.value = app.Settings.customMinutes;
            _customIncrement.value = app.Settings.customIncrement;

            _colorChips = Ui.Get<VisualElement>(Root, "color-chips");
            int colorIndex = 0;
            foreach (Button b in _colorChips.Query<Button>().ToList())
            {
                int index = colorIndex++;
                b.clicked += () => { _app.Settings.aiColor = index; Mark(_colorChips, index); };
            }
            _levelChips = Ui.Get<VisualElement>(Root, "level-chips");
            int level = 1;
            foreach (Button b in _levelChips.Query<Button>().ToList())
            {
                int l = level++;
                b.text = L.T("menu.level", l);
                b.clicked += () => { _app.Settings.aiLevel = l; Mark(_levelChips, l - 1); };
            }
            Mark(_colorChips, Mathf.Clamp(app.Settings.aiColor, 0, 2));
            Mark(_levelChips, Mathf.Clamp(app.Settings.aiLevel, 1, 3) - 1);

            Ui.OnClick(Root, "play-ai", StartVsAi);
            Ui.OnClick(Root, "play-hotseat", StartHotSeat);
            Ui.OnClick(Root, "how-to-play", _app.ShowWelcome);
            Ui.OnClick(Root, "settings", _app.ShowSettings);
            Button quit = Ui.OnClick(Root, "quit", Quit);
            // In a browser Application.Quit unloads the runtime and leaves a frozen canvas; the tab is closed instead.
            if (quit != null && Application.platform == RuntimePlatform.WebGLPlayer) quit.style.display = DisplayStyle.None;

            int saved = app.Settings.timeControlIndex;
            Select(saved >= 0 && saved < TimeControl.Presets.Length ? saved : Custom);
        }

        void Select(int index)
        {
            _selected = index;
            int i = 0;
            foreach (VisualElement chip in _chips.Children())
            {
                int chipIndex = i < TimeControl.Presets.Length ? i : Custom;
                chip.EnableInClassList("selected", chipIndex == index);
                i++;
            }
            _custom.style.display = index == Custom ? DisplayStyle.Flex : DisplayStyle.None;
        }

        TimeControl SelectedTimeControl()
        {
            if (_selected != Custom) return TimeControl.Presets[_selected];
            int minutes = Mathf.Clamp(_customMinutes.value, 1, 180);
            int inc = Mathf.Clamp(_customIncrement.value, 0, 180);
            return TimeControl.Minutes(minutes, inc);
        }

        void StartHotSeat()
        {
            RememberTimeControl();
            _app.StartGame(new GameConfig
            {
                Mode = GameMode.HotSeat,
                TimeControl = SelectedTimeControl(),
                Rules = _app.CreateRules(),
            });
        }

        void StartVsAi()
        {
            RememberTimeControl();
            int color = Mathf.Clamp(_app.Settings.aiColor, 0, 2);
            Side human = color == 2 ? (Random.value < 0.5f ? Side.White : Side.Black) : (Side)color;
            _app.StartGame(new GameConfig
            {
                Mode = GameMode.VsAI,
                TimeControl = SelectedTimeControl(),
                Rules = _app.CreateRules(),
                HumanSide = human,
                AiLevel = Mathf.Clamp(_app.Settings.aiLevel, 1, 3),
            });
        }

        static void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false; // Application.Quit is ignored in the Editor
#else
            Application.Quit();
#endif
        }

        static void Mark(VisualElement chips, int index)
        {
            int i = 0;
            foreach (VisualElement chip in chips.Children()) chip.EnableInClassList("selected", i++ == index);
        }

        void RememberTimeControl()
        {
            _app.Settings.timeControlIndex = _selected;
            _app.Settings.customMinutes = _customMinutes.value;
            _app.Settings.customIncrement = _customIncrement.value;
            _app.SaveSettings();
        }

        public void Tick() { }
        public void Dispose() { }
    }
}
