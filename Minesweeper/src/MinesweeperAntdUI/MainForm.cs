using System.Drawing.Drawing2D;
using AntdUI;
using MinesweeperCore.Abstractions;
using MinesweeperCore.Domain;
using MinesweeperCore.Engine;
using MinesweeperCore.Events;
using MinesweeperCore.Infrastructure;

namespace MinesweeperAntdUI
{
    /// <summary>
    /// Главное окно «Сапёра» на AntdUI: Window + PageHeader, меню AntdUI.Menu,
    /// LED-счётчики LabelLed, кнопка-смайлик AntdUI.Button и поле-панель.
    /// Вся игровая логика — в <see cref="GameEngine"/>; окно только рисует и маппит ввод.
    /// </summary>
    internal class MainForm : Window
    {
        private readonly GameEngine _engine;
        private readonly IRecordStore _recordStore;

        private readonly PageHeader _header;
        private readonly TableLayoutPanel _topPanel;
        private readonly AntdUI.Menu _menu;
        private readonly BoardPanel _boardPanel;
        private readonly LabelLed _mineCounter;
        private readonly LabelLed _timerDisplay;
        private readonly AntdUI.Button _smileyButton;
        private readonly System.Windows.Forms.Timer _timer;

        private CellPoint? _triggerCell;
        private bool _suppressNextMouseUp;

        // Долгое нажатие (~0,5 с) — метка, как по ПКМ (тачпад/тачскрин).
        private readonly System.Windows.Forms.Timer _longPressTimer = new() { Interval = 500 };
        private CellPoint? _longPressCell;

        // Кэш ресемплинга 64→N: (имя ассета, размер) → готовая картинка.
        private readonly Dictionary<(string Name, int Size), Image> _imageCache = new();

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
            Resizable = false; // окно не растягивается мышью
            StartPosition = FormStartPosition.CenterScreen;
            Padding = new Padding(0); // никаких лишних отступов окна вокруг контента

            // Шапка окна AntdUI: только кнопка закрытия (без минимизации/максимизации).
            _header = new PageHeader
            {
                Dock = DockStyle.Top,
                Text = "Сапёр",
                ShowButton = true,
                MaximizeBox = false,
                MinimizeBox = false,
                ShowIcon = true,
                Height = 32,
                BackExtend = "#f3f3f3,#f3f3f3"
            };
            _header.UseSystemStyleColor = true;
            _header.ForeColor = Color.FromArgb(32, 32, 32);
            _header.UseForeColorDrawIcons = true;
            _header.Font = new Font("Segoe UI", 9F);
            try
            {
                using var ms = new MemoryStream(Assets.GetPng("bomb"));
                _header.Icon = new Bitmap(ms);
            }
            catch
            {
                // без иконки в шапке не критично
            }
            try
            {
                var ico = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (ico != null)
                    Icon = ico;
            }
            catch
            {
                // иконка не критична для работы окна
            }

            // Меню из пакета AntdUI (горизонтальный режим).
            _menu = new AntdUI.Menu
            {
                Dock = DockStyle.Top,
                Mode = TMenuMode.Horizontal,
                BackColor = Color.FromArgb(245, 245, 245),
                // Без явной высоты меню имеет нулевую высоту и не отображается.
                Height = 36
            };
            var gameItem = new AntdUI.MenuItem("Игра");
            gameItem.SetSub(new[]
            {
                new AntdUI.MenuItem("Новая игра") { Tag = "new" },
                new MenuDividerItem(),
                new AntdUI.MenuItem("Новичок") { Tag = "beginner" },
                new AntdUI.MenuItem("Любитель") { Tag = "intermediate" },
                new AntdUI.MenuItem("Профессионал") { Tag = "expert" },
                new MenuDividerItem(),
                new AntdUI.MenuItem("Выход") { Tag = "exit" }
            });
            var helpItem = new AntdUI.MenuItem("Справка");
            helpItem.SetSub(new[]
            {
                new AntdUI.MenuItem("Лучшие результаты") { Tag = "records" },
                new MenuDividerItem(),
                new AntdUI.MenuItem("Управление") { Tag = "controls" },
                new MenuDividerItem(),
                new AntdUI.MenuItem("О программе") { Tag = "about" }
            });
            _menu.Items.Add(gameItem);
            _menu.Items.Add(helpItem);
            _menu.ItemClick += (s, e) => OnMenuAction(e.Item.Tag as string);

            // TopPanel: LED-счётчик мин, смайлик, LED-таймер.
            _topPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                ColumnCount = 3,
                RowCount = 1,
                BackColor = Color.FromArgb(245, 245, 245),
                Margin = new Padding(0),
                Padding = new Padding(0)
            };
            _topPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
            _topPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.34f));
            _topPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));

            // LabelLed рисует цифры «точками» цвета DotColor, ForeColor не участвует.
            _mineCounter = new LabelLed
            {
                Anchor = AnchorStyles.Left,
                Text = "010",
                Back = Color.Black,
                DotColor = Color.Red
            };
            _timerDisplay = new LabelLed
            {
                Anchor = AnchorStyles.Right,
                Text = "000",
                Back = Color.Black,
                DotColor = Color.Red
            };

            // Режим «только картинка»: без него иконка-смайлик не рисуется.
            _smileyButton = new AntdUI.Button
            {
                Anchor = AnchorStyles.None,
                Text = "",
                BorderWidth = 0,
                Cursor = Cursors.Hand,
                DisplayStyle = TButtonDisplayStyle.Image,
                DefaultBack = Color.FromArgb(245, 245, 245)
            };
            _smileyButton.Click += (s, e) => StartGame(_engine.Settings);

            _topPanel.Controls.Add(_mineCounter, 0, 0);
            _topPanel.Controls.Add(_smileyButton, 1, 0);
            _topPanel.Controls.Add(_timerDisplay, 2, 0);

            // Поле: панель AntdUI с самостоятельной отрисовкой клеток.
            _boardPanel = new BoardPanel(_engine, this)
            {
                Dock = DockStyle.Fill,
                Back = Color.White
            };
            _boardPanel.MouseDown += BoardPanel_MouseDown;
            _boardPanel.MouseUp += BoardPanel_MouseUp;
            _boardPanel.MouseEnter += BoardPanel_MouseEnter;
            _boardPanel.MouseLeave += BoardPanel_MouseLeave;

            _longPressTimer.Tick += LongPressTimer_Tick;
            FormClosed += (s, e) => _longPressTimer.Dispose();

            Controls.Add(_boardPanel);
            Controls.Add(_topPanel);
            Controls.Add(_menu);
            Controls.Add(_header);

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
            _imageCache.Clear(); // ресемплинг считаем заново под новый DPI
            ApplyScale();
            StartGame(_engine.Settings);
        }

        private void ApplyScale()
        {
            float scale = ScaleFactor;

            _menu.Height = (int)(36 * scale);
            _header.Height = (int)(32 * scale);
            _topPanel.Height = (int)(48 * scale);

            _mineCounter.Size = new Size((int)(72 * scale), (int)(32 * scale));
            _mineCounter.Margin = new Padding((int)(10 * scale), (int)(8 * scale), 0, 0);
            _mineCounter.FontSize = (int)(16 * scale);

            _timerDisplay.Size = new Size((int)(72 * scale), (int)(32 * scale));
            _timerDisplay.Margin = new Padding(0, (int)(8 * scale), (int)(10 * scale), 0);
            _timerDisplay.FontSize = (int)(16 * scale);

            int smiley = (int)(32 * scale);
            _smileyButton.Size = new Size(smiley, smiley);
            _smileyButton.Margin = new Padding(0, (int)(8 * scale), 0, 0);
            _smileyButton.IconSize = new Size((int)(28 * scale), (int)(28 * scale));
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

            // Размер окна строго по контенту: шапка + меню + TopPanel + поле (без запаса).
            ClientSize = new Size(boardW, boardH + _topPanel.Height + _menu.Height + _header.Height);

            SetSmiley("smiley");
            UpdateMineCounter();
            UpdateTimer();
            _boardPanel.Invalidate(true);
        }

        private void OnMenuAction(string? action)
        {
            switch (action)
            {
                case "new":
                    StartGame(_engine.Settings);
                    break;
                case "beginner":
                    StartGame(DifficultyPresets.Beginner);
                    break;
                case "intermediate":
                    StartGame(DifficultyPresets.Intermediate);
                    break;
                case "expert":
                    StartGame(DifficultyPresets.Expert);
                    break;
                case "exit":
                    Close();
                    break;
                case "records":
                    Dialogs.ShowRecords(this, _recordStore);
                    break;
                case "controls":
                    Dialogs.ShowControlsHelp(this);
                    break;
                case "about":
                    Dialogs.ShowAbout(this);
                    break;
            }
        }

        private void OnGameStateChanged(object? sender, GameStateChangedEventArgs e)
        {
            if (e.NewState == GameState.Won)
            {
                SetSmiley("smiley_win");
                if (_engine.Difficulty != DifficultyLevel.Custom)
                {
                    // Ядро уже сохранило рекорд, если время попало в топ-5.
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
                    }
                    else
                    {
                        Dialogs.ShowRecords(this, _recordStore);
                    }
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

        private void SetSmiley(string name) => _smileyButton.Icon = GetImage(name, (int)(28 * ScaleFactor));

        /// <summary>LED-текст счётчика мин: 3 цифры или минус и 2 цифры.</summary>
        private void UpdateMineCounter()
        {
            int remaining = _engine.RemainingMines;
            if (remaining >= 0)
                _mineCounter.Text = Math.Clamp(remaining, 0, 999).ToString().PadLeft(3, '0');
            else
                _mineCounter.Text = "-" + Math.Min(Math.Abs(remaining), 99).ToString().PadLeft(2, '0');
        }

        private void UpdateTimer()
        {
            var seconds = Math.Min((int)_engine.Elapsed.TotalSeconds, 999);
            _timerDisplay.Text = seconds.ToString().PadLeft(3, '0');
        }

        // --- Ввод на поле ---

        private void BoardPanel_MouseDown(object? sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                _longPressCell = ToCellPoint(e.X, e.Y);
                StartLongPressTimer();
            }

            // Смайлик «о» — при зажатой ЛКМ над полем (кроме Won/Lost).
            if (e.Button == MouseButtons.Left
                && (_engine.State == GameState.InProgress || _engine.State == GameState.NotStarted))
                SetSmiley("smiley_oh");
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
                    // Ctrl+ЛКМ = то же, что ПКМ (метка).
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

        private void BoardPanel_MouseEnter(object? sender, EventArgs e)
        {
            // Зажатая ЛКМ при входе на поле — смайлик «о».
            if (Control.MouseButtons == MouseButtons.Left
                && (_engine.State == GameState.InProgress || _engine.State == GameState.NotStarted))
                SetSmiley("smiley_oh");
        }

        private void BoardPanel_MouseLeave(object? sender, EventArgs e)
        {
            if (_engine.State == GameState.InProgress || _engine.State == GameState.NotStarted)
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
                GameState.Won => "smiley_win",
                GameState.Lost => "smiley_lose",
                _ => "smiley"
            });
        }

        /// <summary>
        /// Качественный ресемплинг 64→N (HighQualityBicubic) с кэшированием
        /// по (имя, размер). Пересчёт — только при смене масштаба (кэш чистится).
        /// </summary>
        internal Image GetImage(string name, int size)
        {
            var key = (name, size);
            if (_imageCache.TryGetValue(key, out var cached)) return cached;

            using var ms = new MemoryStream(Assets.GetPng(name));
            using var original = new Bitmap(ms);
            var bmp = new Bitmap(size, size);
            using (var g = Graphics.FromImage(bmp))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(original, 0, 0, size, size);
            }
            _imageCache[key] = bmp;
            return bmp;
        }

        /// <summary>
        /// Панель поля: клетки 24×24 (×DPI) вплотную, без отступов.
        /// </summary>
        internal sealed class BoardPanel : AntdUI.Panel
        {
            private readonly GameEngine _engine;
            private readonly MainForm _owner;

            public BoardPanel(GameEngine engine, MainForm owner)
            {
                _engine = engine;
                _owner = owner;
                InnerPadding = new Padding(0);
                BackColor = Color.White;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                int cellSize = (int)(24 * _owner.ScaleFactor);
                for (int x = 0; x < _engine.Width; x++)
                    for (int y = 0; y < _engine.Height; y++)
                    {
                        var info = _engine.GetCell(new CellPoint(x, y));
                        DrawCell(e.Graphics, new Rectangle(x * cellSize, y * cellSize, cellSize, cellSize), info);
                    }
            }

            private void DrawCell(Graphics g, Rectangle rect, CellInfo info)
            {
                var owner = _owner;
                switch (info.State)
                {
                    case CellState.Closed:
                        g.DrawImage(owner.GetImage("cell_closed", rect.Width), rect);
                        break;
                    case CellState.Flagged:
                        g.DrawImage(owner.GetImage("cell_closed", rect.Width), rect);
                        g.DrawImage(owner.GetImage("cell_flag", rect.Width), rect);
                        break;
                    case CellState.Question:
                        g.DrawImage(owner.GetImage("cell_closed", rect.Width), rect);
                        g.DrawImage(owner.GetImage("cell_question", rect.Width), rect);
                        break;
                    case CellState.WrongFlag:
                        g.DrawImage(owner.GetImage("cell_wrong_flag", rect.Width), rect);
                        break;
                    case CellState.Opened:
                        if (info.Position == _owner._triggerCell)
                        {
                            g.DrawImage(owner.GetImage("cell_exploded", rect.Width), rect);
                        }
                        else
                        {
                            g.DrawImage(owner.GetImage("cell_empty", rect.Width), rect);
                            if (info.Content == CellContent.Number && info.AdjacentMines >= 1 && info.AdjacentMines <= 8)
                                g.DrawImage(owner.GetImage($"digit_{info.AdjacentMines}", rect.Width), rect);
                            else if (info.Content == CellContent.Mine)
                                g.DrawImage(owner.GetImage("bomb", rect.Width), rect);
                        }
                        break;
                }
            }
        }
    }
}
