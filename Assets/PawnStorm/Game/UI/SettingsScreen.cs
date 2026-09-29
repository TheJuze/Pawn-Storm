using System;
using System.Collections.Generic;
using System.Linq;
using PawnStorm.Core;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using UnityEngine.UIElements;

namespace PawnStorm.Game
{
    /// <summary>
    /// Language, rule presets and the release-facing options; every other RuleSet parameter appears only in
    /// developer mode. Saved to JSON on "Save".
    /// Layout: UI/Settings.uxml; language/preset chips and the developer-mode rows are generated here.
    /// </summary>
    public sealed class SettingsScreen : IScreen
    {
        readonly AppRoot _app;
        VisualElement _devForm;
        Label _note, _presetInfo;
        ToggleButtonGroup _presetChips;
        RuleSet _rules;
        bool _devMode;
        string _nickname, _nickname2;

        public VisualElement Root { get; }

        public SettingsScreen(AppRoot app)
        {
            _app = app;
            _rules = app.Settings.rules.Clone();
            _devMode = app.Settings.devMode;
            _nickname = app.Settings.nickname;
            _nickname2 = app.Settings.nickname2;
            Root = new VisualElement();
            Root.style.flexGrow = 1;
            Rebuild();
        }

        /// <summary>Re-creates the layout for the current locale and mode, keeping the in-progress <see cref="_rules"/> draft.</summary>
        void Rebuild()
        {
            Root.Clear();
            VisualElement layout = Ui.Layout(_app.Assets.settingsScreen, Root);

            var lang = Ui.Get<ToggleButtonGroup>(layout, "language-chips");
            List<Locale> locales = _app.Languages.ToList();
            foreach (Locale l in locales)
                Ui.Btn(l.Identifier.CultureInfo?.NativeName ?? l.Identifier.Code, null, "chip", lang);
            Ui.SelectChip(lang, locales.IndexOf(LocalizationSettings.SelectedLocale));
            lang.RegisterValueChangedCallback(e =>
            {
                int chip = Ui.SelectedChip(e.newValue);
                if (chip >= 0) _app.SetLanguage(locales[chip].Identifier.Code, Rebuild);
            });

            _presetChips = Ui.Get<ToggleButtonGroup>(layout, "preset-chips");
            foreach (string id in RulePresets.Names)
                Ui.Btn(L.T(RulePresets.NameKey(id)), null, "chip", _presetChips);
            _presetChips.RegisterValueChangedCallback(e =>
            {
                int chip = Ui.SelectedChip(e.newValue);
                // Clicking the matched preset again unselects it; the match is re-marked instead.
                if (chip < 0) { RefreshPresets(); return; }
                string presetId = RulePresets.Names[chip];
                ApplyPreset(RulePresets.ByName(presetId), L.T(RulePresets.NameKey(presetId)));
            });
            Ui.OnClick(layout, "reset-default", () =>
            {
                // Unlike a preset, a reset restores the player options (mini-game, animations…) too.
                _rules = _app.CreateDefaultRules();
                Rebuild();
                _note.text = L.T("settings.preset_applied", L.T("settings.reset_default"));
            });
            _presetInfo = Ui.Get<Label>(layout, "preset-info");

            NameField(layout, "nickname", _nickname, "player.default", v => _nickname = v);
            NameField(layout, "nickname2", _nickname2, "player.default2", v => _nickname2 = v);
            SecondsSlider(layout, "duel-animation", () => _rules.DuelAnimationSeconds, v => _rules.DuelAnimationSeconds = v);
            Toggle autoStart = Ui.Get<Toggle>(layout, "duel-auto-start");
            autoStart.SetValueWithoutNotify(_rules.DuelAutoStart);
            autoStart.RegisterValueChangedCallback(e => _rules.DuelAutoStart = e.newValue);
            SecondsSlider(layout, "duel-auto-start-pause", () => _rules.DuelAutoStartPause, v => _rules.DuelAutoStartPause = v);
            Toggle dev = Ui.Get<Toggle>(layout, "dev-mode");
            dev.SetValueWithoutNotify(_devMode);
            dev.RegisterValueChangedCallback(e => { _devMode = e.newValue; Rebuild(); });
            _devForm = Ui.Get<VisualElement>(layout, "dev-form");

            _note = Ui.Get<Label>(layout, "note");
            _note.text = "";
            Ui.Get<Label>(layout, "version").text = BuildInfo.Text;
            Ui.OnClick(layout, "save", Save);
            Ui.OnClick(layout, "cancel", _app.ShowMainMenu);

            BuildForm();
        }

        /// <summary>A nickname field; empty shows the default name (<paramref name="defaultKey"/>) as a placeholder.</summary>
        static void NameField(VisualElement layout, string name, string value, string defaultKey, Action<string> set)
        {
            TextField field = Ui.Get<TextField>(layout, name);
            field.SetValueWithoutNotify(value ?? "");
            field.textEdition.placeholder = L.T(defaultKey);
            field.RegisterValueChangedCallback(e => set(e.newValue));
        }

        /// <summary>A 0…2 s slider with its input field; values snap to 0.05 s.</summary>
        static void SecondsSlider(VisualElement layout, string name, Func<float> get, Action<float> set)
        {
            Slider slider = Ui.Get<Slider>(layout, name);
            slider.SetValueWithoutNotify(get());
            slider.RegisterValueChangedCallback(e =>
            {
                float v = Mathf.Clamp(Mathf.Round(e.newValue * 20f) / 20f, slider.lowValue, slider.highValue);
                set(v);
                if (!Mathf.Approximately(v, e.newValue)) slider.SetValueWithoutNotify(v);
            });
        }

        void ApplyPreset(RuleSet preset, string name)
        {
            // A preset sets the duel rules; the mini-game and the player's options stay as they are.
            preset.MiniGameMode = _rules.MiniGameMode;
            preset.MiniGameId = _rules.MiniGameId;
            preset.DuelAnimationSeconds = _rules.DuelAnimationSeconds;
            preset.DuelAutoStart = _rules.DuelAutoStart;
            preset.DuelAutoStartPause = _rules.DuelAutoStartPause;
            preset.HideSeekAutoPlaceForHuman = _rules.HideSeekAutoPlaceForHuman;
            _rules = preset;
            BuildForm();
            _note.text = L.T("settings.preset_applied", name);
        }

        void Save()
        {
            _app.Settings.rules = _rules.Clone().Sanitize();
            _app.Settings.devMode = _devMode;
            _app.Settings.nickname = (_nickname ?? "").Trim();
            _app.Settings.nickname2 = (_nickname2 ?? "").Trim();
            _app.SaveSettings();
            _app.ShowMainMenu();
        }

        /// <summary>
        /// Marks the preset the draft rules match (none after a manual tweak) and describes it. Player options —
        /// mini-game, animations, hide-and-seek placement — are not part of a preset's identity.
        /// </summary>
        void RefreshPresets()
        {
            string current = RulesKey(_rules);
            string match = RulePresets.Names.FirstOrDefault(id => RulesKey(RulePresets.ByName(id)) == current);
            Ui.SelectChip(_presetChips, match != null ? Array.IndexOf(RulePresets.Names, match) : -1);
            _presetInfo.text = match != null ? L.T(RulePresets.NameKey(match) + ".desc") : L.T("settings.preset_custom");
        }

        static string RulesKey(RuleSet rules)
        {
            RuleSet r = rules.Clone();
            r.MiniGameMode = MiniGameMode.Specific;
            r.MiniGameId = "";
            r.DuelAnimationSeconds = RuleSet.DefaultDuelAnimation;
            r.DuelAutoStart = false;
            r.DuelAutoStartPause = 0f;
            r.HideSeekAutoPlaceForHuman = false;
            return JsonUtility.ToJson(r);
        }

        void BuildForm()
        {
            _devForm.Clear();
            RuleSet r = _rules;
            RefreshPresets();
            if (!_devMode) return;

            Section(L.T("settings.section.power"));
            FloatRow(L.T("settings.power.pawn"), () => r.PawnPower, v => r.PawnPower = v);
            FloatRow(L.T("settings.power.knight"), () => r.KnightPower, v => r.KnightPower = v);
            FloatRow(L.T("settings.power.bishop"), () => r.BishopPower, v => r.BishopPower = v);
            FloatRow(L.T("settings.power.rook"), () => r.RookPower, v => r.RookPower = v);
            FloatRow(L.T("settings.power.queen"), () => r.QueenPower, v => r.QueenPower = v);
            FloatRow(L.T("settings.power.king"), () => r.KingAttackPower, v => r.KingAttackPower = v);

            Section(L.T("settings.section.odds"));
            FloatRow(L.T("settings.underdog_k"), () => r.UnderdogK, v => r.UnderdogK = v);
            FloatRow(L.T("settings.defender_underdog_k"), () => r.DefenderUnderdogK, v => r.DefenderUnderdogK = v);
            EnumRow(L.T("settings.support_mode"), () => r.SupportMode, v => r.SupportMode = v,
                (SupportMode.Flat, L.T("settings.support_mode.flat")), (SupportMode.Proportional, L.T("settings.support_mode.proportional")));
            FloatRow(L.T("settings.support_per_piece"), () => r.DefenderSupportPerPiece, v => r.DefenderSupportPerPiece = v);
            FloatRow(L.T("settings.support_cap"), () => r.DefenderSupportCap, v => r.DefenderSupportCap = v);
            FloatRow(L.T("settings.pressure_per_piece"), () => r.PressurePerPiece, v => r.PressurePerPiece = v);
            FloatRow(L.T("settings.pressure_cap"), () => r.PressureCap, v => r.PressureCap = v);
            FloatRow(L.T("settings.support_factor"), () => r.SupportFactor, v => r.SupportFactor = v);
            BoolRow(L.T("settings.ignore_pins"), () => r.IgnorePinsForSupport, v => r.IgnorePinsForSupport = v);
            FloatRow(L.T("settings.min_chance"), () => r.MinChance, v => r.MinChance = v);

            Section(L.T("settings.section.outcomes"));
            EnumRow(L.T("settings.failed_outcome"), () => r.FailedAttackOutcome, v => r.FailedAttackOutcome = v,
                (FailedAttackOutcome.WinnerTakesSquare, L.T("settings.failed_outcome.winner_takes_square")),
                (FailedAttackOutcome.Bounce, L.T("settings.failed_outcome.bounce")),
                (FailedAttackOutcome.AttackerDies, L.T("settings.failed_outcome.attacker_dies")),
                (FailedAttackOutcome.Wounded, L.T("settings.failed_outcome.wounded")));
            EnumRow(L.T("settings.risky_policy"), () => r.RiskyCapturePolicy, v => r.RiskyCapturePolicy = v,
                (RiskyCapturePolicy.WarnMate, L.T("settings.risky_policy.warn_mate")),
                (RiskyCapturePolicy.ForbidCheck, L.T("settings.risky_policy.forbid_check")),
                (RiskyCapturePolicy.Allow, L.T("settings.risky_policy.allow")));
            EnumRow(L.T("settings.check_escape"), () => r.CheckEscapeRule, v => r.CheckEscapeRule = v,
                (CheckEscapeRule.AutoSuccess, L.T("settings.check_escape.auto_success")), (CheckEscapeRule.MustMoveAgain, L.T("settings.check_escape.must_move_again")));

            Section(L.T("settings.section.minigames"));
            EnumRow(L.T("settings.minigame_mode"), () => r.MiniGameMode, v => r.MiniGameMode = v,
                (MiniGameMode.Specific, L.T("settings.minigame_mode.specific")), (MiniGameMode.RandomEachDuel, L.T("settings.minigame_mode.random")));
            List<IDuelResolver> games = _app.Resolvers();
            ChoiceRow(L.T("settings.chosen_minigame"), games.Select(g => L.T(g.NameKey)).ToList(),
                () => Math.Max(0, games.FindIndex(g => g.Id == r.MiniGameId)),
                i => r.MiniGameId = games[i].Id);
            BoolRow(L.T("settings.hideseek_auto_place"), () => r.HideSeekAutoPlaceForHuman, v => r.HideSeekAutoPlaceForHuman = v);

            Section(L.T("settings.section.clock"));
            EnumRow(L.T("settings.clock_during_duel"), () => r.ClockDuringDuel, v => r.ClockDuringDuel = v,
                (ClockDuringDuel.Paused, L.T("settings.clock_during_duel.paused")), (ClockDuringDuel.ActorPays, L.T("settings.clock_during_duel.actor_pays")));
            EnumRow(L.T("settings.takeback_policy"), () => r.TakebackDuelPolicy, v => r.TakebackDuelPolicy = v,
                (TakebackDuelPolicy.ReplayRecorded, L.T("settings.takeback_policy.replay")),
                (TakebackDuelPolicy.ForbidAfterDuel, L.T("settings.takeback_policy.forbid")),
                (TakebackDuelPolicy.Reroll, L.T("settings.takeback_policy.reroll")));
            IntRow(L.T("settings.takeback_limit"), () => r.TakebackLimitVsAI, v => r.TakebackLimitVsAI = v);
            BoolRow(L.T("settings.material_wounds"), () => r.MaterialCountsWounds, v => r.MaterialCountsWounds = v);
        }

        // ---- row builders ----

        void Section(string title) => Ui.Lbl(title, "settings-section", _devForm);

        VisualElement Row(string label)
        {
            VisualElement row = Ui.El("settings-row", _devForm);
            Ui.Lbl(label, "settings-label", row);
            return row;
        }

        void FloatRow(string label, Func<float> get, Action<float> set)
        {
            var field = new FloatField { value = get() };
            field.AddToClassList("settings-field");
            field.RegisterValueChangedCallback(e => { set(e.newValue); RefreshPresets(); });
            Row(label).Add(field);
        }

        void IntRow(string label, Func<int> get, Action<int> set)
        {
            var field = new IntegerField { value = get() };
            field.AddToClassList("settings-field");
            field.RegisterValueChangedCallback(e => { set(e.newValue); RefreshPresets(); });
            Row(label).Add(field);
        }

        void BoolRow(string label, Func<bool> get, Action<bool> set)
        {
            var toggle = new Toggle { value = get() };
            toggle.AddToClassList("settings-toggle");
            toggle.RegisterValueChangedCallback(e => { set(e.newValue); RefreshPresets(); });
            Row(label).Add(toggle);
        }

        void EnumRow<T>(string label, Func<T> get, Action<T> set, params (T value, string text)[] options) where T : struct, Enum
        {
            List<string> texts = options.Select(o => o.text).ToList();
            int index = Math.Max(0, Array.FindIndex(options, o => o.value.Equals(get())));
            ChoiceRow(label, texts, () => index, i => set(options[i].value));
        }

        void ChoiceRow(string label, List<string> texts, Func<int> get, Action<int> set)
        {
            var dd = new DropdownField(texts, get());
            dd.AddToClassList("settings-field");
            dd.RegisterValueChangedCallback(_ => { set(dd.index); RefreshPresets(); });
            Row(label).Add(dd);
        }

        public void Tick() { }
        public void Dispose() { }
    }
}
