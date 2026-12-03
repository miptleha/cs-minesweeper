// MainForm — главное окно «Сапёра» на SunnyUI.
// Компоненты пакета: UIForm (окно), UIButton (смайлик), UIPanel (поле),
// UILedDisplay (LED-счётчики мин и таймера). Меню — стандартный MenuStrip:
// в SunnyUI нет аналога MenuStrip (UINavBar — боковое дерево-навигация), см. TASK.md.
using System.Drawing.Drawing2D;
using MinesweeperCore.Abstractions;
using MinesweeperCore.Domain;
using MinesweeperCore.Engine;
using MinesweeperCore.Events;
using MinesweeperCore.Infrastructure;
using Sunny.UI;

namespace MinesweeperSunnyUI;

internal class MainForm : UIForm
{
    private readonly GameEngine _engine;
    private readonly JsonRecordStore _recordStore;

    private readonly TableLayoutPanel _topPanel;
    private readonly UIPanel _boardPanel;
    private readonly UILedDisplay _mineCounter;
    private readonly UILedDisplay _timerDisplay;
    private readonly UISymbolButton _smileyButton;
    private readonly System.Windows.Forms.Timer _timer;

    private CellPoint? _triggerCell;

    // Кэши отресемплиненных картинок: (имя, размер) -> Image. Ресемплинг один раз.
    private static readonly Dictionary<(string Name, int Size), Image> _imageCache = new();

    // Долгое нажатие (~0,5 с) — метка, как по ПКМ (тачпад/тачскрин).
    private readonly System.Windows.Forms.Timer _longPressTimer = new() { Interval = 500 };
    private CellPoint? _longPressCell;
    private bool _suppressNextMouseUp;

    private const string ControlsHelpText =
        "ЛКМ — открыть клетку; повторный ЛКМ по открытой цифре — аккорд (открыть соседей)." + "\n" +
        "ПКМ — метка: флаг → вопрос → пусто." + "\n" +
        "Ctrl+ЛКМ или долгое нажатие (~0,5 с) — то же, что ПКМ.";

    private float ScaleFactor => DeviceDpi / 96f;
    private int GetCellSize() => (int)(24 * ScaleFactor);

    public MainForm()
    {
        _recordStore = new JsonRecordStore();
        _engine = new GameEngine(new SystemRandomProvider(), _recordStore);

        Text = "Сапёр";
        ShowTitleIcon = true;

        // Окно не растягивается: размер подстраивается под поле, кнопок max/min нет.
        Resizable = false;
        MaximizeBox = false;
        MinimizeBox = false;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        StartPosition = FormStartPosition.CenterScreen;
        Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;

        // Верхняя панель: LED-счётчик мин | смайлик | LED-таймер.
        _topPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            ColumnCount = 3,
            RowCount = 1,
            BackColor = Color.White,
            Margin = new Padding(0),
            Padding = new Padding(0),
        };
        _topPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
        _topPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.34f));
        _topPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));

        // LED-экраны из пакета SunnyUI: CharCount = 3 цифры.
        _mineCounter = new UILedDisplay
        {
            CharCount = 3,
            Anchor = AnchorStyles.Left,
            BackColor = Color.Black,
        };
        _timerDisplay = new UILedDisplay
        {
            CharCount = 3,
            Anchor = AnchorStyles.Right,
            BackColor = Color.Black,
        };

        _smileyButton = new UISymbolButton
        {
            Cursor = Cursors.Hand,
            TabStop = false,
            Anchor = AnchorStyles.None,
            ShowTips = false,
        };
        _smileyButton.Click += (s, e) => StartGame(_engine.Settings);

        _topPanel.Controls.Add(_mineCounter, 0, 0);
        _topPanel.Controls.Add(_smileyButton, 1, 0);
        _topPanel.Controls.Add(_timerDisplay, 2, 0);

        // Поле — UIPanel с собственной отрисовкой (в пакете нет аналога «игрового поля»).
        _boardPanel = new UIPanel { Dock = DockStyle.Fill, Margin = new Padding(0), Padding = new Padding(0) };
        _boardPanel.Paint += BoardPanel_Paint;
        _boardPanel.MouseDown += BoardPanel_MouseDown;
        _boardPanel.MouseUp += BoardPanel_MouseUp;
        _boardPanel.MouseEnter += BoardPanel_MouseEnter;
        _boardPanel.MouseLeave += BoardPanel_MouseLeave;

        _longPressTimer.Tick += LongPressTimer_Tick;
        FormClosed += (s, e) => _longPressTimer.Dispose();

        // Меню: стандартный MenuStrip (в SunnyUI аналога нет — UINavBar это боковая навигация).
        var menu = new MenuStrip();
        var gameMenu = new ToolStripMenuItem("Игра");
        gameMenu.DropDownItems.Add("Новая игра", null, (s, e) => StartGame(_engine.Settings));
        gameMenu.DropDownItems.Add(new ToolStripSeparator());
        gameMenu.DropDownItems.Add("Новичок", null, (s, e) => StartGame(DifficultyPresets.Beginner));
        gameMenu.DropDownItems.Add("Любитель", null, (s, e) => StartGame(DifficultyPresets.Intermediate));
        gameMenu.DropDownItems.Add("Профессионал", null, (s, e) => StartGame(DifficultyPresets.Expert));
        gameMenu.DropDownItems.Add(new ToolStripSeparator());
        gameMenu.DropDownItems.Add("Выход", null, (s, e) => Close());

        var helpMenu = new ToolStripMenuItem("Справка");
        helpMenu.DropDownItems.Add("Лучшие результаты", null, (s, e) => new RecordsForm(_recordStore).ShowDialog(this));
        helpMenu.DropDownItems.Add(new ToolStripSeparator());
        helpMenu.DropDownItems.Add("Управление", null, (s, e) =>
            UIMessageBox.Show(ControlsHelpText, "Управление", UIStyle.Blue, UIMessageBoxButtons.OK, false));
        helpMenu.DropDownItems.Add(new ToolStripSeparator());
        helpMenu.DropDownItems.Add("О программе", null, (s, e) => new AboutForm().ShowDialog(this));

        menu.Items.Add(gameMenu);
        menu.Items.Add(helpMenu);
        MainMenuStrip = menu;

        Controls.Add(_boardPanel);
        Controls.Add(_topPanel);
        Controls.Add(menu);

        _engine.CellChanged += (s, e) => { _boardPanel.Invalidate(); UpdateMineCounter(); };
        _engine.CellsRevealed += (s, e) => _boardPanel.Invalidate();
        _engine.GameStateChanged += OnGameStateChanged;
        _engine.BoardGenerated += (s, e) => UpdateMineCounter();

        _timer = new System.Windows.Forms.Timer { Interval = 100 };
        _timer.Tick += (s, e) => UpdateTimer();
        _timer.Start();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        ApplyScale();
        StartGame(DifficultyPresets.Beginner);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        _imageCache.Clear(); // пересчёт ресемплинга при смене масштаба
        ApplyScale();
        StartGame(_engine.Settings);
    }

    private void ApplyScale()
    {
        float scale = ScaleFactor;

        _topPanel.Height = (int)(48 * scale);

        _mineCounter.Size = new Size((int)(72 * scale), (int)(32 * scale));
        _mineCounter.Margin = new Padding((int)(10 * scale), (int)(8 * scale), 0, 0);

        _timerDisplay.Size = new Size((int)(72 * scale), (int)(32 * scale));
        _timerDisplay.Margin = new Padding(0, (int)(8 * scale), (int)(10 * scale), 0);

        _smileyButton.Size = new Size((int)(32 * scale), (int)(32 * scale));
        _smileyButton.Margin = new Padding(0, (int)(8 * scale), 0, 0);
    }

    private void StartGame(GameSettings settings)
    {
        _triggerCell = null;
        StopLongPressTimer();
        _longPressCell = null;
        _suppressNextMouseUp = false;

        _engine.StartNewGame(settings);

        int cellSize = GetCellSize();
        int boardW = _engine.Width * cellSize;
        int boardH = _engine.Height * cellSize;
        int menuH = MainMenuStrip?.Height ?? 24;

        ClientSize = new Size(boardW, boardH + _topPanel.Height + menuH);

        SetSmiley("smiley");
        UpdateMineCounter();
        UpdateTimer();
        _boardPanel.Invalidate(true);
    }

    private void OnGameStateChanged(object? sender, GameStateChangedEventArgs e)
    {
        if (e.NewState == GameState.Won)
        {
            SetSmiley("smiley_win");
            if (_engine.Difficulty != DifficultyLevel.Custom)
            {
                // Ядро уже сохранило рекорд, если время попало в топ-5.
                bool isNewRecord = _engine.Records.Any(r =>
                    Math.Abs(r.TimeSeconds - _engine.Elapsed.TotalSeconds) < 0.1);

                if (isNewRecord)
                {
                    string name = "Игрок";
                    // Диалог ввода имени из пакета SunnyUI (UIInputDialog).
                    if (UIInputDialog.ShowInputStringDialog(
                            this, ref name, false, "Введите ваше имя:", false, 32))
                    {
                        _engine.PlayerName = name;
                        _recordStore.RenameRecord(
                            _engine.Difficulty, _engine.Elapsed.TotalSeconds, name);
                    }
                }
                new RecordsForm(_recordStore).ShowDialog(this);
            }
        }
        else if (e.NewState == GameState.Lost)
        {
            SetSmiley("smiley_lose");
            _triggerCell = e.TriggerCell?.Position;
        }

        UpdateMineCounter();
        UpdateTimer();
        _boardPanel.Invalidate();
    }

    private void SetSmiley(string name) =>
        _smileyButton.Image = GetImage(name, (int)(28 * ScaleFactor));

    private void BoardPanel_MouseDown(object? sender, MouseEventArgs e)
    {
        // ЛКМ: запоминаем клетку и запускаем таймер долгого нажатия.
        if (e.Button == MouseButtons.Left)
        {
            _longPressCell = ToCellPoint(e.X, e.Y);
            StartLongPressTimer();
        }

        // Смайлик «о» — при зажатии ЛКМ в любой точке поля (NotStarted/InProgress).
        if (e.Button == MouseButtons.Left && SmileyOhAllowed)
            SetSmiley("smiley_oh");
    }

    private void BoardPanel_MouseUp(object? sender, MouseEventArgs e)
    {
        StopLongPressTimer();

        // Long-press сработал — подавляем действие по отпусканию.
        if (_suppressNextMouseUp)
        {
            _suppressNextMouseUp = false;
            ResetSmileyForCurrentState();
            return;
        }

        if (e.Button == MouseButtons.Left)
        {
            ResetSmileyForCurrentState();

            var point = ToCellPoint(e.X, e.Y);
            if (!point.HasValue)
                return;

            if ((Control.ModifierKeys & Keys.Control) == Keys.Control)
            {
                // Ctrl+ЛКМ = метка (как ПКМ). По открытой клетке ядро игнорирует.
                _engine.CycleMark(point.Value);
            }
            else if (_engine.GetCell(point.Value).State == CellState.Opened)
            {
                // ЛКМ по открытой цифре — аккорд.
                _engine.Chord(point.Value);
            }
            else
            {
                _engine.OpenCell(point.Value);
            }

            UpdateMineCounter();
        }
        else if (e.Button == MouseButtons.Right)
        {
            var point = ToCellPoint(e.X, e.Y);
            if (!point.HasValue)
                return;

            _engine.CycleMark(point.Value);
            UpdateMineCounter();
        }
    }

    private bool SmileyOhAllowed =>
        _engine.State is GameState.InProgress or GameState.NotStarted;

    private void BoardPanel_MouseEnter(object? sender, EventArgs e)
    {
        // Зажатая ЛКМ при входе на поле — смайлик «о».
        if (Control.MouseButtons == MouseButtons.Left && SmileyOhAllowed)
            SetSmiley("smiley_oh");
    }

    private void BoardPanel_MouseLeave(object? sender, EventArgs e)
    {
        if (SmileyOhAllowed)
            SetSmiley("smiley");
    }

    // --- Долгое нажатие (~0,5 с) — метка, как по ПКМ ---

    private void StartLongPressTimer()
    {
        if (!_longPressTimer.Enabled)
            _longPressTimer.Start();
    }

    private void StopLongPressTimer() => _longPressTimer.Stop();

    private void LongPressTimer_Tick(object? sender, EventArgs e)
    {
        _longPressTimer.Stop();

        if (Control.MouseButtons != MouseButtons.Left)
            return;

        if (_longPressCell is not CellPoint cell)
            return;

        if (_engine.State == GameState.Won || _engine.State == GameState.Lost)
            return;

        _suppressNextMouseUp = true;
        ResetSmileyForCurrentState();
        _engine.CycleMark(cell);
        UpdateMineCounter();
    }

    private CellPoint? ToCellPoint(int x, int y)
    {
        int cellSize = GetCellSize();
        int cx = x / cellSize;
        int cy = y / cellSize;
        if (cx < 0 || cx >= _engine.Width || cy < 0 || cy >= _engine.Height)
            return null;
        return new CellPoint(cx, cy);
    }

    private void ResetSmileyForCurrentState()
    {
        SetSmiley(_engine.State switch
        {
            GameState.Won => "smiley_win",
            GameState.Lost => "smiley_lose",
            _ => "smiley"
        });
    }

    private void BoardPanel_Paint(object? sender, PaintEventArgs e)
    {
        int cellSize = GetCellSize();
        for (int x = 0; x < _engine.Width; x++)
            for (int y = 0; y < _engine.Height; y++)
            {
                var info = _engine.GetCell(new CellPoint(x, y));
                DrawCell(e.Graphics, new Rectangle(x * cellSize, y * cellSize, cellSize, cellSize), info);
            }
    }

    private void DrawCell(Graphics g, Rectangle rect, CellInfo info)
    {
        switch (info.State)
        {
            case CellState.Closed:
                // При Won ядро клетки не меняет — UI дорисовывает флаги на закрытых.
                g.DrawImage(GetImage("cell_closed", rect.Width), rect);
                if (_engine.State == GameState.Won)
                    g.DrawImage(GetImage("cell_flag", rect.Width), rect);
                break;
            case CellState.Flagged:
                g.DrawImage(GetImage("cell_closed", rect.Width), rect);
                g.DrawImage(GetImage("cell_flag", rect.Width), rect);
                break;
            case CellState.Question:
                g.DrawImage(GetImage("cell_closed", rect.Width), rect);
                g.DrawImage(GetImage("cell_question", rect.Width), rect);
                break;
            case CellState.WrongFlag:
                g.DrawImage(GetImage("cell_wrong_flag", rect.Width), rect);
                break;
            case CellState.Opened:
                if (info.Position == _triggerCell)
                {
                    g.DrawImage(GetImage("cell_exploded", rect.Width), rect);
                }
                else
                {
                    g.DrawImage(GetImage("cell_empty", rect.Width), rect);
                    if (info.Content == CellContent.Number && info.AdjacentMines is >= 1 and <= 8)
                        g.DrawImage(GetImage($"digit_{info.AdjacentMines}", rect.Width), rect);
                    else if (info.Content == CellContent.Mine)
                        g.DrawImage(GetImage("bomb", rect.Width), rect);
                }
                break;
        }
    }

    private void UpdateMineCounter()
    {
        int remaining = _engine.RemainingMines;
        // Отрицательное значение: минус и две цифры (третий слот — «-»).
        _mineCounter.Text = remaining < 0
            ? "-" + Math.Min(-remaining, 99).ToString("00")
            : remaining.ToString("000");
    }

    private void UpdateTimer()
    {
        int seconds = Math.Min((int)_engine.Elapsed.TotalSeconds, 999);
        _timerDisplay.Text = seconds.ToString("000");
    }

    /// <summary>
    /// Кэшированный ресемплинг: 64×64 → size, HighQualityBicubic (nearest запрещён).
    /// Пересчёт — только при смене размера (кэш по (имя, размер)).
    /// </summary>
    private static Image GetImage(string name, int size)
    {
        var key = (name, size);
        if (_imageCache.TryGetValue(key, out var cached))
            return cached;

        using var original = new Bitmap(new MemoryStream(Assets.GetPng(name)));
        var bmp = new Bitmap(size, size);
        using var g = Graphics.FromImage(bmp);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.DrawImage(original, 0, 0, size, size);

        _imageCache[key] = bmp;
        return bmp;
    }
}
