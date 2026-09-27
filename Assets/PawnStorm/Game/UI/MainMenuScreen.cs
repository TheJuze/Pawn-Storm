using PawnStorm.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace PawnStorm.Game
{
    /// <summary>Main menu: hot-seat game with a time control; vs AI and settings arrive in later stages.</summary>
    public sealed class MainMenuScreen : IScreen
    {
        readonly AppRoot _app;
        readonly VisualElement _chips;
        readonly IntegerField _customMinutes, _customIncrement;
        int _selected = 3; // 10+0
        const int Custom = -1;

        public VisualElement Root { get; }

        public MainMenuScreen(AppRoot app)
        {
            _app = app;
            Root = Ui.El("menu-screen");
            VisualElement card = Ui.El("menu-card", Root);
            Ui.Lbl("Pawn Storm", "menu-title", card);
            Ui.Lbl("шахматы, где каждое взятие — дуэль", "menu-subtitle", card);

            Ui.Lbl("Контроль времени", "menu-section", card);
            _chips = Ui.El("chips", card);
            for (int i = 0; i < TimeControl.Presets.Length; i++)
            {
                int index = i;
                TimeControl tc = TimeControl.Presets[i];
                Ui.Btn(tc.IsUnlimited ? "Без часов" : tc.Name, () => Select(index), "chip", _chips);
            }
            Ui.Btn("Своё", () => Select(Custom), "chip", _chips);

            VisualElement custom = Ui.El("custom-tc", card);
            _customMinutes = new IntegerField("Минуты") { value = app.Settings.customMinutes };
            _customIncrement = new IntegerField("Добавка, с") { value = app.Settings.customIncrement };
            custom.Add(_customMinutes);
            custom.Add(_customIncrement);

            Ui.Btn("Вдвоём на одном устройстве", StartHotSeat, "btn primary menu-btn", card);
            Button ai = Ui.Btn("Против ИИ (этап 6)", null, "btn menu-btn", card);
            ai.SetEnabled(false);
            Ui.Btn("Настройки", _app.ShowSettings, "btn menu-btn", card);
            Ui.Btn("Выход", Application.Quit, "btn menu-btn", card);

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
