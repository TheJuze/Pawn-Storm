using System.Threading;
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
        readonly Dialogs _dialogs;
        readonly CancellationTokenSource _life = new CancellationTokenSource();
        readonly GameInput _input = GameInput.Create();
        readonly ToggleButtonGroup _timeChips;
        readonly VisualElement _custom;
        // Chip groups over TimeControl.CustomBaseSeconds / CustomIncrements, and the chosen indices.
        readonly ToggleButtonGroup _customBase, _customIncrement;
        int _baseIndex, _incrementIndex;
        int _selected = 3; // 10+0
        /// <summary>The time control kept when the custom-time window is cancelled.</summary>
        int _confirmed;
        const int Custom = -1;

        public VisualElement Root { get; }

        public MainMenuScreen(AppRoot app)
        {
            _app = app;
            Root = Ui.Layout(app.Assets.mainMenuScreen);
            // Inside ".app" so the dialogs get the theme variables.
            VisualElement overlay = Ui.El("overlay", Root.Q(className: "app"));
            overlay.pickingMode = PickingMode.Ignore;
            _dialogs = new Dialogs(overlay, app.Assets);

            // Time chips: the presets, then "Custom" as the last chip; Custom opens a window with its fields.
            _timeChips = Ui.Get<ToggleButtonGroup>(Root, "time-chips");
            foreach (TimeControl tc in TimeControl.Presets)
                Ui.Btn(tc.IsUnlimited ? L.T("menu.no_clock") : tc.Name, null, "chip", _timeChips);
            Ui.Btn(L.T("menu.custom_time"), EditCustomTime, "chip", _timeChips);
            _timeChips.RegisterValueChangedCallback(e =>
            {
                int chip = Ui.SelectedChip(e.newValue);
                if (chip >= 0 && chip < TimeControl.Presets.Length) _selected = _confirmed = chip;
            });

            // The fields live in the window, not in the card, so the card never changes height.
            _custom = Ui.Get<VisualElement>(Root, "custom-tc");
            _custom.RemoveFromHierarchy();
            _customBase = Ui.Get<ToggleButtonGroup>(_custom, "custom-minutes");
            _customIncrement = Ui.Get<ToggleButtonGroup>(_custom, "custom-increment");
            _baseIndex = StepChips(_customBase, TimeControl.CustomBaseSeconds, s => (s / 60).ToString(), app.Settings.customSeconds, i => _baseIndex = i);
            _incrementIndex = StepChips(_customIncrement, TimeControl.CustomIncrements, s => s.ToString(), app.Settings.customIncrement, i => _incrementIndex = i);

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
            Ui.OnClick(Root, "history", _app.ShowHistory);
            Ui.OnClick(Root, "how-to-play", _app.ShowWelcome);
            Ui.OnClick(Root, "settings", _app.ShowSettings);
            Button quit = Ui.OnClick(Root, "quit", Quit);
            // In a browser Application.Quit unloads the runtime and leaves a frozen canvas; the tab is closed instead.
            if (quit != null && Application.platform == RuntimePlatform.WebGLPlayer) quit.style.display = DisplayStyle.None;

            int saved = app.Settings.timeControlIndex;
            SelectTime(saved >= 0 && saved < TimeControl.Presets.Length ? saved : Custom);
        }

        void SelectTime(int index)
        {
            _selected = _confirmed = index;
            Ui.SelectChip(_timeChips, index == Custom ? TimeControl.Presets.Length : index);
        }

        /// <summary>One chip per step, the saved value (or the nearest step) selected; returns the selected index.</summary>
        static int StepChips(ToggleButtonGroup group, int[] steps, System.Func<int, string> text, int saved, System.Action<int> picked)
        {
            foreach (int s in steps) Ui.Btn(text(s), null, "chip", group);
            int index = TimeControl.NearestStep(steps, saved);
            Ui.SelectChip(group, index);
            group.RegisterValueChangedCallback(e =>
            {
                int chip = Ui.SelectedChip(e.newValue);
                if (chip >= 0) picked(chip);
            });
            return index;
        }

        int CustomSeconds => TimeControl.CustomBaseSeconds[_baseIndex];
        int CustomIncrement => TimeControl.CustomIncrements[_incrementIndex];

        /// <summary>Custom chip clicked: minutes and increment in a window; Cancel (or Esc) goes back to the previous choice.</summary>
        async void EditCustomTime()
        {
            int baseIndex = _baseIndex, incrementIndex = _incrementIndex;
            int pick = await _dialogs.Choice(L.T("menu.custom_time.title"), null, _custom, _life.Token, L.T("action.done"), L.T("action.cancel"));
            if (_life.IsCancellationRequested) return;
            if (pick == 0)
            {
                SelectTime(Custom);
                return;
            }
            _baseIndex = baseIndex;
            _incrementIndex = incrementIndex;
            Ui.SelectChip(_customBase, baseIndex);
            Ui.SelectChip(_customIncrement, incrementIndex);
            SelectTime(_confirmed);
        }

        TimeControl SelectedTimeControl()
        {
            return _selected != Custom ? TimeControl.Presets[_selected] : new TimeControl(CustomSeconds, CustomIncrement);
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
            _app.Settings.customSeconds = CustomSeconds;
            _app.Settings.customIncrement = CustomIncrement;
            _app.SaveSettings();
        }

        /// <summary>Esc closes the custom-time window (as Cancel).</summary>
        public void Tick()
        {
            if (_input != null && _input.Back.WasPressedThisFrame()) _dialogs.CloseTop();
        }

        public void Dispose()
        {
            _life.Cancel();
            _life.Dispose();
        }
    }
}
