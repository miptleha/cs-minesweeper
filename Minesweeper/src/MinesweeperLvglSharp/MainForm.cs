using System.Diagnostics;
using LVGLSharp.Drawing;
using LVGLSharp.Forms;
using MinesweeperCore.Abstractions;
using MinesweeperCore.Domain;
using MinesweeperCore.Engine;
using MinesweeperCore.Events;
using MinesweeperCore.Infrastructure;

namespace MinesweeperLvglSharp;

/// <summary>
/// Главное окно: LVGLSharp.Forms — WinForms-модель поверх LVGL.
/// Меню — своя строка из кнопок + выпадающие ContextMenuStrip/ToolStripMenuItem
/// (MenuStrip в пакете нет); поле — PictureBox-клетки 24×24 вплотную
/// (графического Paint-канваса у пакета нет: PaintEventArgs пустой);
/// смайлик — PictureBox с Click (кнопки с картинкой в пакете нет).
/// Вся игровая логика — в GameEngine.
/// </summary>
internal class MainForm : Form
{
    private const int CellSize = 24;
    private const int MenuBarHeight = 28;
    private const int TopPanelHeight = 48;
    private const int SmileyBox = 32;

    private readonly GameEngine _engine;
    private readonly IRecordStore _recordStore;

    private readonly Panel _menuBar = new();
    private readonly Panel _topPanel = new();
    private readonly Panel _boardPanel = new();
    private readonly Panel _mineLed = new();
    private readonly Panel _timerLed = new();
    private readonly PictureBox _smiley = new();
    private readonly PictureBox[] _mineDigits = new PictureBox[3];
    private readonly PictureBox[] _timerDigits = new PictureBox[3];
    private PictureBox[,] _cells = new PictureBox[0, 0];

    private CellPoint? _triggerCell;

    // Долгое нажатие (~0,5 с) — метка, как по ПКМ (тачпад/тачскрин).
    private readonly Stopwatch _leftDownWatch = new();
    private CellPoint? _leftDownCell;
    private bool _longPressFired;

    // Тик LED-таймера (обновляем не чаще, чем раз в 100 мс).
    private readonly Stopwatch _ledWatch = new();
    private long _lastLedTick;

    // Открытый диалог-оверлей (Esc закрывает верхний).
    private Panel? _activeDialog;

    // Запрошенный при смене уровня размер окна (окно пересоздаётся —
    // нативное окно пакета не меняет размер после создания).
    public GameSettings? NextSettings { get; private set; }

    private const string ControlsHelpLine1 =
        "ЛКМ — открыть клетку; повторный ЛКМ по открытой цифре — аккорд (открыть соседей).";
    private const string ControlsHelpLine2 = "ПКМ — метка: флаг → вопрос → пусто.";
    private const string ControlsHelpLine3 = "Ctrl+ЛКМ или долгое нажатие (~0,5 с) — то же, что ПКМ.";

    public MainForm(GameSettings settings)
    {
        _recordStore = new JsonRecordStore();
        _engine = new GameEngine(new SystemRandomProvider(), _recordStore);

        Text = "Сапёр";
        FormBorderStyle = FormBorderStyle.FixedSingle;

        _engine.CellChanged += (s, e) => { UpdateCell(e.Change.Position); UpdateMineLed(); };
        _engine.CellsRevealed += (s, e) =>
        {
            foreach (var info in e.CellInfos)
                UpdateCell(info.Position);
        };
        _engine.GameStateChanged += OnGameStateChanged;
        _engine.BoardGenerated += (s, e) => UpdateMineLed();

        BuildMenu(settings);
        BuildTopPanel(settings);
        BuildBoard();

        KeyDown += OnKeyDown;

        _ledWatch.Start();
        StartGame(settings);
    }

    /// <summary>Кадровая итерация цикла: LED-таймер и проверка долгого нажатия.</summary>
    protected override void OnMessageLoopIteration()
    {
        base.OnMessageLoopIteration();

        if (_ledWatch.ElapsedMilliseconds - _lastLedTick >= 100)
        {
            _lastLedTick = _ledWatch.ElapsedMilliseconds;
            UpdateTimerLed();
        }

        // Долгое нажатие: ЛКМ всё ещё зажата и прошло ~0,5 с.
        if (!_longPressFired
            && _leftDownCell is CellPoint cell
            && _leftDownWatch.IsRunning
            && _leftDownWatch.ElapsedMilliseconds >= 500
            && _engine.State is GameState.InProgress or GameState.NotStarted)
        {
            _longPressFired = true;
            ResetSmiley();
            _engine.CycleMark(cell);
            UpdateMineLed();
        }
    }

    // --- Построение UI ---

    /// <summary>Строка меню: кнопки «Игра»/«Справка» открывают ContextMenuStrip.</summary>
    private void BuildMenu(GameSettings settings)
    {
        int boardW = settings.Width * CellSize;
        _menuBar.Location = new Point(0, 0);
        _menuBar.Size = new Size(boardW, MenuBarHeight);
        _menuBar.BackColor = Color.FromArgb(240, 240, 240);

        var gameMenu = new ContextMenuStrip();
        gameMenu.Items.Add(new ToolStripMenuItem("Новая игра", (s, e) => StartGame(_engine.Settings)));
        gameMenu.Items.Add(ToolStripMenuItem.CreateSeparator());
        gameMenu.Items.Add(new ToolStripMenuItem("Новичок", (s, e) => ChangeLevel(DifficultyPresets.Beginner)));
        gameMenu.Items.Add(new ToolStripMenuItem("Любитель", (s, e) => ChangeLevel(DifficultyPresets.Intermediate)));
        gameMenu.Items.Add(new ToolStripMenuItem("Профессионал", (s, e) => ChangeLevel(DifficultyPresets.Expert)));
        gameMenu.Items.Add(ToolStripMenuItem.CreateSeparator());
        gameMenu.Items.Add(new ToolStripMenuItem("Выход", (s, e) => Close()));

        var helpMenu = new ContextMenuStrip();
        helpMenu.Items.Add(new ToolStripMenuItem("Лучшие результаты", (s, e) => Dialogs.ShowRecords(this, _recordStore)));
        helpMenu.Items.Add(ToolStripMenuItem.CreateSeparator());
        helpMenu.Items.Add(new ToolStripMenuItem("Управление", (s, e) => Dialogs.ShowControls(this)));
        helpMenu.Items.Add(ToolStripMenuItem.CreateSeparator());
        helpMenu.Items.Add(new ToolStripMenuItem("О программе", (s, e) => Dialogs.ShowAbout(this)));

        // Позиции задаём до добавления: пакет применяет Location при создании
        // LVGL-объекта (паттерн демо пакета).
        _menuBar.Controls.Add(MenuButton("Игра", new Point(0, 2), () => gameMenu.Show(this, 0, MenuBarHeight)));
        _menuBar.Controls.Add(MenuButton("Справка", new Point(60, 2), () => helpMenu.Show(this, 60, MenuBarHeight)));

        Controls.Add(_menuBar);
    }

    private Button MenuButton(string text, Point location, Action onClick)
    {
        var button = new Button
        {
            Text = text,
            Size = new Size(58, 24),
            Location = location,
            UseVisualStyleBackColor = true
        };
        button.Click += (s, e) => onClick();
        return button;
    }

    /// <summary>Верхняя панель: LED-счётчик мин | смайлик | LED-таймер.</summary>
    private void BuildTopPanel(GameSettings settings)
    {
        // Размер поля фиксирован на время жизни окна (смена уровня пересоздаёт окно),
        // поэтому позиции задаём до добавления контролов: пакет применяет
        // Location/Size при создании LVGL-объектов, а демо пакета используют
        // абсолютные координаты.
        int boardW = settings.Width * CellSize;
        _topPanel.Location = new Point(0, MenuBarHeight);
        _topPanel.Size = new Size(boardW, TopPanelHeight);
        _topPanel.BackColor = Color.FromArgb(192, 192, 192);

        _mineLed.Size = new Size(72, 32);
        _mineLed.Location = new Point(10, 8);
        _mineLed.BackColor = Color.FromArgb(0, 0, 0);
        _timerLed.Size = new Size(72, 32);
        _timerLed.Location = new Point(boardW - 82, 8);
        _timerLed.BackColor = Color.FromArgb(0, 0, 0);

        for (int i = 0; i < 3; i++)
        {
            _mineDigits[i] = LedDigitBox(i);
            _mineLed.Controls.Add(_mineDigits[i]);
            _timerDigits[i] = LedDigitBox(i);
            _timerLed.Controls.Add(_timerDigits[i]);
        }

        _smiley.Size = new Size(SmileyBox, SmileyBox);
        _smiley.Location = new Point((boardW - SmileyBox) / 2, 8);
        _smiley.SizeMode = PictureBoxSizeMode.Zoom;
        _smiley.BackColor = Color.FromArgb(192, 192, 192);
        _smiley.Click += (s, e) => StartGame(_engine.Settings);

        _topPanel.Controls.Add(_mineLed);
        _topPanel.Controls.Add(_smiley);
        _topPanel.Controls.Add(_timerLed);

        Controls.Add(_topPanel);
    }

    private PictureBox LedDigitBox(int index)
    {
        return new PictureBox
        {
            Size = new Size(24, 32),
            Location = new Point(index * 24, 0),
            BackColor = Color.FromArgb(0, 0, 0)
        };
    }

    private void BuildBoard()
    {
        _boardPanel.BackColor = Color.FromArgb(192, 192, 192);
        _boardPanel.Location = new Point(0, MenuBarHeight + TopPanelHeight);
        _boardPanel.MouseLeave += (s, e) =>
        {
            _leftDownCell = null;
            if (_engine.State is GameState.InProgress or GameState.NotStarted)
                SetSmiley("smiley");
        };
        Controls.Add(_boardPanel);
    }

    // --- Игровой цикл ---

    private void StartGame(GameSettings settings)
    {
        _triggerCell = null;
        _leftDownCell = null;
        _longPressFired = false;
        _engine.StartNewGame(settings);

        // Размер окна подстраивается под поле.
        int boardW = _engine.Width * CellSize;
        int boardH = _engine.Height * CellSize;
        ClientSize = new Size(boardW, boardH + MenuBarHeight + TopPanelHeight);
        _boardPanel.Size = new Size(boardW, boardH);

        // Пересборка поля: клетки 24×24 вплотную.
        _boardPanel.Controls.Clear();
        _cells = new PictureBox[_engine.Width, _engine.Height];
        for (int y = 0; y < _engine.Height; y++)
            for (int x = 0; x < _engine.Width; x++)
            {
                var box = new PictureBox
                {
                    Size = new Size(CellSize, CellSize),
                    Location = new Point(x * CellSize, y * CellSize),
                    Image = CellImageFor(_engine.GetCell(new CellPoint(x, y)))
                };
                // Делегаты событий пакета объявлены с базовым EventArgs —
                // конкретный MouseEventArgs получаем приведением.
                box.MouseDown += (s, e) => OnCellMouseDown(x, y, (MouseEventArgs)e);
                box.MouseUp += (s, e) => OnCellMouseUp(x, y, (MouseEventArgs)e);
                _cells[x, y] = box;
                _boardPanel.Controls.Add(box);
            }

        SetSmiley("smiley");
        UpdateMineLed();
        UpdateTimerLed();
    }

    /// <summary>
    /// Смена уровня: нативное окно пакета не меняет размер после создания,
    /// поэтому закрываем окно с запомненными настройками — Program пересоздаёт его.
    /// </summary>
    private void ChangeLevel(GameSettings settings)
    {
        if (settings == _engine.Settings)
        {
            StartGame(settings);
            return;
        }

        NextSettings = settings;
        Close();
    }

    private void OnGameStateChanged(object? sender, GameStateChangedEventArgs e)
    {
        if (e.NewState == GameState.Won)
        {
            SetSmiley("smiley_win");

            // Перерисовка поля: на закрытые клетки — флаги (§17.1).
            for (int x = 0; x < _engine.Width; x++)
                for (int y = 0; y < _engine.Height; y++)
                    UpdateCell(new CellPoint(x, y));

            if (_engine.Difficulty != DifficultyLevel.Custom)
            {
                bool isNewRecord = _engine.Records.Any(r => Math.Abs(r.TimeSeconds - _engine.Elapsed.TotalSeconds) < 0.1);
                if (isNewRecord)
                {
                    Dialogs.ShowNamePrompt(this, name =>
                    {
                        _engine.PlayerName = name;
                        if (_recordStore is JsonRecordStore jsonStore)
                            jsonStore.RenameRecord(_engine.Difficulty, _engine.Elapsed.TotalSeconds, name);
                        Dialogs.ShowRecords(this, _recordStore);
                    });
                    return;
                }

                Dialogs.ShowRecords(this, _recordStore);
            }
        }
        else if (e.NewState == GameState.Lost)
        {
            SetSmiley("smiley_lose");
            _triggerCell = e.TriggerCell?.Position;

            for (int x = 0; x < _engine.Width; x++)
                for (int y = 0; y < _engine.Height; y++)
                    UpdateCell(new CellPoint(x, y));
        }

        UpdateMineLed();
        UpdateTimerLed();
    }

    private void UpdateCell(CellPoint position)
        => _cells[position.X, position.Y].Image = CellImageFor(_engine.GetCell(position));

    /// <summary>Имена состояния клетки по таблице §18 docs/02-GAME-RULES.md.</summary>
    private LVGLSharp.Drawing.Image CellImageFor(CellInfo info)
    {
        // Победа: ядро клетки не меняет — все оставшиеся закрытые гарантированно мины.
        if (_engine.State == GameState.Won
            && info.State is CellState.Closed or CellState.Flagged or CellState.Question)
            return LvglAssets.CellImage("win_flag", "cell_closed", "cell_flag");

        return info.State switch
        {
            CellState.Closed => LvglAssets.CellImage("closed", "cell_closed"),
            CellState.Flagged => LvglAssets.CellImage("flag", "cell_closed", "cell_flag"),
            CellState.Question => LvglAssets.CellImage("question", "cell_closed", "cell_question"),
            CellState.WrongFlag => LvglAssets.CellImage("wrong", "cell_wrong_flag"),
            CellState.Opened when info.Position == _triggerCell
                => LvglAssets.CellImage("exploded", "cell_exploded"),
            CellState.Opened when info.Content == CellContent.Mine
                => LvglAssets.CellImage("mine", "cell_empty", "bomb"),
            CellState.Opened when info.Content == CellContent.Number
                => LvglAssets.CellImage($"d{info.AdjacentMines}", "cell_empty", $"digit_{info.AdjacentMines}"),
            _ => LvglAssets.CellImage("empty", "cell_empty")
        };
    }

    // --- Ввод ---

    private void OnCellMouseDown(int x, int y, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left)
            return;

        _leftDownCell = new CellPoint(x, y);
        _leftDownWatch.Restart();
        _longPressFired = false;

        // Смайлик «о» — пока ЛКМ зажата над полем.
        if (_engine.GetCell(new CellPoint(x, y)).State != CellState.Opened)
            SetSmiley("smiley_oh");
    }

    private void OnCellMouseUp(int x, int y, MouseEventArgs e)
    {
        _leftDownCell = null;
        _leftDownWatch.Reset();

        // После сработавшего долгого нажатия отпускание подавляется.
        if (e.Button == MouseButtons.Left && _longPressFired)
        {
            _longPressFired = false;
            ResetSmiley();
            return;
        }

        var point = new CellPoint(x, y);

        if (e.Button == MouseButtons.Left)
        {
            ResetSmiley();

            if ((Control.ModifierKeys & Keys.Control) == Keys.Control)
            {
                // Ctrl+ЛКМ = то же, что ПКМ (метка). По открытой клетке ядро игнорирует.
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

            UpdateMineLed();
        }
        else if (e.Button == MouseButtons.Right)
        {
            // ПКМ: метка (флаг → вопрос → пусто).
            _engine.CycleMark(point);
            UpdateMineLed();
        }
    }

    private void OnKeyDown(object? sender, EventArgs e)
    {
        // Esc закрывает открытый диалог-оверлей.
        if (e is KeyEventArgs key && key.KeyCode == Keys.Escape && _activeDialog != null)
        {
            Controls.Remove(_activeDialog);
            _activeDialog = null;
        }
    }

    // --- LED и смайлик ---

    internal void RegisterDialog(Panel dialog) => _activeDialog = dialog;

    internal void CloseDialog(Panel dialog)
    {
        Controls.Remove(dialog);
        if (ReferenceEquals(_activeDialog, dialog))
            _activeDialog = null;
    }

    private void SetSmiley(string name) => _smiley.Image = LvglAssets.Smiley(name);

    private void ResetSmiley() => SetSmiley(_engine.State switch
    {
        GameState.Won => "smiley_win",
        GameState.Lost => "smiley_lose",
        _ => "smiley"
    });

    private void UpdateMineLed()
    {
        int remaining = _engine.RemainingMines;

        if (remaining >= 0)
        {
            var s = Math.Clamp(remaining, 0, 999).ToString("D3");
            for (int i = 0; i < 3; i++)
                _mineDigits[i].Image = LvglAssets.Digit(s[i] - '0');
        }
        else
        {
            // Отрицательный счётчик: минус занимает одну позицию.
            var s = Math.Min(Math.Abs(remaining), 99).ToString("D2");
            _mineDigits[0].Image = LvglAssets.Minus();
            _mineDigits[1].Image = LvglAssets.Digit(s[0] - '0');
            _mineDigits[2].Image = LvglAssets.Digit(s[1] - '0');
        }
    }

    private void UpdateTimerLed()
    {
        int seconds = Math.Min((int)_engine.Elapsed.TotalSeconds, 999);
        var s = seconds.ToString("D3");
        for (int i = 0; i < 3; i++)
            _timerDigits[i].Image = LvglAssets.Digit(s[i] - '0');
    }
}
