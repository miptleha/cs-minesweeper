# TASK.md — Реализация UI-шаблонов

> Единственный источник объёма работы для AI. Проходи проекты по списку.
> Список закрыт: не добавляй, не удаляй и не меняй порядок строк. Новые проекты не создавать.

Цель: «Реализовать все UI-проекты, помеченные как «Шаблоны» (см. `docs/04-UI-SPECIFICATION.md`, раздел «Статус проектов»), строго в соответствии с `docs/04-UI-SPECIFICATION.md`».
Источник истины: «При любых сомнениях приоритет имеют документы docs/. Особенно `04-UI-SPECIFICATION.md` и `02-GAME-RULES.md`».
Запрет на изменения: «Запрещено изменять MinesweeperCore и готовые проекты».

Главная цель — продемонстрировать возможности подключенного UI-пакета. Если пакет предоставляет компонент (меню, кнопку, таблицу, диалог), вы ОБЯЗАНЫ использовать его, даже если он выглядит неидеально. Использование стандартных компонентов фреймворка вместо компонентов пакета запрещено, за исключением случаев, когда аналога в пакете нет

В корне лежит `game.png` - эталонный скриншот запуска проекта под WinForms. Стремиться к нему.
Пиксель-в-пиксель соответствие скриншоту **не является целью**. Главное — идиоматичность и использование пакета

## Правила

- Каждый проект реализуется по `docs/04-UI-SPECIFICATION.md`; поведение — по `docs/02-GAME-RULES.md`;
   работа с ядром — по `docs/03-ARCHITECTURE.md`.
- Готовые проекты (см. «Эталонные») не трогать.
- После каждого проекта:
   - собрать `dotnet build` этого проекта (0 ошибок, 0 предупреждений);
   - отметить статус в таблице ниже и добавить короткий комментарий в раздел «Журнал»;
   - при вопросах/сомнениях — писать в раздел «Вопросы и проблемы», не молча.

## Статусы

- ⬜ — не начат; 🔄 — начат; ✅ — готово (собирается без предупреждений, DoD пройден);
- ⚠️ — сделано с замечанием (описать); ❌ — не смог (описать причину).

## Эталонные (не трогать)

MinesweeperWinForms, MinesweeperMonoGame, MinesweeperWpf, MinesweeperAvalonia, MinesweeperBlazorHybrid

## Шаблоны (34)

| # | Проект | Пакет | Статус | Комментарий |
|---|--------|-------|--------|-------------|
| 1 | MinesweeperAntdUI | AntdUI | ⬜ | |
| 2 | MinesweeperAtomUi | AtomUI.Desktop.Controls | ⬜ | |
| 3 | MinesweeperCoreWindows | CoreWindowsWrapper | ⬜ | |
| 4 | MinesweeperDuxel | Duxel.App | ⬜ | |
| 5 | MinesweeperEto | Eto.Forms | ⬜ | |
| 6 | MinesweeperExtendedToolkit | Extended.Wpf.Toolkit | ⬜ | |
| 7 | MinesweeperFna | FNA.NET | ⬜ | |
| 8 | MinesweeperHandyControl | HandyControl | ⬜ | |
| 9 | MinesweeperImGui | ImGui.NET | ⬜ | |
| 10 | MinesweeperJaliumUi | Jalium.UI.Desktop | ⬜ | |
| 11 | MinesweeperKrypton | Krypton.Toolkit | ⬜ | |
| 12 | MinesweeperLumi | Lumi | ⬜ | |
| 13 | MinesweeperLvglSharp | LVGLSharp.Forms | ⬜ | |
| 14 | MinesweeperMahApps | MahApps.Metro | ⬜ | |
| 15 | MinesweeperMaterialDesign | MaterialDesignThemes | ⬜ | |
| 16 | MinesweeperMaui | Microsoft.Maui.Controls | ⬜ | |
| 17 | MinesweeperMewUi | Aprillz.MewUI | ⬜ | |
| 18 | MinesweeperModernWpf | ModernWpfUI | ⬜ | |
| 19 | MinesweeperMyra | Myra | ⬜ | |
| 20 | MinesweeperNativeForms | Hawkynt.NativeForms | ⬜ | |
| 21 | MinesweeperNevron | Nevron.Nov | ⬜ | |
| 22 | MinesweeperPanuon | Panuon.WPF.UI | ⬜ | |
| 23 | MinesweeperPhotino | Photino.NET | ⬜ | |
| 24 | MinesweeperRaylib | Raylib-cs | ⬜ | |
| 25 | MinesweeperReaLTaiizor | ReaLTaiizor | ⬜ | |
| 26 | MinesweeperSiticone | Siticone.Desktop.UI | ⬜ | |
| 27 | MinesweeperSkiaSharp | SkiaSharp + Silk.NET | ⬜ | |
| 28 | MinesweeperSunnyUI | SunnyUI | ⬜ | |
| 29 | MinesweeperTerminalGui | Terminal.Gui | ⬜ | псевдографика, ассеты не нужны |
| 30 | MinesweeperTerraFx | TerraFX.Interop.Windows | ⬜ | |
| 31 | MinesweeperUiReactor | Microsoft.UI.Reactor | ⬜ | |
| 32 | MinesweeperUno | Uno.Sdk | ⬜ | |
| 33 | MinesweeperWinUi3 | Microsoft.WindowsAppSDK | ⬜ | |
| 34 | MinesweeperWpfUi | WPF-UI | ⬜ | |

## Definition of Done (по каждому проекту)

- [ ] Каждый проект использует **только** свои подключенные пакеты. Запрещено добавлять или удалять пакеты.
- [ ] Каждый проект должен собираться независимо (`dotnet build`).
- [ ] Все правила из `docs/04-UI-SPECIFICATION.md` (особенно разделы «Ассеты и ресемплинг» и «Системный масштаб») должны быть соблюдены.
- [ ] После завершения каждого проекта добавь комментарий в этот файл, если возникли вопросы или что-то не удалось.
- [ ] `dotnet build` — 0 ошибок, 0 предупреждений.
- [ ] Все 4 окна/роли: Main, Records, About, NamePrompt; Records/About/NamePrompt — модальные (если фреймворк умеет).
- [ ] Меню — из UI-пакета (если в пакете меню есть); иначе своё, но НЕ стандартное «на всякий случай».
- [ ] Клетки 24×24 вплотную, без зазоров; ресемплинг 64→24 качественный, результат кэширован.
- [ ] Счётчик мин (в т.ч. минус при отрицательном) и таймер до 999.
- [ ] Смайлик: 4 состояния, `smiley_oh` по зажатой ЛКМ над полем.
- [ ] Смена уровня меняет размер окна; окно не растягивается мышью.
- [ ] Рекорды через `JsonRecordStore` (общий records.json).
- [ ] Игровой логики в UI нет — только `GameEngine`, `CellInfo` и события.
- [ ] Проект зависит только от MinesweeperCore и файлов из своей папки.


## Журнал

<!-- По одной строке на проект: «Проект — статус — что сделано / что смущает». -->

## Вопросы и проблемы

<!-- Сюда: «не смог, потому что…», «не уверен, что правильно сделал…», «пакет не умеет X». -->
