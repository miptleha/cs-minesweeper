using System.Diagnostics;
using Lumi;
using Lumi.Core;
using Lumi.Core.Components;
using MinesweeperCore.Abstractions;
using MinesweeperCore.Domain;
using MinesweeperCore.Engine;
using MinesweeperCore.Events;
using MinesweeperCore.Infrastructure;
using SkiaSharp;

namespace MinesweeperLumi;

/// <summary>
/// Материализация встроенных PNG-ассетов во временные файлы для Lumi
/// (ImageElement.Source — только файловый путь; встраивание картинок в DOM не поддерживается).
/// Ресемплинг 64×64 → целевой размер выполняется один раз при первом обращении
/// бикубическим фильтром Митчелла (SKSamplingOptions.Cubic), результат кэшируется.
/// Составные состояния клеток (фон+оверлей) композитятся в один PNG 24×24.
/// </summary>
internal static class LumiAssets
{
    private const int Cell = 24;
    private const int LedDigitW = 24;
    private const int LedDigitH = 32;
    private const int SmileySize = 28;

    private static readonly string Dir = Path.Combine(Path.GetTempPath(), "MinesweeperLumi.Assets");
    private static readonly SKSamplingOptions Cubic = new(new SKCubicResampler(1f / 3f, 1f / 3f));

    // Ключ композиции (имя файла) -> путь к материализованному PNG.
    private static readonly Dictionary<string, string> _files = new();

    /// <summary>Состояние клетки: фон + оверлей → один PNG 24×24.</summary>
    public static string CellImage(string key, params string[] layers) => Materialize(key, Cell, Cell, layers);

    /// <summary>Цифра LED-счётчика 24×32.</summary>
    public static string Digit(int d) => Materialize($"led_{d}", LedDigitW, LedDigitH, $"timer_{d}");

    /// <summary>Минус LED-счётчика 24×32.</summary>
    public static string Minus() => Materialize("led_minus", LedDigitW, LedDigitH, "minus");

    /// <summary>Смайлик 28×28.</summary>
    public static string Smiley(string name) => Materialize($"sm_{name}", SmileySize, SmileySize, name);

    /// <summary>Мина 64×64 для окна «О программе» — без ресемплинга.</summary>
    public static string Bomb64() => Materialize("bomb64", 64, 64, "bomb");

    private static string Materialize(string key, int w, int h, params string[] layers)
    {
        if (_files.TryGetValue(key, out var cached)) return cached;

        Directory.CreateDirectory(Dir);
        var path = Path.Combine(Dir, key + ".png");
        if (!File.Exists(path))
        {
            using var composed = new SKBitmap(w, h);
            using (var canvas = new SKCanvas(composed))
            {
                foreach (var layer in layers)
                {
                    using var original = SKBitmap.Decode(Assets.GetPng(layer));
                    using var resized = original.Resize(new SKImageInfo(w, h), Cubic);
                    canvas.DrawBitmap(resized, 0, 0);
                }
            }
            using var image = SKImage.FromBitmap(composed);
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(path, data.ToArray());
        }

        _files[key] = path;
        return path;
    }
}

/// <summary>
/// Главное окно Lumi: HTML/CSS — шаблон MainWindow.html + MainWindow.css,
/// поведение — C# (маршрутизируемые события), компоненты пакета — LumiButton,
/// LumiTabControl, LumiTextBox, LumiDialog. Игровая логика — в GameEngine.
/// </summary>
public class MainWindow : Window
{
    private const int CellSize = 24;
    private const int MenuBarHeight = 30;
    private const int TopPanelHeight = 48;

    private readonly GameEngine _engine;
    private readonly IRecordStore _recordStore;

    private Element _board = null!;
    private ImageElement _smiley = null!;
    private readonly ImageElement[] _mineDigits = new ImageElement[3];
    private readonly ImageElement[] _timerDigits = new ImageElement[3];
    private ImageElement[,] _cells = new ImageElement[0, 0];

    private CellPoint? _triggerCell;

    // Ctrl — отслеживаем через keydown/keyup (у маршрутизируемых мышиных событий
    // состояния модификаторов нет).
    private bool _ctrlDown;

    // Долгое нажатие (~0,5 с) — метка, как по ПКМ (тачпад/тачскрин).
    private CellPoint? _leftDownCell;
    private DateTime _leftDownAt;
    private bool _longPressFired;

    // Тик LED-таймера (обновляем не чаще, чем раз в 100 мс).
    private DateTime _lastLedTick = DateTime.MinValue;

    // Открытые диалоги (закрытие по Esc — сверху стека).
    private readonly List<LumiDialog> _openDialogs = new();

    // Открытые выпадающие меню.
    private readonly List<Element> _openMenus = new();

    private const string ControlsHelpLine1 =
        "ЛКМ — открыть клетку; повторный ЛКМ по открытой цифре — аккорд (открыть соседей).";
    private const string ControlsHelpLine2 = "ПКМ — метка: флаг → вопрос → пусто.";
    private const string ControlsHelpLine3 = "Ctrl+ЛКМ или долгое нажатие (~0,5 с) — то же, что ПКМ.";

    public MainWindow()
    {
        _recordStore = new JsonRecordStore();
        _engine = new GameEngine(new SystemRandomProvider(), _recordStore);

        Title = "Сапёр";

        var dir = AppContext.BaseDirectory;
        LoadTemplate(Path.Combine(dir, "MainWindow.html"));
        LoadStyleSheet(Path.Combine(dir, "MainWindow.css"));

        BuildMenu();
        WireTopPanel();
        WireBoard();
        WireKeyboard();

        _engine.CellChanged += OnCellChanged;
        _engine.CellsRevealed += OnCellsRevealed;
        _engine.GameStateChanged += OnGameStateChanged;

        StartGame(DifficultyPresets.Beginner);
    }

    /// <summary>Кадровый цикл: LED-таймер и проверка долгого нажатия.</summary>
    public override void OnUpdate()
    {
        base.OnUpdate();

        var now = DateTime.UtcNow;
        if ((now - _lastLedTick).TotalMilliseconds >= 100)
        {
            _lastLedTick = now;
            UpdateTimerDigits();
        }

        // Долгое нажатие: ЛКМ всё ещё зажата и прошло ~0,5 с.
        if (!_longPressFired
            && _leftDownCell is CellPoint cell
            && (now - _leftDownAt).TotalMilliseconds >= 500
            && _engine.State is GameState.InProgress or GameState.NotStarted)
        {
            _longPressFired = true;
            ResetSmiley();
            _engine.CycleMark(cell);
            UpdateMineDigits();
        }
    }

    // --- Построение DOM ---

    /// <summary>Шаблонный элемент обязателен: null означает ошибку шаблона.</summary>
    private static T Required<T>(T? element, string id) where T : Element
        => element ?? throw new InvalidOperationException($"Элемент '{id}' не найден в шаблоне MainWindow.html.");

    /// <summary>
    /// Меню: компонента меню в пакете нет — своя строка меню на LumiButton:
    /// заголовок открывает выпадающий список (позиционирование — CSS).
    /// </summary>
    private void BuildMenu()
    {
        var menuBar = Required(FindById("menu-bar"), "menu-bar");

        menuBar.AddChild(BuildDropdownMenu("Игра", new (string, Action?)[]
        {
            ("Новая игра", () => StartGame(_engine.Settings)),
            (null!, null),
            ("Новичок", () => StartGame(DifficultyPresets.Beginner)),
            ("Любитель", () => StartGame(DifficultyPresets.Intermediate)),
            ("Профессионал", () => StartGame(DifficultyPresets.Expert)),
            (null!, null),
            ("Выход", () => Environment.Exit(0))
        }));

        menuBar.AddChild(BuildDropdownMenu("Справка", new (string, Action?)[]
        {
            ("Лучшие результаты", ShowRecords),
            (null!, null),
            ("Управление", ShowControlsDialog),
            (null!, null),
            ("О программе", ShowAboutDialog)
        }));
    }

    private Element BuildDropdownMenu(string title, (string Text, Action? Action)[] items)
    {
        var menu = new BoxElement("div");
        menu.Classes.Add("menu");

        var dropdown = new BoxElement("div");
        dropdown.Classes.Add("menu-dropdown");
        dropdown.Classes.Add("hidden");

        var titleButton = new LumiButton { Text = title };
        titleButton.OnClick = () =>
        {
            bool opening = dropdown.Classes.Contains("hidden");
            CloseAllMenus();
            if (opening)
            {
                dropdown.Classes.Remove("hidden");
                _openMenus.Add(dropdown);
            }
        };

        foreach (var (text, action) in items)
        {
            if (text is null)
            {
                var sep = new BoxElement("div");
                sep.Classes.Add("menu-sep");
                dropdown.AddChild(sep);
                continue;
            }

            var item = new LumiButton { Text = text };
            item.OnClick = () =>
            {
                CloseAllMenus();
                action?.Invoke();
            };
            dropdown.AddChild(item.Root);
        }

        menu.AddChild(titleButton.Root);
        menu.AddChild(dropdown);
        return menu;
    }

    private void CloseAllMenus()
    {
        foreach (var dd in _openMenus)
            dd.Classes.Add("hidden");
        _openMenus.Clear();
    }

    /// <summary>Клик вне строки меню закрывает выпадающие меню.</summary>
    private bool IsInsideMenuBar(Element? element)
    {
        var menuBar = FindById("menu-bar");
        for (var e = element; e != null; e = e.Parent)
            if (ReferenceEquals(e, menuBar))
                return true;
        return false;
    }

    private void WireTopPanel()
    {
        for (int i = 0; i < 3; i++)
        {
            _mineDigits[i] = (ImageElement)Required(FindById($"mc-{i}"), $"mc-{i}");
            _timerDigits[i] = (ImageElement)Required(FindById($"td-{i}"), $"td-{i}");
        }

        _smiley = (ImageElement)Required(FindById("smiley"), "smiley");
        // Клик по смайлику (в любом состоянии) — новая игра.
        _smiley.On("click", (_, _) => StartGame(_engine.Settings));

        // Клик мимо строки меню — закрыть выпадающие меню.
        Root.On("click", (el, ev) =>
        {
            if (_openMenus.Count > 0 && !IsInsideMenuBar(ev.Source ?? ev.Target))
                CloseAllMenus();
        });
    }

    private void WireBoard()
    {
        _board = Required(FindById("board"), "board");

        _board.On("mousedown", (_, ev) =>
        {
            if (ev is not RoutedMouseEvent mouse || mouse.Button != MouseButton.Left)
                return;

            var cell = CellFromEvent(ev);
            _leftDownCell = cell;
            _leftDownAt = DateTime.UtcNow;
            _longPressFired = false;

            // Смайлик «о» — пока ЛКМ зажата над полем.
            if (cell.HasValue && _engine.GetCell(cell.Value).State != CellState.Opened)
                SetSmiley("smiley_oh");
        });

        _board.On("mouseup", (_, ev) =>
        {
            if (ev is not RoutedMouseEvent mouse)
                return;

            // После сработавшего долгого нажатия отпускание подавляется.
            if (mouse.Button == MouseButton.Left && _longPressFired)
            {
                _longPressFired = false;
                ResetSmiley();
                return;
            }

            var cell = CellFromEvent(ev);
            if (mouse.Button == MouseButton.Left)
            {
                ResetSmiley();
                if (cell is not CellPoint point)
                    return;

                if (_ctrlDown)
                {
                    // Ctrl+ЛКМ = то же, что ПКМ (метка).
                    _engine.CycleMark(point);
                }
                else if (_engine.GetCell(point).State == CellState.Opened)
                {
                    // ЛКМ по открытой цифре — аккорд.
                    _engine.Chord(point);
                }
                else
                {
                    _engine.OpenCell(point);
                }

                UpdateMineDigits();
            }
            else if (mouse.Button == MouseButton.Right)
            {
                // ПКМ: метка (флаг → вопрос → пусто).
                if (cell is not CellPoint point)
                    return;
                _engine.CycleMark(point);
                UpdateMineDigits();
            }
        });

        _board.On("mouseleave", (_, _) =>
        {
            _leftDownCell = null;
            if (_engine.State is GameState.InProgress or GameState.NotStarted)
                SetSmiley("smiley");
        });
    }

    private void WireKeyboard()
    {
        Root.On("keydown", (_, ev) =>
        {
            if (ev is not RoutedKeyEvent key)
                return;

            _ctrlDown = key.Ctrl;

            // Esc закрывает верхний диалог.
            if (key.Key == KeyCode.Escape && _openDialogs.Count > 0)
            {
                var top = _openDialogs[^1];
                top.IsOpen = false;
                _openDialogs.Remove(top);
            }
        });

        Root.On("keyup", (_, ev) =>
        {
            if (ev is RoutedKeyEvent key)
                _ctrlDown = key.Ctrl;
        });
    }

    // --- Игровой цикл ---

    private void StartGame(GameSettings settings)
    {
        _triggerCell = null;
        _leftDownCell = null;
        _longPressFired = false;

        _engine.StartNewGame(settings);

        // Пересборка поля: клетки 24×24 вплотную (flex-wrap, без зазоров).
        _board.ClearChildren();
        _cells = new ImageElement[_engine.Width, _engine.Height];
        for (int y = 0; y < _engine.Height; y++)
            for (int x = 0; x < _engine.Width; x++)
            {
                var cell = new BoxElement("div");
                cell.Classes.Add("cell");
                cell.Id = $"cell_{x}_{y}";

                var image = new ImageElement();
                image.Source = CellImageFor(_engine.GetCell(new CellPoint(x, y)));
                cell.AddChild(image);
                _cells[x, y] = image;
                _board.AddChild(cell);
            }

        // Размер окна подстраивается под поле.
        Width = _engine.Width * CellSize;
        Height = MenuBarHeight + TopPanelHeight + _engine.Height * CellSize;

        SetSmiley("smiley");
        UpdateMineDigits();
        UpdateTimerDigits();
    }

    private void OnCellChanged(object? sender, CellChangedEventArgs e)
        => UpdateCell(e.Change.Position);

    private void OnCellsRevealed(object? sender, CellsRevealedEventArgs e)
    {
        foreach (var info in e.CellInfos)
            UpdateCell(info.Position);
    }

    private void UpdateCell(CellPoint position)
    {
        var image = _cells[position.X, position.Y];
        var info = _engine.GetCell(position);
        image.Source = CellImageFor(info);
    }

    /// <summary>Имя PNG-состояния клетки по таблице §18 docs/02-GAME-RULES.md.</summary>
    private string CellImageFor(CellInfo info)
    {
        // Победа: ядро клетки не меняет — все оставшиеся закрытые гарантированно мины (§17.1).
        if (_engine.State == GameState.Won
            && info.State is CellState.Closed or CellState.Flagged or CellState.Question)
            return LumiAssets.CellImage("win_flag", "cell_closed", "cell_flag");

        return info.State switch
        {
            CellState.Closed => LumiAssets.CellImage("closed", "cell_closed"),
            CellState.Flagged => LumiAssets.CellImage("flag", "cell_closed", "cell_flag"),
            CellState.Question => LumiAssets.CellImage("question", "cell_closed", "cell_question"),
            CellState.WrongFlag => LumiAssets.CellImage("wrong", "cell_wrong_flag"),
            CellState.Opened when info.Position == _triggerCell
                => LumiAssets.CellImage("exploded", "cell_exploded"),
            CellState.Opened when info.Content == CellContent.Mine
                => LumiAssets.CellImage("mine", "cell_empty", "bomb"),
            CellState.Opened when info.Content == CellContent.Number
                => LumiAssets.CellImage($"d{info.AdjacentMines}", "cell_empty", $"digit_{info.AdjacentMines}"),
            _ => LumiAssets.CellImage("empty", "cell_empty")
        };
    }

    private void OnGameStateChanged(object? sender, GameStateChangedEventArgs e)
    {
        if (e.NewState == GameState.Won)
        {
            SetSmiley("smiley_win");

            // Перерисовка всего поля (флаги на закрытых клетках).
            for (int x = 0; x < _engine.Width; x++)
                for (int y = 0; y < _engine.Height; y++)
                    UpdateCell(new CellPoint(x, y));

            if (_engine.Difficulty != DifficultyLevel.Custom)
                OnVictory();
        }
        else if (e.NewState == GameState.Lost)
        {
            SetSmiley("smiley_lose");
            _triggerCell = e.TriggerCell?.Position;

            for (int x = 0; x < _engine.Width; x++)
                for (int y = 0; y < _engine.Height; y++)
                    UpdateCell(new CellPoint(x, y));
        }

        UpdateMineDigits();
        UpdateTimerDigits();
    }

    /// <summary>Победа: NamePrompt при попадании в топ-5, затем таблица рекордов.</summary>
    private void OnVictory()
    {
        // Проверяем, попал ли игрок в топ-5 (ядро уже сохранило рекорд, если попал).
        bool isNewRecord = _engine.Records.Any(r => Math.Abs(r.TimeSeconds - _engine.Elapsed.TotalSeconds) < 0.1);

        if (isNewRecord)
        {
            ShowNamePromptAndThen(ShowRecords);
            return;
        }

        ShowRecords();
    }

    // --- Ввод ---

    /// <summary>Клетка под событием: поднимаемся от цели до .cell с id "cell_x_y".</summary>
    private CellPoint? CellFromEvent(RoutedEvent ev)
    {
        foreach (var candidate in new[] { ev.Source, ev.Target })
        {
            for (var e = candidate; e != null; e = e.Parent)
            {
                var id = e.Id;
                if (id is not null && id.StartsWith("cell_", StringComparison.Ordinal))
                {
                    var parts = id.Split('_');
                    if (parts.Length == 3
                        && int.TryParse(parts[1], out var x)
                        && int.TryParse(parts[2], out var y))
                        return new CellPoint(x, y);
                }
            }
        }
        return null;
    }

    // --- LED и смайлик ---

    private void SetSmiley(string name) => _smiley.Source = LumiAssets.Smiley(name);

    private void ResetSmiley() => SetSmiley(_engine.State switch
    {
        GameState.Won => "smiley_win",
        GameState.Lost => "smiley_lose",
        _ => "smiley"
    });

    private void UpdateMineDigits()
    {
        int remaining = _engine.RemainingMines;

        if (remaining >= 0)
        {
            var s = Math.Clamp(remaining, 0, 999).ToString("D3");
            for (int i = 0; i < 3; i++)
                _mineDigits[i].Source = LumiAssets.Digit(s[i] - '0');
        }
        else
        {
            // Отрицательный счётчик: минус занимает одну позицию.
            var s = Math.Min(Math.Abs(remaining), 99).ToString("D2");
            _mineDigits[0].Source = LumiAssets.Minus();
            _mineDigits[1].Source = LumiAssets.Digit(s[0] - '0');
            _mineDigits[2].Source = LumiAssets.Digit(s[1] - '0');
        }
    }

    private void UpdateTimerDigits()
    {
        int seconds = Math.Min((int)_engine.Elapsed.TotalSeconds, 999);
        var s = seconds.ToString("D3");
        for (int i = 0; i < 3; i++)
            _timerDigits[i].Source = LumiAssets.Digit(s[i] - '0');
    }

    // --- Диалоги (LumiDialog — модальный оверлей пакета) ---

    private LumiDialog OpenDialog(string title, Element content)
    {
        var dialog = new LumiDialog { Title = title, Content = content };
        Root.AddChild(dialog.Root);
        dialog.IsOpen = true;
        _openDialogs.Add(dialog);
        return dialog;
    }

    private void CloseDialog(LumiDialog dialog)
    {
        dialog.IsOpen = false;
        _openDialogs.Remove(dialog);
    }

    /// <summary>«Лучшие результаты»: вкладки LumiTabControl, таблица — flex-строки.</summary>
    private void ShowRecords()
    {
        var content = new BoxElement("div");
        content.Classes.Add("dialog-content");

        var tabs = new LumiTabControl();
        tabs.AddTab("Новичок", BuildRecordsTable(DifficultyLevel.Beginner));
        tabs.AddTab("Любитель", BuildRecordsTable(DifficultyLevel.Intermediate));
        tabs.AddTab("Профессионал", BuildRecordsTable(DifficultyLevel.Expert));
        content.AddChild(tabs.Root);

        var (row, buttons) = BuildDialogButtons("OK");
        content.AddChild(row);

        var dialog = OpenDialog("Лучшие результаты", content);
        buttons[0].OnClick = () => CloseDialog(dialog);
    }

    private Element BuildRecordsTable(DifficultyLevel level)
    {
        var table = new BoxElement("div");
        table.Classes.Add("rec-table");

        table.AddChild(BuildRecordRow("head", "#", "Имя", "Время"));

        var records = _recordStore.LoadRecords(level).ToList();
        for (int i = 0; i < records.Count; i++)
        {
            var name = string.IsNullOrWhiteSpace(records[i].PlayerName) ? "Аноним" : records[i].PlayerName;
            table.AddChild(BuildRecordRow(null, (i + 1).ToString(), name, $"{records[i].TimeSeconds:F1} сек"));
        }

        return table;
    }

    private Element BuildRecordRow(string? headClass, string rank, string name, string time)
    {
        var row = new BoxElement("div");
        row.Classes.Add("rec-row");
        if (headClass != null)
            row.Classes.Add(headClass);

        row.AddChild(RecordColumn("rec-rank", rank));
        row.AddChild(RecordColumn("rec-name", name));
        row.AddChild(RecordColumn("rec-time", time));
        return row;
    }

    private Element RecordColumn(string cssClass, string text)
    {
        var column = new TextElement(text);
        column.Classes.Add(cssClass);
        return column;
    }

    /// <summary>«Управление»: текст справки.</summary>
    private void ShowControlsDialog()
    {
        var content = new BoxElement("div");
        content.Classes.Add("dialog-content");
        content.AddChild(new TextElement(ControlsHelpLine1));
        content.AddChild(new TextElement(ControlsHelpLine2));
        content.AddChild(new TextElement(ControlsHelpLine3));

        var (row, buttons) = BuildDialogButtons("OK");
        content.AddChild(row);

        var dialog = OpenDialog("Управление", content);
        buttons[0].OnClick = () => CloseDialog(dialog);
    }

    /// <summary>«О программе»: мина 64×64, заголовок, ссылка на GitHub.</summary>
    private void ShowAboutDialog()
    {
        var content = new BoxElement("div");
        content.Classes.Add("dialog-content");

        var row = new BoxElement("div");
        row.Classes.Add("about-row");

        var bomb = new ImageElement { Source = LumiAssets.Bomb64() };
        bomb.Classes.Add("about-bomb");
        row.AddChild(bomb);

        var text = new BoxElement("div");
        text.Classes.Add("about-text");
        var title = new TextElement("Сапёр");
        title.Classes.Add("about-title");
        text.AddChild(title);
        text.AddChild(new TextElement("Классическая игра «Сапёр»."));
        text.AddChild(new TextElement("Автор: miptleha."));
        row.AddChild(text);

        content.AddChild(row);

        // Гиперссылки в пакете нет — текст-ссылка с click-обработчиком.
        var link = new TextElement("Скачать последнюю версию с GitHub");
        link.Classes.Add("link");
        link.On("click", (_, _) => Process.Start(new ProcessStartInfo
        {
            FileName = "https://github.com/miptleha/cs-minesweeper",
            UseShellExecute = true
        }));
        content.AddChild(link);

        var (buttonRow, okCancel) = BuildDialogButtons("OK", "Отмена");
        content.AddChild(buttonRow);

        var dialog = OpenDialog("О программе", content);
        okCancel[0].OnClick = () => CloseDialog(dialog);
    }

    /// <summary>
    /// Запрос имени при новом рекорде: по OK — сохранить и открыть таблицу,
    /// по «Отмена» — открыть таблицу без сохранения (имя по умолчанию уже
    /// записано ядром при победе).
    /// </summary>
    private void ShowNamePromptAndThen(Action onDone)
    {
        var content = new BoxElement("div");
        content.Classes.Add("dialog-content");

        var input = new LumiTextBox { Label = "Введите ваше имя:", Value = "Игрок" };
        content.AddChild(input.Root);

        var (buttonRow, buttons) = BuildDialogButtons("OK", "Отмена");
        content.AddChild(buttonRow);

        var dialog = OpenDialog("Новый рекорд!", content);

        buttons[0].OnClick = () =>
        {
            var name = string.IsNullOrWhiteSpace(input.Value) ? "Игрок" : input.Value.Trim();
            _engine.PlayerName = name;
            if (_recordStore is JsonRecordStore jsonStore)
                jsonStore.RenameRecord(_engine.Difficulty, _engine.Elapsed.TotalSeconds, name);
            CloseDialog(dialog);
            onDone();
        };
        buttons[1].OnClick = () =>
        {
            CloseDialog(dialog);
            onDone();
        };
    }

    /// <summary>Строка кнопок диалога из LumiButton: строка + сами кнопки.</summary>
    private (Element Row, List<LumiButton> Buttons) BuildDialogButtons(params string[] texts)
    {
        var row = new BoxElement("div");
        row.Classes.Add("dialog-buttons");

        var buttons = new List<LumiButton>();
        foreach (var text in texts)
        {
            var button = new LumiButton { Text = text };
            row.AddChild(button.Root);
            buttons.Add(button);
        }

        return (row, buttons);
    }
}
