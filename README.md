# Pawn Storm

Шахматы, в которых каждое взятие — дуэль. Шанс атаки зависит от силы фигур, дерзости слабого атакующего,
стойкости слабого защитника, поддержки и давления соседних фигур. Исход решает мини-игра (в релизе — кубики).
По умолчанию победитель дуэли занимает клетку проигравшего.

- Игра вдвоём за одним устройством или против ИИ (3 уровня).
- Полные шахматные правила, часы с пресетами и своим контролем, откат хода, экспорт PGN.
- Любую прошедшую дуэль можно заново открыть из истории ходов.
- Русский и английский.

Полное ТЗ — [docs/SPEC.md](docs/SPEC.md), архитектура и решения по спорным местам — [docs/PLAN.md](docs/PLAN.md).

## Запуск

1. Unity **6000.6.1f1** (URP 2D). Открыть папку проекта в Unity Hub.
2. Сцена `Assets/PawnStorm/Scenes/Main.unity`, Play.

Если сцена или конфиги пропали, меню **Pawn Storm ▸ Setup Project Assets** пересоздаёт их (идемпотентно, несохранённые
правки сцены не выбрасывает).

## Устройство проекта

```
Assets/PawnStorm/
  Core/          Вся логика на чистом C# без UnityEngine: доска, ходы, правила, дуэли, часы, история/PGN, ИИ, сессии.
  Game/          Unity-слой: показывает состояние Core и передаёт ввод.
    UI/          Экраны (AppRoot — точка входа), доска, диалоги.
    MiniGames/   Мини-игры дуэлей (кубики, прятки, колесо, карты).
    Config/      ScriptableObject-конфиги и сохранение настроек игрока (JSON в persistentDataPath).
  UI/            UXML-разметка экранов и стили (PawnStorm.uss) — правятся в UI Builder.
  Localization/  strings.csv (источник правды для текстов) и таблицы пакета Localization.
  Config/        Ассеты: RulesConfig (правила по умолчанию), MiniGameRegistry, GameAssets, PanelSettings.
  Editor/        Меню Pawn Storm ▸ … (сборка ассетов, импорт локализации).
  Tests/         EditMode-тесты (Core и Game).
```

Правило слоёв: `Core` не ссылается на Unity (`noEngineReferences`), весь текст в нём — ключи `Msg`; случайность
через `IRandom`, время через `ITimeSource`, поэтому логика целиком покрыта тестами.

Интерфейс сделан на UI Toolkit и стандартных решениях Unity: `PanelRenderer`, пакет Localization, `ToggleButtonGroup`,
действия Input System (карта `Game`). Таблица «что чем сделано» — в [CLAUDE.md](CLAUDE.md#built-ins-in-use-extend-dont-duplicate).
Прежде чем писать своё, проверьте, нет ли готового у Unity.

## Частые задачи

**Тексты и переводы.** Правьте `Assets/PawnStorm/Localization/strings.csv` (колонки `Key,en,ru`), затем
**Pawn Storm ▸ Import Localization**. В коде: `L.T("ключ", аргументы)`, в UXML — привязка `LocalizedString`
к таблице `PawnStorm`. Новый язык: добавить колонку в CSV и локаль в `LocalizationSetup.Locales`.

**Правила по умолчанию.** Ассет `Config/RulesConfig.asset` в инспекторе. У игрока свои настройки (экран «Настройки»,
режим разработчика открывает все параметры); они лежат в `settings.json` в `Application.persistentDataPath`.

**Разметка экранов.** `UI/*.uxml` в UI Builder. Код ищет элементы по `name` (список — в комментарии в начале каждого
UXML); удалённая кнопка только даёт предупреждение в консоли.

**Клавиши.** `Assets/Settings/InputSystem_Actions.inputactions`, карта `Game`: Esc — назад, ←/→ — ход по истории,
Home/↑ и End/↓ — начало/конец, F — перевернуть доску. Переназначаются там же, без кода.

## Тесты

Window ▸ General ▸ Test Runner ▸ EditMode ▸ Run All. Из терминала при открытом редакторе: `tools/ai/unity-tests.sh`
(по умолчанию `PawnStorm.Core.Tests`, сборку можно передать аргументом).

## Сборка

Профили в File ▸ Build Profiles. Основная цель — Web (WebGL); сборка кладётся в `build/` (в git не попадает).
Особенности WebGL учтены в коде: ИИ считает в главном потоке, локализация грузится асинхронно, кнопки «Выход» в
браузере нет.

## Разработка с ИИ

Код пишет Claude Code, независимое ревью делает Codex (`tools/ai/codex-review.sh`), Unity Editor через MCP — источник
правды по компиляции и тестам. Правила команды — в [CLAUDE.md](CLAUDE.md).

## Лицензии графики и шрифтов

- Фигуры — cburnett (lichess), CC BY-SA 3.0: `Assets/PawnStorm/Art/Pieces/LICENSE.txt`.
- Шрифты Noto Sans и Noto Sans Symbols 2 — SIL OFL: `Assets/PawnStorm/Art/Fonts/OFL.txt`.
