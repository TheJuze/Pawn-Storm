using System;
using System.Threading;
using System.Threading.Tasks;
using PawnStorm.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace PawnStorm.Game
{
    /// <summary>
    /// Main menu: game vs AI, hot-seat game, online game (create / join by code), settings. Each new game first opens
    /// the game options window: rules (Chanchess or classic chess), time control, colour and AI level where the mode has
    /// them, risky captures (Chanchess only).
    /// Layout: UI/MainMenu.uxml; the time-control chips come from <see cref="TimeControl.Presets"/>.
    /// </summary>
    public sealed class MainMenuScreen : IScreen
    {
        readonly AppRoot _app;
        readonly Dialogs _dialogs;
        readonly CancellationTokenSource _life = new CancellationTokenSource();
        readonly GameInput _input = GameInput.Create();
        readonly ToggleButtonGroup _timeChips;
        readonly VisualElement _setup, _colorSection, _levelSection, _riskySection;
        readonly Label _riskyInfo;
        readonly VisualElement _custom;
        // Chip groups over TimeControl.CustomBaseSeconds / CustomIncrements, and the chosen indices.
        readonly ToggleButtonGroup _customBase, _customIncrement;
        int _baseIndex, _incrementIndex;
        int _selected = 3; // 10+0
        /// <summary>The time control kept when the custom-time window is cancelled.</summary>
        int _confirmed;
        const int Custom = -1;
        RiskyCapturePolicy _risky;
        /// <summary>Classic chess: every capture succeeds, no duels.</summary>
        bool _classic;

        /// <summary>The risky-capture chips in order, each with its translation key (+ ".desc" for its explanation).</summary>
        static readonly (RiskyCapturePolicy policy, string key)[] RiskyOptions =
        {
            (RiskyCapturePolicy.LoseOnCheck, "risky.lose_on_check"),
            (RiskyCapturePolicy.ForbidCheck, "risky.forbid_check"),
            (RiskyCapturePolicy.WarnMate, "risky.warn_mate"),
            (RiskyCapturePolicy.Allow, "risky.allow"),
        };

        public VisualElement Root { get; }

        public MainMenuScreen(AppRoot app)
        {
            _app = app;
            Root = Ui.Layout(app.Assets.mainMenuScreen);
            // Inside ".app" so the dialogs get the theme variables.
            VisualElement overlay = Ui.El("overlay", Root.Q(className: "app"));
            overlay.pickingMode = PickingMode.Ignore;
            _dialogs = new Dialogs(overlay, app.Assets);

            // The options live in the window a play button opens, not in the card.
            _setup = Ui.Get<VisualElement>(Root, "game-setup");
            _setup.RemoveFromHierarchy();
            _colorSection = Ui.Get<VisualElement>(_setup, "color-section");
            _levelSection = Ui.Get<VisualElement>(_setup, "level-section");
            _riskySection = Ui.Get<VisualElement>(_setup, "risky-section");

            // Rules chips in the layout: Chanchess, classic chess. Risky captures only exist with duels.
            var rulesChips = Ui.Get<ToggleButtonGroup>(_setup, "rules-chips");
            rulesChips.RegisterValueChangedCallback(e =>
            {
                int chip = Ui.SelectedChip(e.newValue);
                if (chip >= 0) SelectClassic(rulesChips, chip == 1);
            });
            SelectClassic(rulesChips, app.Settings.classicChess);

            // Time chips: the presets, then "Custom" as the last chip; Custom opens a window with its fields.
            _timeChips = Ui.Get<ToggleButtonGroup>(_setup, "time-chips");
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
            var colorChips = Ui.Get<ToggleButtonGroup>(_setup, "color-chips");
            Ui.SelectChip(colorChips, Mathf.Clamp(app.Settings.aiColor, 0, 2));
            colorChips.RegisterValueChangedCallback(e =>
            {
                int chip = Ui.SelectedChip(e.newValue);
                if (chip >= 0) _app.Settings.aiColor = chip;
            });
            var levelChips = Ui.Get<ToggleButtonGroup>(_setup, "level-chips");
            int level = 1;
            foreach (VisualElement chip in levelChips.contentContainer.Children())
                if (chip is Button b) b.text = L.T("menu.level", level++);
            Ui.SelectChip(levelChips, Mathf.Clamp(app.Settings.aiLevel, 1, 3) - 1);
            levelChips.RegisterValueChangedCallback(e =>
            {
                int chip = Ui.SelectedChip(e.newValue);
                if (chip >= 0) _app.Settings.aiLevel = chip + 1;
            });

            var riskyChips = Ui.Get<ToggleButtonGroup>(_setup, "risky-chips");
            foreach (var option in RiskyOptions) Ui.Btn(L.T(option.key), null, "chip", riskyChips);
            _riskyInfo = Ui.Get<Label>(_setup, "risky-info");
            int risky = Array.FindIndex(RiskyOptions, o => o.policy == app.Settings.rules.RiskyCapturePolicy);
            SelectRisky(riskyChips, Math.Max(0, risky));
            riskyChips.RegisterValueChangedCallback(e =>
            {
                int chip = Ui.SelectedChip(e.newValue);
                if (chip >= 0) SelectRisky(riskyChips, chip);
            });

            Ui.OnClick(Root, "play-ai", () => OpenSetup(GameMode.VsAI));
            Ui.OnClick(Root, "play-hotseat", () => OpenSetup(GameMode.HotSeat));
            Ui.OnClick(Root, "play-online", OpenOnline);
            OnlineService.Instance.Failed += OnOnlineFailed;
            Ui.OnClick(Root, "history", _app.ShowHistory);
            Ui.OnClick(Root, "how-to-play", _app.ShowWelcome);
            Ui.OnClick(Root, "settings", _app.ShowSettings);
            Button quit = Ui.OnClick(Root, "quit", Quit);
            // In a browser Application.Quit unloads the runtime and leaves a frozen canvas; the tab is closed instead.
            if (quit != null && Application.platform == RuntimePlatform.WebGLPlayer) quit.style.display = DisplayStyle.None;

            int saved = app.Settings.timeControlIndex;
            SelectTime(saved >= 0 && saved < TimeControl.Presets.Length ? saved : Custom);
        }

        void SelectClassic(ToggleButtonGroup chips, bool classic)
        {
            _classic = classic;
            Ui.SelectChip(chips, classic ? 1 : 0);
            _riskySection.style.display = classic ? DisplayStyle.None : DisplayStyle.Flex;
        }

        void SelectRisky(ToggleButtonGroup chips, int index)
        {
            _risky = RiskyOptions[index].policy;
            Ui.SelectChip(chips, index);
            _riskyInfo.text = L.T(RiskyOptions[index].key + ".desc");
        }

        /// <summary>
        /// The game options window for <paramref name="mode"/>: time and risky captures always, colour for a game vs AI
        /// or online, AI level for a game vs AI. Play (Create for online) starts the game; Cancel, Esc or a click
        /// outside keeps the menu.
        /// </summary>
        async void OpenSetup(GameMode mode)
        {
            _colorSection.style.display = mode != GameMode.HotSeat ? DisplayStyle.Flex : DisplayStyle.None;
            _levelSection.style.display = mode == GameMode.VsAI ? DisplayStyle.Flex : DisplayStyle.None;
            string title = L.T(mode switch
            {
                GameMode.VsAI => "menu.play_vs_ai",
                GameMode.HotSeat => "menu.play_hotseat",
                _ => "menu.online_host",
            });
            string play = L.T(mode == GameMode.Online ? "menu.online_host" : "action.play");
            int pick = await _dialogs.Choice(title, null, _setup, _life.Token, play, L.T("action.cancel"));
            if (_life.IsCancellationRequested || pick != 0) return;
            if (mode == GameMode.VsAI) StartVsAi();
            else if (mode == GameMode.HotSeat) StartHotSeat();
            else HostOnline();
        }

        /// <summary>The rules from Settings with the rules and risky-capture options of the window.</summary>
        RuleSet GameRules()
        {
            RuleSet r = _app.CreateRules();
            r.RiskyCapturePolicy = _risky;
            r.DuelsEnabled = !_classic;
            return r;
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
            RememberChoices();
            _app.StartGame(new GameConfig
            {
                Mode = GameMode.HotSeat,
                TimeControl = SelectedTimeControl(),
                Rules = GameRules(),
            });
        }

        void StartVsAi()
        {
            RememberChoices();
            Side human = ChosenColor();
            _app.StartGame(new GameConfig
            {
                Mode = GameMode.VsAI,
                TimeControl = SelectedTimeControl(),
                Rules = GameRules(),
                HumanSide = human,
                AiLevel = Mathf.Clamp(_app.Settings.aiLevel, 1, 3),
            });
        }

        // ---- online ----

        Side ChosenColor()
        {
            int color = Mathf.Clamp(_app.Settings.aiColor, 0, 2);
            return color == 2 ? (UnityEngine.Random.value < 0.5f ? Side.White : Side.Black) : (Side)color;
        }

        void OnOnlineFailed(string key) => _dialogs.Toast(L.T(key), 6f);

        /// <summary>The online window: create a game (then the game options window) or join one by its code.</summary>
        async void OpenOnline()
        {
            VisualElement content = Ui.El("online-choice");
            Button create = Ui.Btn(L.T("menu.online_host"), null, "btn primary menu-btn", content);
            Ui.Lbl(L.T("online.or_join"), "online-or", content);
            VisualElement row = Ui.El("join-row", content);
            var field = new TextField { maxLength = 6 };
            field.AddToClassList("join-code");
            field.textEdition.placeholder = L.T("online.code_placeholder");
            row.Add(field);
            Button join = Ui.Btn(L.T("menu.online_join"), null, "btn primary join-btn", row);

            string action = null;
            var close = CancellationTokenSource.CreateLinkedTokenSource(_life.Token);
            void Pick(string what)
            {
                action = what;
                close.Cancel();
            }
            void TryJoin()
            {
                if (field.value.Trim().Length < 6) _dialogs.Toast(L.T("online.code_too_short"));
                else Pick("join");
            }
            create.clicked += () => Pick("host");
            join.clicked += TryJoin;
            field.RegisterValueChangedCallback(e => field.SetValueWithoutNotify(e.newValue.ToUpperInvariant()));
            field.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) TryJoin();
            });

            await _dialogs.Choice(L.T("online.host_title"), L.T("online.choice_text"), content, close.Token, L.T("action.cancel"));
            close.Dispose();
            if (_life.IsCancellationRequested) return;
            if (action == "host") OpenSetup(GameMode.Online);
            else if (action == "join") JoinOnline(field.value.Trim().ToUpperInvariant());
        }

        /// <summary>
        /// Opens an online game with the chosen time control and colour and shows its code (Copy / Share) until a guest
        /// joins: then the game starts. Cancel (or Esc) closes the game again.
        /// </summary>
        async void HostOnline()
        {
            RememberChoices();
            OnlineService net = OnlineService.Instance;
            net.LocalName = _app.PlayerName;
            TimeControl tc = SelectedTimeControl();
            Side mine = ChosenColor();
            var setup = new OnlineSetup
            {
                rules = GameRules(),
                initialSeconds = tc.InitialSeconds,
                incrementSeconds = tc.IncrementSeconds,
                hostSide = (int)mine,
            };

            VisualElement content = Ui.El("online-wait");
            var codeField = new TextField { isReadOnly = true };
            codeField.AddToClassList("online-code");
            content.Add(codeField);
            VisualElement buttons = Ui.El("online-code-buttons", content);
            Button copy = Ui.Btn(L.T("online.copy"), null, "btn", buttons);
            Button share = WebShare.CanShare ? Ui.Btn(L.T("online.share"), null, "btn", buttons) : null;
            Label status = Ui.Lbl(L.T("online.creating"), "online-status", content);
            string code = null;
            WebShare.Bind(copy, () => code ?? "", false, ShareDone);
            if (share != null) WebShare.Bind(share, () => ShareText(code), true, ShareDone);
            copy.SetEnabled(false);
            share?.SetEnabled(false);

            bool started = false;
            var waiting = CancellationTokenSource.CreateLinkedTokenSource(_life.Token);
            net.GuestArrived = guestName =>
            {
                string guest = guestName ?? L.T("player.opponent");
                setup.whiteName = mine == Side.White ? _app.PlayerName : guest;
                setup.blackName = mine == Side.Black ? _app.PlayerName : guest;
                started = true;
                waiting.Cancel();
                _app.StartGame(GameConfig.ForOnline(setup, host: true));
                return setup;
            };
            Task<int> dialog = _dialogs.Choice(L.T("online.host_title"), L.T("online.host_text", tc.IsUnlimited ? L.T("menu.no_clock") : tc.Name),
                content, waiting.Token, L.T("action.cancel"));
            // Cancel may come while the session is still being created: then it is closed at once (a late one too).
            Task<string> creating = net.HostAsync();
            if (await Task.WhenAny(dialog, creating) == creating)
            {
                if (creating.IsFaulted)
                {
                    Exception e = creating.Exception.GetBaseException();
                    Debug.LogException(e);
                    status.text = L.T("online.failed", e.Message);
                }
                else if (creating.Result != null)
                {
                    code = creating.Result;
                    codeField.value = code;
                    status.text = L.T("online.waiting_guest");
                    copy.SetEnabled(true);
                    share?.SetEnabled(true);
                }
                await dialog;
            }
            else _ = creating.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            if (!started)
            {
                net.GuestArrived = null;
                _ = net.LeaveAsync();
            }
            waiting.Dispose();
        }

        void ShareDone(WebShare.Result result)
        {
            if (result == WebShare.Result.Copied) _dialogs.Toast(L.T("online.copied"));
            else if (result == WebShare.Result.Failed) _dialogs.Toast(L.T("online.copy_failed"), 5f);
        }

        /// <summary>The invitation: code, plus the game's page when the build knows it.</summary>
        string ShareText(string code)
        {
            string url = _app.Assets.playUrl;
            return string.IsNullOrWhiteSpace(url) ? L.T("online.share_text", code) : L.T("online.share_text_url", code, url.Trim());
        }

        /// <summary>
        /// Joins the game with the typed code. The game screen opens when the host's game arrives (AppRoot); until then a
        /// "Connecting..." window can cancel.
        /// </summary>
        async void JoinOnline(string code)
        {
            OnlineService net = OnlineService.Instance;
            net.LocalName = _app.PlayerName;
            var waiting = CancellationTokenSource.CreateLinkedTokenSource(_life.Token);
            Task<int> dialog = _dialogs.Choice(L.T("online.join_title"), L.T("online.connecting", code), waiting.Token, L.T("action.cancel"));
            Task join = net.JoinAsync(code);
            if (await Task.WhenAny(dialog, join) == join)
            {
                if (join.IsFaulted)
                {
                    waiting.Cancel();
                    Debug.LogWarning($"[Online] join failed: {join.Exception?.GetBaseException()}");
                    _dialogs.Toast(L.T("online.join_failed", code), 6f);
                }
                await dialog; // closes when the game screen replaces the menu, or on Cancel
            }
            else _ = join.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted); // cancelled anyway: just observe it
            // Cancelled by the player (not replaced by the game screen): leave the session.
            if (!_life.IsCancellationRequested && !join.IsFaulted) _ = net.LeaveAsync();
            waiting.Dispose();
        }

        static void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false; // Application.Quit is ignored in the Editor
#else
            Application.Quit();
#endif
        }

        /// <summary>Saves the window's choices (rules, time control, risky captures) for the next game.</summary>
        void RememberChoices()
        {
            _app.Settings.classicChess = _classic;
            _app.Settings.rules.RiskyCapturePolicy = _risky;
            _app.Settings.timeControlIndex = _selected;
            _app.Settings.customSeconds = CustomSeconds;
            _app.Settings.customIncrement = CustomIncrement;
            _app.SaveSettings();
        }

        /// <summary>Esc closes the newest window (as Cancel).</summary>
        public void Tick()
        {
            if (_input != null && _input.Back.WasPressedThisFrame()) _dialogs.CloseTop();
        }

        public void Dispose()
        {
            OnlineService.Instance.Failed -= OnOnlineFailed;
            _life.Cancel();
            _life.Dispose();
        }
    }
}
