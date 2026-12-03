using Krypton.Toolkit;
using System.Drawing.Drawing2D;
using MinesweeperCore.Abstractions;
using MinesweeperCore.Domain;
using MinesweeperCore.Engine;
using MinesweeperCore.Events;
using MinesweeperCore.Infrastructure;

namespace MinesweeperKrypton;

/// <summary>
/// Главное окно: хром и кнопка — Krypton.Toolkit (KryptonForm, KryptonButton),
/// меню — MenuStrip с пунктами KryptonToolStripMenuItem (фирменный способ пакета),
/// верхняя панель — KryptonTableLayoutPanel, LED — KryptonPictureBox,
/// поле — KryptonPanel с отрисовкой (аналога «холста» в пакете нет).
/// Вся игровая логика — в GameEngine; UI только рисует и маппит ввод.
/// </summary>
public class MainForm : KryptonForm
{
    private readonly GameEngine _engine;
    private readonly IRecordStore _recordStore;

    private readonly KryptonTableLayoutPanel _topPanel;
    private readonly BoardPanel _boardPanel;
    private readonly KryptonPictureBox _mineCounter;
    private readonly KryptonPictureBox _timerDisplay;
    private readonly KryptonButton _smileyButton;
    private readonly System.Windows.Forms.Timer _timer;

    private CellPoint? _triggerCell;

    // Кэш ресемплинга: (имя, ширина, высота) -> готовая картинка.
    // Ресемплинг выполняется один раз на размер, а не каждый кадр.
    private static readonly Dictionary<(string Name, int W, int H), Image> _imageCache = new();

    // Подавление MouseUp после сработавшего долгого нажатия.
    private bool _suppressNextMouseUp = false;

    // Долгое нажатие (~0,5 с) — метка, как по ПКМ (тачпад/тачскрин).
    private readonly System.Windows.Forms.Timer _longPressTimer = new() { Interval = 500 };
    private CellPoint? _longPressCell = null;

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

        // Отключаем авто-масштабирование WinForms — все размеры считаем вручную по DPI.
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;

        _topPanel = new KryptonTableLayoutPanel
        {
            Dock = DockStyle.Top,
            ColumnCount = 3,
            RowCount = 1,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        _topPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
        _topPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.34f));
        _topPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));

        _mineCounter = new KryptonPictureBox
        {
            SizeMode = PictureBoxSizeMode.CenterImage,
            BackColor = Color.Black,
            Anchor = AnchorStyles.Left
        };

        _timerDisplay = new KryptonPictureBox
        {
            SizeMode = PictureBoxSizeMode.CenterImage,
            BackColor = Color.Black,
            Anchor = AnchorStyles.Right
        };

        _smileyButton = new KryptonButton
        {
            Anchor = AnchorStyles.None,
            Cursor = Cursors.Hand,
            TabStop = false
        };
        _smileyButton.Values.Text = string.Empty;
        _smileyButton.Click += (s, e) => StartGame(_engine.Settings);

        _topPanel.Controls.Add(_mineCounter, 0, 0);
        _topPanel.Controls.Add(_smileyButton, 1, 0);
        _topPanel.Controls.Add(_timerDisplay, 2, 0);

        _boardPanel = new BoardPanel { Dock = DockStyle.Fill };
        // Рисуем клетки поверх отрисовки вида Krypton (см. комментарий в BoardPanel).
        _boardPanel.PaintAbove += BoardPanel_Paint;
        _boardPanel.MouseDown += BoardPanel_MouseDown;
        _boardPanel.MouseUp += BoardPanel_MouseUp;
        _boardPanel.MouseEnter += BoardPanel_MouseEnter;
        _boardPanel.MouseLeave += BoardPanel_MouseLeave;

        // Долгое нажатие (~0,5 с) — метка, как по ПКМ (тачпад/тачскрин).
        _longPressTimer.Tick += LongPressTimer_Tick;
        FormClosed += (s, e) => _longPressTimer.Dispose();

        // Меню: MenuStrip с пунктами KryptonToolStripMenuItem — идиома пакета
        // (KryptonContextMenu предназначен для контекстных меню, не для строки меню).
        var menu = new MenuStrip();
        var gameMenu = new KryptonToolStripMenuItem { Text = "Игра" };
        var newGameItem = new KryptonToolStripMenuItem { Text = "Новая игра" };
        newGameItem.Click += (s, e) => StartGame(_engine.Settings);
        gameMenu.DropDownItems.Add(newGameItem);
        gameMenu.DropDownItems.Add(new ToolStripSeparator());
        var beginnerItem = new KryptonToolStripMenuItem { Text = "Новичок" };
        beginnerItem.Click += (s, e) => StartGame(DifficultyPresets.Beginner);
        var intermediateItem = new KryptonToolStripMenuItem { Text = "Любитель" };
        intermediateItem.Click += (s, e) => StartGame(DifficultyPresets.Intermediate);
        var expertItem = new KryptonToolStripMenuItem { Text = "Профессионал" };
        expertItem.Click += (s, e) => StartGame(DifficultyPresets.Expert);
        gameMenu.DropDownItems.AddRange(new ToolStripItem[] { beginnerItem, intermediateItem, expertItem });
        gameMenu.DropDownItems.Add(new ToolStripSeparator());
        var exitItem = new KryptonToolStripMenuItem { Text = "Выход" };
        exitItem.Click += (s, e) => Close();
        gameMenu.DropDownItems.Add(exitItem);

        var helpMenu = new KryptonToolStripMenuItem { Text = "Справка" };
        var recordsItem = new KryptonToolStripMenuItem { Text = "Лучшие результаты" };
        recordsItem.Click += (s, e) => new RecordsForm(_recordStore).ShowDialog(this);
        var controlsItem = new KryptonToolStripMenuItem { Text = "Управление" };
        controlsItem.Click += (s, e) => KryptonMessageBox.Show(this, ControlsHelpText, "Управление",
            KryptonMessageBoxButtons.OK, KryptonMessageBoxIcon.Information);
        var aboutItem = new KryptonToolStripMenuItem { Text = "О программе" };
        aboutItem.Click += (s, e) => new AboutForm().ShowDialog(this);
        helpMenu.DropDownItems.Add(recordsItem);
        helpMenu.DropDownItems.Add(new ToolStripSeparator());
        helpMenu.DropDownItems.Add(controlsItem);
        helpMenu.DropDownItems.Add(new ToolStripSeparator());
        helpMenu.DropDownItems.Add(aboutItem);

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
        ApplyScale(); // Применяем масштаб шапки перед стартом
        StartGame(DifficultyPresets.Beginner);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        ApplyScale(); // Если перетащили на другой монитор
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

        SetSmiley("smiley.png");
        UpdateMineCounter();
        UpdateTimer();
        _boardPanel.Invalidate(true);
    }

    private void OnGameStateChanged(object? sender, GameStateChangedEventArgs e)
    {
        if (e.NewState == GameState.Won)
        {
            SetSmiley("smiley_win.png");
            if (_engine.Difficulty != DifficultyLevel.Custom)
            {
                // Проверяем, попал ли игрок в топ-5 (ядро уже сохранило рекорд, если попал)
                bool isNewRecord = _engine.Records.Any(r => Math.Abs(r.TimeSeconds - _engine.Elapsed.TotalSeconds) < 0.1);

                if (isNewRecord)
                {
                    using var prompt = new NamePromptForm();
                    if (prompt.ShowDialog(this) == DialogResult.OK)
                    {
                        _engine.PlayerName = prompt.PlayerName;
                        if (_recordStore is JsonRecordStore jsonStore)
                            jsonStore.RenameRecord(_engine.Difficulty, _engine.Elapsed.TotalSeconds, prompt.PlayerName);
                    }
                }
                new RecordsForm(_recordStore).ShowDialog(this);
            }
        }
        else if (e.NewState == GameState.Lost)
        {
            SetSmiley("smiley_lose.png");
            _triggerCell = e.TriggerCell?.Position;
        }

        UpdateMineCounter();
        UpdateTimer();
        _boardPanel.Invalidate();
    }

    private void SetSmiley(string name)
        => _smileyButton.Values.Image = GetScaled(name, (int)(28 * ScaleFactor), (int)(28 * ScaleFactor));

    private void BoardPanel_MouseDown(object? sender, MouseEventArgs e)
    {
        // ЛКМ: запоминаем клетку и запускаем таймер долгого нажатия.
        if (e.Button == MouseButtons.Left)
        {
            _longPressCell = ToCellPoint(e.X, e.Y);
            StartLongPressTimer();
        }

        // Смайлик «о» — пока ЛКМ зажата над полем (и над закрытыми клетками,
        // и над открытыми цифрами — подготовка аккорда).
        if (e.Button == MouseButtons.Left
            && (_engine.State == GameState.InProgress || _engine.State == GameState.NotStarted))
        {
            var p = ToCellPoint(e.X, e.Y);
            if (p.HasValue && _engine.GetCell(p.Value).State != CellState.Opened)
                SetSmiley("smiley_oh.png");
        }
    }

    private void BoardPanel_MouseUp(object? sender, MouseEventArgs e)
    {
        StopLongPressTimer();

        // Если сработал long-press (метка уже поставлена) — подавляем действие.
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
                // Ctrl+ЛКМ = то же, что ПКМ (метка). По открытой клетке ядро игнорирует.
                _engine.CycleMark(point.Value);
            }
            else if (_engine.GetCell(point.Value).State == CellState.Opened)
            {
                // ЛКМ по открытой цифре — аккорд.
                _engine.Chord(point.Value);
            }
            else
            {
                // Обычный одиночный клик — открываем клетку.
                _engine.OpenCell(point.Value);
            }

            UpdateMineCounter();
        }
        else if (e.Button == MouseButtons.Right)
        {
            // ПКМ: метка (флаг → вопрос → пусто). По открытой клетке ядро игнорирует.
            var point = ToCellPoint(e.X, e.Y);
            if (!point.HasValue)
                return;

            _engine.CycleMark(point.Value);
            UpdateMineCounter();
        }
    }

    private void BoardPanel_MouseEnter(object? sender, EventArgs e)
    {
        // Зажатая ЛКМ при входе на поле — смайлик «о».
        if (Control.MouseButtons == MouseButtons.Left
            && (_engine.State == GameState.InProgress || _engine.State == GameState.NotStarted))
            SetSmiley("smiley_oh.png");
    }

    private void BoardPanel_MouseLeave(object? sender, EventArgs e)
    {
        if (_engine.State == GameState.InProgress || _engine.State == GameState.NotStarted)
            SetSmiley("smiley.png");
    }

    // --- Долгое нажатие (~0,5 с) — метка, как по ПКМ (тачпад/тачскрин) ---

    private void StartLongPressTimer()
    {
        if (!_longPressTimer.Enabled)
            _longPressTimer.Start();
    }

    private void StopLongPressTimer() => _longPressTimer.Stop();

    private void LongPressTimer_Tick(object? sender, EventArgs e)
    {
        _longPressTimer.Stop();

        // Long-press срабатывает, только если ЛКМ всё ещё зажата.
        if (Control.MouseButtons != MouseButtons.Left)
            return;

        if (_longPressCell is not CellPoint cell)
            return;

        if (_engine.State == GameState.Won || _engine.State == GameState.Lost)
            return;

        // Долгое нажатие сработало — подавляем последующий MouseUp,
        // чтобы клетка не открылась.
        _suppressNextMouseUp = true;
        ResetSmileyForCurrentState();
        _engine.CycleMark(cell);
        UpdateMineCounter();
    }

    // --- Вспомогательные методы ---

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
            GameState.Won => "smiley_win.png",
            GameState.Lost => "smiley_lose.png",
            _ => "smiley.png"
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

    /// <summary>
    /// Отрисовка клетки по таблице §18 docs/02-GAME-RULES.md.
    /// При Won все закрытые клетки дорисовываются флагом (§17.1).
    /// </summary>
    private void DrawCell(Graphics g, Rectangle rect, CellInfo info)
    {
        // Победа: ядро клетки не меняет — все оставшиеся Closed/Flagged/Question гарантированно мины.
        if (_engine.State == GameState.Won && info.State is CellState.Closed or CellState.Flagged or CellState.Question)
        {
            g.DrawImage(GetScaled("cell_closed.png", rect.Width, rect.Height), rect);
            g.DrawImage(GetScaled("cell_flag.png", rect.Width, rect.Height), rect);
            return;
        }

        switch (info.State)
        {
            case CellState.Closed:
                g.DrawImage(GetScaled("cell_closed.png", rect.Width, rect.Height), rect);
                break;
            case CellState.Flagged:
                g.DrawImage(GetScaled("cell_closed.png", rect.Width, rect.Height), rect);
                g.DrawImage(GetScaled("cell_flag.png", rect.Width, rect.Height), rect);
                break;
            case CellState.Question:
                g.DrawImage(GetScaled("cell_closed.png", rect.Width, rect.Height), rect);
                g.DrawImage(GetScaled("cell_question.png", rect.Width, rect.Height), rect);
                break;
            case CellState.WrongFlag:
                g.DrawImage(GetScaled("cell_wrong_flag.png", rect.Width, rect.Height), rect);
                break;
            case CellState.Opened:
                if (info.Position == _triggerCell)
                {
                    g.DrawImage(GetScaled("cell_exploded.png", rect.Width, rect.Height), rect);
                }
                else
                {
                    g.DrawImage(GetScaled("cell_empty.png", rect.Width, rect.Height), rect);
                    if (info.Content == CellContent.Number && info.AdjacentMines >= 1 && info.AdjacentMines <= 8)
                        g.DrawImage(GetScaled($"digit_{info.AdjacentMines}.png", rect.Width, rect.Height), rect);
                    else if (info.Content == CellContent.Mine)
                        g.DrawImage(GetScaled("bomb.png", rect.Width, rect.Height), rect);
                }
                break;
        }
    }

    private void UpdateMineCounter()
    {
        int remaining = _engine.RemainingMines;
        if (_mineCounter.Image is Bitmap oldBmp) oldBmp.Dispose();

        int w = _mineCounter.Width / 3;
        int h = _mineCounter.Height;

        if (remaining >= 0)
        {
            _mineCounter.Image = RenderLedCounter(remaining, 3, w, h);
        }
        else
        {
            // Отрицательный счётчик: минус занимает одну позицию (классика Windows XP).
            int abs = Math.Abs(remaining);
            var bmp = new Bitmap(_mineCounter.Width, _mineCounter.Height);
            using var g = Graphics.FromImage(bmp);

            g.DrawImage(GetScaled("minus.png", w, h), new Rectangle(0, 0, w, h));
            var s = abs.ToString().PadLeft(2, '0');
            g.DrawImage(GetScaled($"timer_{s[0]}.png", w, h), new Rectangle(w, 0, w, h));
            g.DrawImage(GetScaled($"timer_{s[1]}.png", w, h), new Rectangle(2 * w, 0, w, h));

            _mineCounter.Image = bmp;
        }
    }

    private void UpdateTimer()
    {
        var seconds = Math.Min((int)_engine.Elapsed.TotalSeconds, 999);
        if (_timerDisplay.Image is Bitmap oldBmp) oldBmp.Dispose();

        int w = _timerDisplay.Width / 3;
        int h = _timerDisplay.Height;

        _timerDisplay.Image = RenderLedCounter(seconds, 3, w, h);
    }

    /// <summary>Композит LED-строки из кэшированных ресемпленных цифр.</summary>
    private Image RenderLedCounter(int value, int digits, int digitW, int digitH)
    {
        var bmp = new Bitmap(digits * digitW, digitH);
        using var g = Graphics.FromImage(bmp);

        var s = value.ToString().PadLeft(digits, '0');
        for (int i = 0; i < digits; i++)
            g.DrawImage(GetScaled($"timer_{s[i]}.png", digitW, digitH), new Rectangle(i * digitW, 0, digitW, digitH));

        return bmp;
    }

    /// <summary>
    /// Кэшированный качественный ресемплинг 64×64 → (w, h).
    /// HighQualityBicubic; nearest-neighbor запрещён спецификацией.
    /// </summary>
    private static Image GetScaled(string name, int w, int h)
    {
        var key = (name, w, h);
        if (_imageCache.TryGetValue(key, out var cached)) return cached;

        using var stream = new MemoryStream(Assets.GetPng(Path.GetFileNameWithoutExtension(name)));
        using var original = new Bitmap(stream);
        var bmp = new Bitmap(w, h);
        using (var g = Graphics.FromImage(bmp))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(original, 0, 0, w, h);
        }

        _imageCache[key] = bmp;
        return bmp;
    }

    // Панель поля с двойной буферизацией и отключенным фокусом
    // (отключенный фокус убирает рамку выделения).
    // KryptonPanel рисует свой вид (ViewManager) ПОСЛЕ обычного события Paint,
    // из-за чего пользовательская отрисовка затирается. Поэтому клетки поля
    // выводим через событие PaintAbove, вызываемое ПОСЛЕ base.OnPaint
    // (т.е. после отрисовки вида Krypton).
    private sealed class BoardPanel : KryptonPanel
    {
        public event PaintEventHandler? PaintAbove;

        public BoardPanel()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.Selectable, false);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            PaintAbove?.Invoke(this, e);
        }
    }
}
