// Главная логика игры «Сапёр» для Terminal.Gui v2.
// Терминальный UI: поле — псевдографика (по спецификации ассеты не используются),
// меню — MenuBar, диалоги — собственные модальные Dialog, таблица рекордов — TableView.
using System.Globalization;
using MinesweeperCore.Domain;
using MinesweeperCore.Engine;
using MinesweeperCore.Events;
using MinesweeperCore.Infrastructure;
using MinesweeperCore.Records;
using System.Drawing;
using System.Text;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace MinesweeperTerminalGui;

/// <summary>
/// Корневое окно: меню, верхняя панель (счётчик мин, «смайлик», таймер), поле.
/// </summary>
internal sealed class MainWindow : Window
{
    // Игровое ядро — вся логика в нём, UI только отображает и транслирует ввод.
    private readonly GameEngine _engine;
    private readonly JsonRecordStore _recordStore;

    private readonly Label _minesLabel = new() { Text = "010" };
    private readonly Label _smileyLabel = new() { Text = ":)" };
    private readonly Label _timerLabel = new() { Text = "000" };

    private readonly BoardView _boardView;

    public MainWindow()
    {
        Title = "Сапёр (F9 — меню, Esc — выход)";

        _recordStore = new JsonRecordStore();
        _engine = new GameEngine(new SystemRandomProvider(), _recordStore);
        _engine.CellChanged += OnCellChanged;
        _engine.CellsRevealed += OnCellsRevealed;
        _engine.GameStateChanged += OnGameStateChanged;
        _engine.StartNewGame(DifficultyPresets.Beginner);

        _boardView = new BoardView(_engine)
        {
            X = Pos.Center(),
            Y = 4,
            Width = _engine.Width,
            Height = _engine.Height,
            CanFocus = true,
        };
        _boardView.SmileyPressedChanged += smiley =>
        {
            if (SmileyAllowed)
                _smileyLabel.Text = smiley ? ":o" : CurrentSmiley;
        };

        // Меню из пакета: MenuBar + MenuBarItem/MenuItem.
        var gameMenu = new MenuBarItem("Игра", new MenuItem[]
        {
            new MenuItem("Новая игра", "", () => StartNewGame()),
            null!, // разделитель
            new MenuItem("Новичок", "", () => StartNewGame(DifficultyPresets.Beginner)),
            new MenuItem("Любитель", "", () => StartNewGame(DifficultyPresets.Intermediate)),
            new MenuItem("Профессионал", "", () => StartNewGame(DifficultyPresets.Expert)),
            null!,
            new MenuItem("Выход", "", () => App!.RequestStop()),
        });
        var helpMenu = new MenuBarItem("Справка", new MenuItem[]
        {
            new MenuItem("Лучшие результаты", "", ShowRecords),
            null!,
            new MenuItem("Управление", "", ShowControls),
            null!,
            new MenuItem("О программе", "", ShowAbout),
        });
        var menuBar = new MenuBar(new[] { gameMenu, helpMenu });
        Add(menuBar);

        // Верхняя панель: LED-счётчик мин, «смайлик»-кнопка, LED-таймер.
        _minesLabel.X = 2;
        _minesLabel.Y = 1;
        _smileyLabel.X = Pos.Center();
        _smileyLabel.Y = 1;
        _timerLabel.X = Pos.AnchorEnd(4);
        _timerLabel.Y = 1;
        Add(_minesLabel, _smileyLabel, _timerLabel);

        // Клик по «смайлику» (кнопке новой игры) — по отпусканию, как в спецификации.
        _smileyLabel.MouseEvent += (s, e) =>
        {
            if (e.Flags.HasFlag(MouseFlags.LeftButtonReleased))
                StartNewGame();
        };

        Add(_boardView);

        UpdateCounters();
        SetSmiley(CurrentSmiley);
    }

    /// <summary>Смайлик «:o» разрешён только в NotStarted/InProgress.</summary>
    private bool SmileyAllowed =>
        _engine.State is GameState.NotStarted or GameState.InProgress;

    private string CurrentSmiley => _engine.State switch
    {
        GameState.Won => "B)",
        GameState.Lost => "X(",
        _ => ":)",
    };

    /// <summary>Новая игра с текущими или указанными настройками; подстройка размеров поля.</summary>
    private void StartNewGame(GameSettings? settings = null)
    {
        _engine.StartNewGame(settings ?? _engine.Settings);
        _boardView.X = Pos.Center();
        _boardView.Y = 4;
        _boardView.Width = _engine.Width;
        _boardView.Height = _engine.Height;
        UpdateCounters();
        SetSmiley(CurrentSmiley);
        _boardView.SetNeedsDraw();
    }

    private void OnCellChanged(object? sender, CellChangedEventArgs e)
    {
        UpdateCounters();
        _boardView.SetNeedsDraw();
    }

    private void OnCellsRevealed(object? sender, CellsRevealedEventArgs e)
    {
        UpdateCounters();
        _boardView.SetNeedsDraw();
    }

    private void OnGameStateChanged(object? sender, GameStateChangedEventArgs e)
    {
        SetSmiley(CurrentSmiley);
        UpdateCounters();
        _boardView.SetNeedsDraw();

        if (e.NewState != GameState.Won)
            return;

        // Победа на фиксированном уровне: рекорд уже сохранён ядром (если попал в топ-5).
        if (_engine.Difficulty == DifficultyLevel.Custom)
            return;

        bool isNewRecord = _engine.Records.Any(r =>
            Math.Abs(r.TimeSeconds - _engine.Elapsed.TotalSeconds) < 0.1);
        if (isNewRecord)
        {
            var prompt = new NamePromptDialog();
            RunModal(prompt);
            if (!prompt.Canceled && !string.IsNullOrWhiteSpace(prompt.PlayerName))
            {
                _engine.PlayerName = prompt.PlayerName;
                _recordStore.RenameRecord(
                    _engine.Difficulty, _engine.Elapsed.TotalSeconds, prompt.PlayerName);
            }
        }
        ShowRecords();
    }

    /// <summary>Запускает диалог модально: в instance-API v2 App есть только у уже
    /// инициализированных представлений — берём App главного окна, у нового диалога он null.</summary>
    private void RunModal(Runnable dialog)
    {
        App!.Run(dialog);
        dialog.Dispose();
    }

    private void ShowRecords() => RunModal(new RecordsDialog(_recordStore));

    private void ShowControls()
    {
        // Диалог «Управление» текстом по спецификации.
        MessageBox.Query(
            App!,
            60, 12,
            "Управление",
            "ЛКМ — открыть клетку; повторный ЛКМ по открытой цифре — аккорд\n(открыть соседей).\n\nПКМ — метка: флаг → вопрос → пусто.\n\nCtrl+ЛКМ или долгое нажатие — то же, что ПКМ.",
            "OK");
    }

    private void ShowAbout()
    {
        MessageBox.Query(
            App!,
            56, 12,
            "О программе",
            "Сапёр\n\nКлассическая игра «Сапёр».\nАвтор: miptleha.\n\nСкачать последнюю версию с GitHub:\nhttps://github.com/miptleha/cs-minesweeper",
            "OK");
    }

    private void UpdateCounters()
    {
        _minesLabel.Text = FormatCounter(_engine.RemainingMines);
        _timerLabel.Text = FormatCounter(Math.Min((int)_engine.Elapsed.TotalSeconds, 999));
    }

    /// <summary>Трёхзначный «LED»-формат: отрицательное значение — минус и две цифры.</summary>
    private static string FormatCounter(int value)
    {
        if (value < 0)
            return "-" + Math.Min(-value, 99).ToString("00", CultureInfo.InvariantCulture);
        return value.ToString("000", CultureInfo.InvariantCulture);
    }

    private void SetSmiley(string text)
    {
        _smileyLabel.Text = text;
        _smileyLabel.SetNeedsDraw();
    }

    /// <summary>Тик таймера: раз в секунду обновляет LED-таймер, пока идёт игра.</summary>
    public void OnTick()
    {
        if (_engine.State == GameState.InProgress)
            _timerLabel.Text = FormatCounter(Math.Min((int)_engine.Elapsed.TotalSeconds, 999));
    }
}

/// <summary>
/// Отрисовка поля псевдографикой. Клетки стыкуются вплотную — одна клетка = одна ячейка.
/// Игровой логики здесь нет: только отображение GetCell и вызовы OpenCell/Chord/CycleMark.
/// </summary>
internal sealed class BoardView : View
{
    private readonly GameEngine _engine;

    /// <summary>Сообщает главному окну о зажатии/отпускании ЛКМ над полем (смайлик «:o»).</summary>
    public event Action<bool>? SmileyPressedChanged;

    public BoardView(GameEngine engine)
    {
        _engine = engine;
        CanFocus = true;

        // Единственный обработчик мыши: все действия — по отпусканию кнопки
        // (семантика Click/MouseUp), плюс зажатие ЛКМ переключает смайлик «:o».
        MouseEvent += OnMouseEvent;
    }

    /// <summary>Подстраивает размеры под новое поле.</summary>
    public View Resize(int width, int height)
    {
        Width = width;
        Height = height;
        return this;
    }

    private void OnMouseEvent(object? sender, Mouse e)
    {
        if (e.Flags.HasFlag(MouseFlags.LeftButtonPressed))
            SmileyPressedChanged?.Invoke(true);
        if (e.Flags.HasFlag(MouseFlags.LeftButtonReleased))
            SmileyPressedChanged?.Invoke(false);

        // Координаты события — экранные; переводим в локальные клетки поля.
        Point screen = e.ScreenPosition;
        Point local = ScreenToViewport(in screen);
        if (local.X < 0 || local.Y < 0 || local.X >= _engine.Width || local.Y >= _engine.Height)
            return;

        var point = new CellPoint(local.X, local.Y);
        var flags = e.Flags;

        if (flags.HasFlag(MouseFlags.LeftButtonReleased))
        {
            var cell = _engine.GetCell(point);
            // Повторный ЛКМ по открытой цифре — аккорд; иначе — открытие клетки.
            if (cell.State == CellState.Opened && cell.Content == CellContent.Number)
                _engine.Chord(point);
            else
                _engine.OpenCell(point);
        }
        else if (flags.HasFlag(MouseFlags.RightButtonReleased))
        {
            // ПКМ — циклическая метка.
            _engine.CycleMark(point);
        }
        else if (flags.HasFlag(MouseFlags.LeftButtonReleased | MouseFlags.Ctrl))
        {
            // Ctrl+ЛКМ — то же, что ПКМ (ядро само фильтрует состояние клетки).
            _engine.CycleMark(point);
        }
    }

    protected override bool OnDrawingContent(Terminal.Gui.ViewBase.DrawContext? ctx)
    {
        for (int y = 0; y < _engine.Height; y++)
        {
            for (int x = 0; x < _engine.Width; x++)
                AddRune(x, y, SymbolFor(_engine.GetCell(new CellPoint(x, y))));
        }
        return true;
    }

    /// <summary>Псевдографика для состояния клетки. При Won ядро клетки не меняет —
    /// UI сам дорисовывает флаги на оставшихся закрытых клетках (спецификация §Won).</summary>
    private Rune SymbolFor(CellInfo cell)
    {
        bool won = _engine.State == GameState.Won;

        return cell.State switch
        {
            CellState.Closed => won ? new Rune('⚑') : new Rune('·'),
            CellState.Flagged => new Rune('⚑'),
            CellState.Question => new Rune('?'),
            CellState.WrongFlag => new Rune('×'),
            CellState.Opened => cell.Content switch
            {
                CellContent.Mine => new Rune('*'),
                CellContent.Empty => new Rune(' '),
                CellContent.Number => new Rune((char)('0' + cell.AdjacentMines)),
                _ => new Rune(' '),
            },
            _ => new Rune(' '),
        };
    }
}

/// <summary>Диалог рекордов: вкладки Tabs по уровням, в каждой — TableView.</summary>
internal sealed class RecordsDialog : Dialog
{
    public RecordsDialog(JsonRecordStore recordStore)
    {
        Title = "Лучшие результаты";
        X = Pos.Center();
        Y = Pos.Center();
        Width = 40;
        Height = 14;

        var tabs = new Tabs { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(2) };

        foreach (var (level, caption) in new[]
        {
            (DifficultyLevel.Beginner, "Новичок"),
            (DifficultyLevel.Intermediate, "Любитель"),
            (DifficultyLevel.Expert, "Профессионал"),
        })
        {
            var rows = recordStore.LoadRecords(level)
                .Select((r, i) => new Row(i + 1, r))
                .ToList();
            var table = new TableView
            {
                X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(),
                Table = new EnumerableTableSource<Row>(rows, new Dictionary<string, Func<Row, object>>
                {
                    ["#"] = r => r.Number,
                    ["Имя"] = r => r.Entry.PlayerName is { Length: > 0 } ? r.Entry.PlayerName : "«Аноним»",
                    ["Время"] = r => r.Entry.TimeSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " сек",
                }),
            };
            // Вкладка — любой View с Title.
            var page = new View { Title = caption, X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill() };
            page.Add(table);
            tabs.Add(page);
        }

        Add(tabs);

        var ok = new Button { Text = "OK", IsDefault = true };
        ok.Accepted += (_, _) => RequestStop();
        AddButton(ok);
    }

    private sealed record Row(int Number, RecordEntry Entry);
}

/// <summary>Диалог ввода имени при установлении рекорда (роль NamePrompt).</summary>
internal sealed class NamePromptDialog : Dialog
{
    private readonly TextField _nameField = new() { Text = "Игрок", X = 1, Y = 1, Width = Dim.Fill(2) };

    public string PlayerName => _nameField.Text;

    public NamePromptDialog()
    {
        Title = "Новый рекорд";
        X = Pos.Center();
        Y = Pos.Center();
        Width = 40;
        Height = 10;

        var label = new Label { Text = "Введите ваше имя:", X = 1, Y = 0 };
        _nameField.X = 1;
        _nameField.Y = 2;
        _nameField.Width = Dim.Fill(2);
        Add(label, _nameField);

        var ok = new Button { Text = "OK", IsDefault = true };
        ok.Accepted += (_, _) => { Canceled = false; RequestStop(); };
        var cancel = new Button { Text = "Cancel" };
        cancel.Accepted += (_, _) => { Canceled = true; RequestStop(); };
        AddButton(ok);
        AddButton(cancel);
    }

    /// <summary>True, если диалог закрыт через Cancel/Esc.</summary>
    public new bool Canceled { get; private set; } = true;

    protected override bool OnKeyDown(Key obj)
    {
        // Esc закрывает диалог с отменой.
        if (obj.KeyCode == Terminal.Gui.Drivers.KeyCode.Esc)
        {
            Canceled = true;
            RequestStop();
            obj.Handled = true;
            return true;
        }
        return base.OnKeyDown(obj);
    }
}
