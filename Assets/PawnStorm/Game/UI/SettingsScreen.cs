using System;
using System.Collections.Generic;
using System.Linq;
using PawnStorm.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace PawnStorm.Game
{
    /// <summary>All RuleSet parameters, presets, reset to defaults; saved to JSON on "Сохранить".</summary>
    public sealed class SettingsScreen : IScreen
    {
        readonly AppRoot _app;
        readonly ScrollView _form;
        readonly Label _note;
        RuleSet _rules;

        public VisualElement Root { get; }

        public SettingsScreen(AppRoot app)
        {
            _app = app;
            _rules = app.Settings.rules.Clone();

            Root = Ui.El("settings-screen");
            VisualElement card = Ui.El("settings-card", Root);
            Ui.Lbl("Настройки", "menu-title settings-title", card);

            VisualElement presets = Ui.El("chips", card);
            Ui.Lbl("Пресеты:", "settings-inline-label", presets);
            foreach (string name in RulePresets.Names)
            {
                string n = name;
                Ui.Btn(n, () => ApplyPreset(RulePresets.ByName(n), n), "chip", presets);
            }
            Ui.Btn("Сбросить по умолчанию", () => ApplyPreset(_app.CreateDefaultRules(), "по умолчанию"), "chip", presets);

            _form = new ScrollView(ScrollViewMode.Vertical);
            _form.AddToClassList("settings-form");
            card.Add(_form);

            _note = Ui.Lbl("", "settings-note", card);
            VisualElement buttons = Ui.El("settings-buttons", card);
            Ui.Btn("Сохранить", Save, "btn primary", buttons);
            Ui.Btn("Отмена", _app.ShowMainMenu, "btn", buttons);

            BuildForm();
        }

        void ApplyPreset(RuleSet preset, string name)
        {
            _rules = preset;
            BuildForm();
            _note.text = $"Применён пресет «{name}». Не забудьте сохранить.";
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

            Section("Сила фигур");
            FloatRow("Пешка", () => r.PawnPower, v => r.PawnPower = v);
            FloatRow("Конь", () => r.KnightPower, v => r.KnightPower = v);
            FloatRow("Слон", () => r.BishopPower, v => r.BishopPower = v);
            FloatRow("Ладья", () => r.RookPower, v => r.RookPower = v);
            FloatRow("Ферзь", () => r.QueenPower, v => r.QueenPower = v);
            FloatRow("Король, когда бьёт сам", () => r.KingAttackPower, v => r.KingAttackPower = v);

            Section("Шанс дуэли");
            FloatRow("Дерзость (UnderdogK, 0…1)", () => r.UnderdogK, v => r.UnderdogK = v);
            FloatRow("Стойкость (DefenderUnderdogK, 0…1)", () => r.DefenderUnderdogK, v => r.DefenderUnderdogK = v);
            EnumRow("Режим поддержки", () => r.SupportMode, v => r.SupportMode = v,
                (SupportMode.Flat, "Фиксированно за фигуру"), (SupportMode.Proportional, "Пропорционально силе"));
            FloatRow("Защита за фигуру (Flat)", () => r.DefenderSupportPerPiece, v => r.DefenderSupportPerPiece = v);
            FloatRow("Предел защиты", () => r.DefenderSupportCap, v => r.DefenderSupportCap = v);
            FloatRow("Давление за фигуру (Flat)", () => r.PressurePerPiece, v => r.PressurePerPiece = v);
            FloatRow("Предел давления", () => r.PressureCap, v => r.PressureCap = v);
            FloatRow("Коэффициент (Proportional)", () => r.SupportFactor, v => r.SupportFactor = v);
            BoolRow("Связанные фигуры тоже поддерживают", () => r.IgnorePinsForSupport, v => r.IgnorePinsForSupport = v);
            FloatRow("Минимальный шанс любой стороны (0…0.49)", () => r.MinChance, v => r.MinChance = v);

            Section("Исходы и легальность");
            EnumRow("Если атака провалилась", () => r.FailedAttackOutcome, v => r.FailedAttackOutcome = v,
                (FailedAttackOutcome.WinnerTakesSquare, "Победитель занимает клетку"),
                (FailedAttackOutcome.Bounce, "Отскок"),
                (FailedAttackOutcome.AttackerDies, "Атакующий погибает"),
                (FailedAttackOutcome.Wounded, "Атакующий ранен (−1 сила)"));
            EnumRow("Рискованное взятие (что может случиться с вашим королём при провале)", () => r.RiskyCapturePolicy, v => r.RiskyCapturePolicy = v,
                (RiskyCapturePolicy.WarnMate, "Разрешено, но предупреждать о мате"),
                (RiskyCapturePolicy.ForbidCheck, "Нельзя даже шах (строго)"),
                (RiskyCapturePolicy.Allow, "Разрешено без предупреждений"));
            EnumRow("Взятие шахующей фигуры", () => r.CheckEscapeRule, v => r.CheckEscapeRule = v,
                (CheckEscapeRule.AutoSuccess, "Без дуэли (автоуспех)"), (CheckEscapeRule.MustMoveAgain, "Дуэль; при провале ходить ещё раз"));

            Section("Мини-игры");
            EnumRow("Мини-игра", () => r.MiniGameMode, v => r.MiniGameMode = v,
                (MiniGameMode.Specific, "Выбранная"), (MiniGameMode.RandomEachDuel, "Случайная на каждую дуэль"));
            List<IDuelResolver> games = _app.Resolvers();
            ChoiceRow("Выбранная мини-игра", games.Select(g => g.DisplayName).ToList(),
                () => Math.Max(0, games.FindIndex(g => g.Id == r.MiniGameId)),
                i => r.MiniGameId = games[i].Id);
            BoolRow("Прятки: укрытия человека расставляет автомат", () => r.HideSeekAutoPlaceForHuman, v => r.HideSeekAutoPlaceForHuman = v);
            BoolRow("Быстрые анимации", () => r.AnimationsFast, v => r.AnimationsFast = v);

            Section("Часы, отмена хода, материал");
            EnumRow("Часы во время дуэли", () => r.ClockDuringDuel, v => r.ClockDuringDuel = v,
                (ClockDuringDuel.Paused, "Стоят"), (ClockDuringDuel.ActorPays, "Идут у того, кто выбирает"));
            EnumRow("Отмена хода с дуэлью", () => r.TakebackDuelPolicy, v => r.TakebackDuelPolicy = v,
                (TakebackDuelPolicy.ReplayRecorded, "Повторять записанный исход"),
                (TakebackDuelPolicy.ForbidAfterDuel, "Запрещена"),
                (TakebackDuelPolicy.Reroll, "Перебрасывать (песочница)"));
            IntRow("Лимит отмен против ИИ (−1 = без лимита)", () => r.TakebackLimitVsAI, v => r.TakebackLimitVsAI = v);
            BoolRow("Материал учитывает ранения", () => r.MaterialCountsWounds, v => r.MaterialCountsWounds = v);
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
