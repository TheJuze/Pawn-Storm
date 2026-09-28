using System;
using System.Collections.Generic;
using System.Linq;
using PawnStorm.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace PawnStorm.Game
{
    /// <summary>All RuleSet parameters, presets, reset to defaults; saved to JSON on "Save".</summary>
    public sealed class SettingsScreen : IScreen
    {
        readonly AppRoot _app;
        ScrollView _form;
        Label _note;
        RuleSet _rules;

        public VisualElement Root { get; }

        public SettingsScreen(AppRoot app)
        {
            _app = app;
            _rules = app.Settings.rules.Clone();
            Root = Ui.El("settings-screen");
            Rebuild();
        }

        /// <summary>Rebuilds every label from the current locale, keeping the in-progress <see cref="_rules"/> draft.</summary>
        void Rebuild()
        {
            Root.Clear();
            VisualElement card = Ui.El("settings-card", Root);
            Ui.Lbl(L.T("settings.title"), "menu-title settings-title", card);

            VisualElement lang = Ui.El("chips", card);
            Ui.Lbl(L.T("settings.language"), "settings-inline-label", lang);
            foreach (var locale in _app.Languages)
            {
                var l = locale;
                Ui.Btn(l.Identifier.CultureInfo?.NativeName ?? l.Identifier.Code, () => { _app.SetLanguage(l.Identifier.Code); Rebuild(); }, "chip", lang);
            }

            VisualElement presets = Ui.El("chips", card);
            Ui.Lbl(L.T("settings.presets"), "settings-inline-label", presets);
            foreach (string id in RulePresets.Names)
            {
                string presetId = id;
                Ui.Btn(L.T(RulePresets.NameKey(presetId)), () => ApplyPreset(RulePresets.ByName(presetId), L.T(RulePresets.NameKey(presetId))), "chip", presets);
            }
            Ui.Btn(L.T("settings.reset_default"), () => ApplyPreset(_app.CreateDefaultRules(), L.T("settings.reset_default")), "chip", presets);

            _form = new ScrollView(ScrollViewMode.Vertical);
            _form.AddToClassList("settings-form");
            card.Add(_form);

            _note = Ui.Lbl("", "settings-note", card);
            VisualElement buttons = Ui.El("settings-buttons", card);
            Ui.Btn(L.T("settings.save"), Save, "btn primary", buttons);
            Ui.Btn(L.T("settings.cancel"), _app.ShowMainMenu, "btn", buttons);

            BuildForm();
        }

        void ApplyPreset(RuleSet preset, string name)
        {
            _rules = preset;
            BuildForm();
            _note.text = L.T("settings.preset_applied", name);
        }

        void Save()
        {
            _app.Settings.rules = _rules.Clone().Sanitize();
            _app.SaveSettings();
            _app.ShowMainMenu();
        }

        void BuildForm()
        {
            _form.Clear();
            RuleSet r = _rules;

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
            BoolRow(L.T("settings.fast_animations"), () => r.AnimationsFast, v => r.AnimationsFast = v);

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

        void Section(string title) => Ui.Lbl(title, "settings-section", _form);

        VisualElement Row(string label)
        {
            VisualElement row = Ui.El("settings-row", _form);
            Ui.Lbl(label, "settings-label", row);
            return row;
        }

        void FloatRow(string label, Func<float> get, Action<float> set)
        {
            var field = new FloatField { value = get() };
            field.AddToClassList("settings-field");
            field.RegisterValueChangedCallback(e => set(e.newValue));
            Row(label).Add(field);
        }

        void IntRow(string label, Func<int> get, Action<int> set)
        {
            var field = new IntegerField { value = get() };
            field.AddToClassList("settings-field");
            field.RegisterValueChangedCallback(e => set(e.newValue));
            Row(label).Add(field);
        }

        void BoolRow(string label, Func<bool> get, Action<bool> set)
        {
            var toggle = new Toggle { value = get() };
            toggle.AddToClassList("settings-toggle");
            toggle.RegisterValueChangedCallback(e => set(e.newValue));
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
            dd.RegisterValueChangedCallback(_ => set(dd.index));
            Row(label).Add(dd);
        }

        public void Tick() { }
        public void Dispose() { }
    }
}
