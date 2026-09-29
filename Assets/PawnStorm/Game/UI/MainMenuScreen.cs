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
        readonly VisualElement _custom;
        readonly IntegerField _customMinutes, _customIncrement;
        int _selected = 3; // 10+0
        const int Custom = -1;

        public VisualElement Root { get; }

        public MainMenuScreen(AppRoot app)
        {
            _app = app;
            Root = Ui.Layout(app.Assets.mainMenuScreen);

            // Time chips: the presets, then "Custom" as the last chip.
            var timeChips = Ui.Get<ToggleButtonGroup>(Root, "time-chips");
            foreach (TimeControl tc in TimeControl.Presets)
                Ui.Btn(tc.IsUnlimited ? L.T("menu.no_clock") : tc.Name, null, "chip", timeChips);
            Ui.Btn(L.T("menu.custom_time"), null, "chip", timeChips);
            timeChips.RegisterValueChangedCallback(e =>
            {
                int chip = Ui.SelectedChip(e.newValue);
                if (chip >= 0) SelectTime(chip < TimeControl.Presets.Length ? chip : Custom);
            });

            _custom = Ui.Get<VisualElement>(Root, "custom-tc");
            _customMinutes = Ui.Get<IntegerField>(Root, "custom-minutes");
            _customIncrement = Ui.Get<IntegerField>(Root, "custom-increment");
            _customMinutes.value = app.Settings.customMinutes;
            _customIncrement.value = app.Settings.customIncrement;

            // Colour chips in the layout: white, black, random (= UserSettings.aiColor 0, 1, 2).
            var colorChips = Ui.Get<ToggleButtonGroup>(Root, "color-chips");
            Ui.SelectChip(colorChips, Mathf.Clamp(app.Settings.aiColor, 0, 2));
            colorChips.RegisterValueChangedCallback(e =>
            {
                int chip = Ui.SelectedChip(e.newValue);
                if (chip >= 0) _app.Settings.aiColor = chip;
            });
            var levelChips = Ui.Get<ToggleButtonGroup>(Root, "level-chips");
            int level = 1;
            foreach (VisualElement chip in levelChips.contentContainer.Children())
                if (chip is Button b) b.text = L.T("menu.level", level++);
            Ui.SelectChip(levelChips, Mathf.Clamp(app.Settings.aiLevel, 1, 3) - 1);
            levelChips.RegisterValueChangedCallback(e =>
            {
                int chip = Ui.SelectedChip(e.newValue);
                if (chip >= 0) _app.Settings.aiLevel = chip + 1;
            });

            Ui.OnClick(Root, "play-ai", StartVsAi);
            Ui.OnClick(Root, "play-hotseat", StartHotSeat);
            Ui.OnClick(Root, "how-to-play", _app.ShowWelcome);
            Ui.OnClick(Root, "settings", _app.ShowSettings);
            Button quit = Ui.OnClick(Root, "quit", Quit);
            // In a browser Application.Quit unloads the runtime and leaves a frozen canvas; the tab is closed instead.
            if (quit != null && Application.platform == RuntimePlatform.WebGLPlayer) quit.style.display = DisplayStyle.None;

            int saved = app.Settings.timeControlIndex;
            SelectTime(saved >= 0 && saved < TimeControl.Presets.Length ? saved : Custom);
            Ui.SelectChip(timeChips, _selected == Custom ? TimeControl.Presets.Length : _selected);
        }

        void SelectTime(int index)
        {
            _selected = index;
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
