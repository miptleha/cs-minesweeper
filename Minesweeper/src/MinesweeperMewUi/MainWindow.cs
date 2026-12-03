using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MinesweeperCore.Abstractions;
using MinesweeperCore.Domain;
using MinesweeperCore.Engine;
using MinesweeperCore.Events;
using MinesweeperCore.Infrastructure;

namespace MinesweeperMewUi;

/// <summary>
/// Главное окно (роль Main). Fluent code-first разметка MewUI: MenuBar пакета
/// (клик пункта — Command через Commands-скоуп окна), TopPanel на Grid
/// (LED-счётчики из Image-цифр, смайлик-кнопка), Board — UniformGrid из
/// Image-клеток 24×24 вплотную. Тонкий слой над GameEngine.
/// </summary>
public sealed class MainWindow : Window
{
    private readonly GameEngine _engine;
    private readonly JsonRecordStore _recordStore;
    private readonly MewAssets _assets = new();

    // TopPanel: LED-счётчики и смайлик.
    private readonly Image _mineLed = new();
    private readonly Image _timerLed = new();
    private readonly Button _smileyButton = new();

    // Board: клетки-Image; индекс = y * Width + x.
    private UniformGrid _boardGrid = new() { Rows = 9, Columns = 9, Spacing = 0 };
    private readonly List<Image> _cells = new();

    private readonly DispatcherTimer _uiTimer;
    private readonly DispatcherTimer _longPressTimer;

    private CellPoint? _triggerCell;
    private CellPoint? _longPressCell;
    private bool _suppressNextMouseUp;

    private const string ControlsHelpText =
        "ЛКМ — открыть клетку; повторный ЛКМ по открытой цифре — аккорд (открыть соседей)." + "\n" +
        "ПКМ — метка: флаг → вопрос → пусто." + "\n" +
        "Ctrl+ЛКМ или долгое нажатие — то же, что ПКМ.";

    // Команды меню (MewUI: пункт меню кликается через Command + Commands-скоуп).
    private readonly Command _newGameCommand = new("minesweeper.newGame", "Новая игра", null);
    private readonly Command _beginnerCommand = new("minesweeper.beginner", "Новичок", null);
    private readonly Command _intermediateCommand = new("minesweeper.intermediate", "Любитель", null);
    private readonly Command _expertCommand = new("minesweeper.expert", "Профессионал", null);
    private readonly Command _exitCommand = new("minesweeper.exit", "Выход", null);
    private readonly Command _recordsCommand = new("minesweeper.records", "Лучшие результаты", null);
    private readonly Command _controlsCommand = new("minesweeper.controls", "Управление", null);
    private readonly Command _aboutCommand = new("minesweeper.about", "О программе", null);

    private double Scale => Dpi / 96.0;
    private int CellSize => MewAssets.Scale(24, Scale);
    private int LedW => MewAssets.Scale(72, Scale);
    private int LedH => MewAssets.Scale(32, Scale);
    private int LedDigitW => MewAssets.Scale(24, Scale);
    private int SmileySize => MewAssets.Scale(32, Scale);

    public MainWindow()
    {
        _recordStore = new JsonRecordStore();
        _engine = new GameEngine(new SystemRandomProvider(), _recordStore);

        // Меню пакета: MenuBar/Menu/MenuItem/MenuSeparator (docs/04 §Меню).
        var menuBar = new MenuBar();
        menuBar.Item(BuildGameItem());
        menuBar.Item(BuildHelpItem());

        // Обработчики команд меню: Commands-скоуп окна (идиома MewUI).
        Commands.Register(_newGameCommand, () => StartGame(_engine.Settings));
        Commands.Register(_beginnerCommand, () => StartGame(DifficultyPresets.Beginner));
        Commands.Register(_intermediateCommand, () => StartGame(DifficultyPresets.Intermediate));
        Commands.Register(_expertCommand, () => StartGame(DifficultyPresets.Expert));
        Commands.Register(_exitCommand, Close);
        Commands.Register(_recordsCommand, ShowRecords);
        Commands.Register(_controlsCommand, ShowControlsHelp);
        Commands.Register(_aboutCommand, ShowAbout);

        // TopPanel: 3 равных колонки — LED слева, смайлик по центру, LED справа.
        var topPanel = new Grid().Columns(3).Spacing(0).Padding(0);
        _mineLed.Left().Margin(MewAssets.Scale(10, Scale), MewAssets.Scale(8, Scale), 0, 0);
        _smileyButton.Center().Margin(0, MewAssets.Scale(8, Scale), 0, 0);
        _timerLed.Right().Margin(0, MewAssets.Scale(8, Scale), MewAssets.Scale(10, Scale), 0);
        topPanel.Add(_mineLed);
        topPanel.Add(_smileyButton);
        topPanel.Add(_timerLed);

        _smileyButton.Click += () => StartGame(_engine.Settings);

        // Board: клетки-Image в UniformGrid (вплотную, Spacing=0).
        _boardGrid = new UniformGrid { Rows = 9, Columns = 9, Spacing = 0 };

        // Обновление LED-таймера ~10 раз/с (docs/04 §TopPanel).
        _uiTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(100));
        _uiTimer.Tick += UpdateTimer;
        // Долгое нажатие (~0,5 с) — метка, как по ПКМ (§7 02-GAME-RULES).
        _longPressTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(500));
        _longPressTimer.Tick += LongPressTick;

        // Ввод: семантика MouseUp (docs/04 §Управление: клик — по отпусканию).
        _boardGrid.MouseDown += OnBoardMouseDown;
        _boardGrid.MouseUp += OnBoardMouseUp;
        _boardGrid.MouseLeave += OnBoardMouseLeave;

        // Window — ContentControl: содержимое — вертикальная компоновка.
        Content = new StackPanel { Orientation = Orientation.Vertical, Spacing = 0 }
            .Children(menuBar, topPanel, _boardGrid);

        // Подписки на события ядра (03-ARCHITECTURE).
        _engine.CellChanged += (_, _) => { InvalidateBoard(); UpdateMineCounter(); };
        _engine.CellsRevealed += (_, _) => InvalidateBoard();
        _engine.BoardGenerated += (_, _) => UpdateMineCounter();
        _engine.GameStateChanged += OnGameStateChanged;

        // Меню/панели имеют отступы; поле — вплотную (docs/04 §Размеры элементов).
        ApplyScale();

        // Реакция на смену DPI на лету (docs/04 §Системный масштаб).
        DpiChanged += (_, _) =>
        {
            ApplyScale();
            StartGame(_engine.Settings);
        };

        Loaded += () => StartGame(DifficultyPresets.Beginner);
        _uiTimer.Start();
    }

    // --- Меню ---

    /// <summary>Меню «Игра»: новая игра, уровни, выход.</summary>
    private MenuItem BuildGameItem()
    {
        var game = new Menu();
        game.Add(new MenuItem(_newGameCommand));
        game.Add(MenuSeparator.Instance);
        game.Add(new MenuItem(_beginnerCommand));
        game.Add(new MenuItem(_intermediateCommand));
        game.Add(new MenuItem(_expertCommand));
        game.Add(MenuSeparator.Instance);
        game.Add(new MenuItem(_exitCommand));
        return new MenuItem("Игра").Menu(game);
    }

    /// <summary>Меню «Справка»: рекорды, управление, о программе.</summary>
    private MenuItem BuildHelpItem()
    {
        var help = new Menu();
        help.Add(new MenuItem(_recordsCommand));
        help.Add(MenuSeparator.Instance);
        help.Add(new MenuItem(_controlsCommand));
        help.Add(MenuSeparator.Instance);
        help.Add(new MenuItem(_aboutCommand));
        return new MenuItem("Справка").Menu(help);
    }

    // --- Компоновка и масштаб ---

    /// <summary>Пересчитывает размеры LED/смайлика/клеток.</summary>
    private void ApplyScale()
    {
        _mineLed.Width = LedW;
        _mineLed.Height = LedH;
        _timerLed.Width = LedW;
        _timerLed.Height = LedH;
        _smileyButton.Width = SmileySize;
        _smileyButton.Height = SmileySize;
    }

    // --- Игровой цикл ---

    private void StartGame(GameSettings settings)
    {
        _triggerCell = null;
        _longPressCell = null;
        _suppressNextMouseUp = false;

        _engine.StartNewGame(settings);
        RebuildBoard();
        ResizeWindow();
        SetSmiley("smiley");
        UpdateMineCounter();
        UpdateTimer();
        InvalidateBoard();
    }

    /// <summary>Пересоздаёт сетку клеток под текущие размеры поля.</summary>
    private void RebuildBoard()
    {
        _cells.Clear();
        for (int y = 0; y < _engine.Height; y++)
        {
            for (int x = 0; x < _engine.Width; x++)
            {
                var cell = new Image { StretchMode = Stretch.None };
                _cells.Add(cell);
            }
        }

        _boardGrid.Clear();
        _boardGrid.Rows = _engine.Height;
        _boardGrid.Columns = _engine.Width;
        foreach (var cell in _cells)
            _boardGrid.Add(cell);
    }

    /// <summary>Размер окна подстраивается под поле (docs/04 §Размер окна).</summary>
    private void ResizeWindow()
    {
        int cell = CellSize;
        int boardW = _engine.Width * cell;
        int boardH = _engine.Height * cell;
        // Оставляем место на MenuBar (~24) и TopPanel (~48 при 96 DPI).
        int chrome = MewAssets.Scale(24 + 48, Scale);
        this.Fixed(boardW, boardH + chrome);
    }

    // --- События ядра ---

    private void OnGameStateChanged(object? sender, GameStateChangedEventArgs e)
    {
        if (e.NewState == GameState.Won)
        {
            SetSmiley("smiley_win");
            if (_engine.Difficulty != DifficultyLevel.Custom)
            {
                // Попал ли игрок в топ-5 (ядро уже сохранило рекорд, если попал).
                bool isNewRecord = _engine.Records.Any(r => Math.Abs(r.TimeSeconds - _engine.Elapsed.TotalSeconds) < 0.1);
                if (isNewRecord && ShowNamePrompt() is { } name)
                {
                    _engine.PlayerName = name;
                    _recordStore.RenameRecord(_engine.Difficulty, _engine.Elapsed.TotalSeconds, name);
                }
                ShowRecords();
            }
        }
        else if (e.NewState == GameState.Lost)
        {
            SetSmiley("smiley_lose");
            _triggerCell = e.TriggerCell?.Position;
        }

        UpdateMineCounter();
        UpdateTimer();
        InvalidateBoard();
    }

    // --- Ввод ---

    private void OnBoardMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButton.Left)
            return;

        var point = ToCellPoint(e);
        _longPressCell = point;
        _longPressTimer.Start();

        // Смайлик «о» — при ЛКМ по полю в активных состояниях
        // (docs/04 §Смайлик: над закрытыми и открытыми цифрами).
        if (_engine.State is GameState.InProgress or GameState.NotStarted)
            SetSmiley("smiley_oh");
    }

    private void OnBoardMouseUp(MouseEventArgs e)
    {
        _longPressTimer.Stop();

        // Сработал long-press (метка уже поставлена) — подавляем действие.
        if (_suppressNextMouseUp)
        {
            _suppressNextMouseUp = false;
            ResetSmileyForCurrentState();
            return;
        }

        var point = ToCellPoint(e);
        if (point is not { } cell)
        {
            if (e.Button == MouseButton.Left)
                ResetSmileyForCurrentState();
            return;
        }

        if (e.Button == MouseButton.Left)
        {
            ResetSmileyForCurrentState();

            if (e.ControlKey)
            {
                // Ctrl+ЛКМ = то же, что ПКМ (метка). По открытой клетке ядро игнорирует.
                _engine.CycleMark(cell);
            }
            else if (_engine.GetCell(cell).State == CellState.Opened)
            {
                // ЛКМ по открытой цифре — аккорд (§8).
                _engine.Chord(cell);
            }
            else
            {
                // Обычный клик — открыть клетку (§6).
                _engine.OpenCell(cell);
            }
        }
        else if (e.Button == MouseButton.Right)
        {
            // ПКМ: метка (флаг → вопрос → пусто) (§7).
            _engine.CycleMark(cell);
        }
    }

    private void OnBoardMouseLeave()
    {
        // Уход курсора за пределы поля — сброс «о» (docs/04 §Смайлик).
        if (_engine.State is GameState.InProgress or GameState.NotStarted)
            SetSmiley("smiley");
    }

    private void LongPressTick()
    {
        _longPressTimer.Stop();

        if (_longPressCell is not { } cell)
            return;

        if (_engine.State is GameState.Won or GameState.Lost)
            return;

        // Долгое нажатие сработало — подавляем последующий MouseUp.
        _suppressNextMouseUp = true;
        ResetSmileyForCurrentState();
        _engine.CycleMark(cell);
        UpdateMineCounter();
    }

    private CellPoint? ToCellPoint(MouseEventArgs e)
    {
        // Позиция относительно сетки поля.
        var local = e.GetPosition(_boardGrid);
        int cx = (int)(local.X / CellSize);
        int cy = (int)(local.Y / CellSize);
        if (cx < 0 || cx >= _engine.Width || cy < 0 || cy >= _engine.Height)
            return null;
        return new CellPoint(cx, cy);
    }

    // --- Отрисовка (клетки/LED/смайлик) ---

    /// <summary>Полная перерисовка поля по CellInfo (§18 ассеты).</summary>
    private void InvalidateBoard()
    {
        int cell = CellSize;
        for (int y = 0; y < _engine.Height; y++)
        {
            for (int x = 0; x < _engine.Width; x++)
            {
                var info = _engine.GetCell(new CellPoint(x, y));
                _cells[y * _engine.Width + x].Source = RenderCell(info, cell);
            }
        }

        // При Won ядро клетки не меняет: UI дорисовывает флаги на оставшиеся
        // закрытые клетки (docs/04 §Board — гарантированно мины).
        if (_engine.State == GameState.Won)
        {
            for (int y = 0; y < _engine.Height; y++)
            {
                for (int x = 0; x < _engine.Width; x++)
                {
                    if (_engine.GetCell(new CellPoint(x, y)).State == CellState.Opened)
                        continue;
                    _cells[y * _engine.Width + x].Source = RenderCell(new CellInfo(
                        new CellPoint(x, y), CellState.Flagged, CellContent.Empty, 0), cell);
                }
            }
        }
    }

    /// <summary>Ассеты для состояния клетки (§18 02-GAME-RULES.md).</summary>
    private ImageSource RenderCell(CellInfo info, int size)
    {
        switch (info.State)
        {
            case CellState.Closed:
                return _assets.Get("cell_closed", size, size);
            case CellState.Flagged:
                return _assets.Compose("cell_closed", "cell_flag", size, size);
            case CellState.Question:
                return _assets.Compose("cell_closed", "cell_question", size, size);
            case CellState.WrongFlag:
                return _assets.Get("cell_wrong_flag", size, size);
            case CellState.Opened:
            default:
                if (info.Position == _triggerCell)
                    return _assets.Get("cell_exploded", size, size);
                if (info.Content == CellContent.Number && info.AdjacentMines is >= 1 and <= 8)
                    return _assets.Compose("cell_empty", $"digit_{info.AdjacentMines}", size, size);
                if (info.Content == CellContent.Mine)
                    return _assets.Compose("cell_empty", "bomb", size, size);
                return _assets.Get("cell_empty", size, size);
        }
    }

    // --- LED-счётчики ---

    /// <summary>Счётчик мин: >=0 — 3 цифры; &lt;0 — минус + 2 цифры (docs/04 §TopPanel).</summary>
    private void UpdateMineCounter()
        => _mineLed.Source = RenderLed(_engine.RemainingMines, allowMinus: true);

    private void UpdateTimer()
        => _timerLed.Source = RenderLed(Math.Min((int)_engine.Elapsed.TotalSeconds, 999), allowMinus: false);

    /// <summary>LED из цифр timer_N (+minus при отрицательном значении).</summary>
    private ImageSource RenderLed(int value, bool allowMinus)
    {
        int w = LedDigitW, h = LedH;

        if (value >= 0 || !allowMinus)
        {
            string s = Math.Clamp(value, 0, 999).ToString().PadLeft(3, '0');
            return _assets.ComposeRow(
                new[] { $"timer_{s[0]}", $"timer_{s[1]}", $"timer_{s[2]}" }, w, h);
        }

        // Отрицательный: минус занимает одну позицию + 2 цифры |value|.
        string abs = Math.Abs(value).ToString().PadLeft(2, '0');
        return _assets.ComposeRow(
            new[] { "minus", $"timer_{abs[0]}", $"timer_{abs[1]}" }, w, h);
    }

    // --- Смайлик ---

    private void SetSmiley(string name)
    {
        var smiley = new Image { StretchMode = Stretch.None };
        smiley.Source = _assets.Get(name, SmileySize, SmileySize);
        smiley.Width = SmileySize;
        smiley.Height = SmileySize;
        _smileyButton.Content = smiley;
    }

    private void ResetSmileyForCurrentState()
        => SetSmiley(_engine.State switch
        {
            GameState.Won => "smiley_win",
            GameState.Lost => "smiley_lose",
            _ => "smiley"
        });

    // --- Диалоги (Records/About/NamePrompt/Управление) ---

    private void ShowRecords()
    {
        var window = RecordsWindow.Create(_recordStore, this);
        ShowDialog(window);
    }

    private void ShowAbout()
    {
        var window = AboutWindow.Create(this, _assets, Scale);
        ShowDialog(window);
    }

    private void ShowControlsHelp()
        => MessageBox.Notify(ControlsHelpText, PromptIconKind.Info, "Управление", this);

    /// <summary>NamePrompt: возвращает имя или null при отмене.</summary>
    private string? ShowNamePrompt()
        => NamePromptWindow.ShowModal(this, Scale);
}
