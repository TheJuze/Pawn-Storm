using PawnStorm.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace PawnStorm.Game
{
    /// <summary>Main menu: time control, game vs AI (colour, level), hot-seat game, settings.</summary>
    public sealed class MainMenuScreen : IScreen
    {
        readonly AppRoot _app;
        readonly VisualElement _chips;
        readonly IntegerField _customMinutes, _customIncrement;
        readonly VisualElement _colorChips, _levelChips;
        int _selected = 3; // 10+0
        const int Custom = -1;

        public VisualElement Root { get; }

        public MainMenuScreen(AppRoot app)
        {
            _app = app;
            Root = Ui.El("menu-screen");
            VisualElement card = Ui.El("menu-card", Root);
            Ui.Lbl("Pawn Storm", "menu-title", card);
            Ui.Lbl(L.T("menu.subtitle"), "menu-subtitle", card);

            Ui.Lbl(L.T("menu.time_control"), "menu-section", card);
            _chips = Ui.El("chips", card);
            for (int i = 0; i < TimeControl.Presets.Length; i++)
            {
                int index = i;
                TimeControl tc = TimeControl.Presets[i];
                Ui.Btn(tc.IsUnlimited ? L.T("menu.no_clock") : tc.Name, () => Select(index), "chip", _chips);
            }
            Ui.Btn(L.T("menu.custom_time"), () => Select(Custom), "chip", _chips);

            VisualElement custom = Ui.El("custom-tc", card);
            _customMinutes = new IntegerField(L.T("menu.minutes")) { value = app.Settings.customMinutes };
            _customIncrement = new IntegerField(L.T("menu.increment")) { value = app.Settings.customIncrement };
            custom.Add(_customMinutes);
            custom.Add(_customIncrement);

            Ui.Lbl(L.T("menu.vs_ai_section"), "menu-section", card);
            VisualElement aiRow = Ui.El("chips", card);
            _colorChips = Ui.El("chips", aiRow);
            string[] colors = { L.T("side.white"), L.T("side.black"), L.T("menu.random_color") };
            for (int i = 0; i < colors.Length; i++)
            {
                int index = i;
                Ui.Btn(colors[i], () => { _app.Settings.aiColor = index; Mark(_colorChips, index); }, "chip", _colorChips);
            }
            _levelChips = Ui.El("chips", aiRow);
            for (int level = 1; level <= 3; level++)
            {
                int l = level;
                Ui.Btn(L.T("menu.level", l), () => { _app.Settings.aiLevel = l; Mark(_levelChips, l - 1); }, "chip", _levelChips);
            }
            Mark(_colorChips, Mathf.Clamp(app.Settings.aiColor, 0, 2));
            Mark(_levelChips, Mathf.Clamp(app.Settings.aiLevel, 1, 3) - 1);

            Ui.Btn(L.T("menu.play_vs_ai"), StartVsAi, "btn primary menu-btn", card);
            Ui.Btn(L.T("menu.play_hotseat"), StartHotSeat, "btn primary menu-btn", card);
            Ui.Btn(L.T("menu.settings"), _app.ShowSettings, "btn menu-btn", card);
            Ui.Btn(L.T("menu.quit"), Application.Quit, "btn menu-btn", card);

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
            _customMinutes.parent.style.display = index == Custom ? DisplayStyle.Flex : DisplayStyle.None;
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
