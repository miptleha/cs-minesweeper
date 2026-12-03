using System;
using System.Collections.Generic;
using System.Linq;
using MinesweeperCore.Abstractions;
using MinesweeperCore.Domain;
using MinesweeperCore.Engine;
using MinesweeperCore.Events;
using MinesweeperCore.Infrastructure;
using Nevron.Nov;
using Nevron.Nov.Data;
using Nevron.Nov.Dom;
using Nevron.Nov.Graphics;
using Nevron.Nov.Grid;
using Nevron.Nov.UI;
using Nevron.Nov.Windows.Forms;

namespace MinesweeperNevron
{
    /// <summary>
    /// Кэш ассетов: PNG декодируется NImage.FromBytes, пиксели читаются из
    /// NRasterImageSource.Raster.PixelData, ресемплинг 64→(w,h) — бикубический
    /// Catmull-Rom (качественный, не nearest), результат — NRaster/NImage.
    /// Ключ кэша — (имя, размер); пересчёт только при новом размере.
    /// </summary>
    internal sealed class NovAssets
    {
        private readonly Dictionary<string, byte[]> _pngs = new();
        private readonly Dictionary<string, NColor[]> _originalPixels = new();
        private readonly Dictionary<string, NImage> _originals = new();
        private readonly Dictionary<string, NImage> _resampled = new();

        /// <summary>Оригинальный PNG как NImage 64×64 (без ресемплинга — для About).</summary>
        public NImage GetOriginal(string name)
        {
            if (_originals.TryGetValue(name, out var cached)) return cached;
            var image = NImage.FromBytes(GetPng(name));
            _originals[name] = image;
            return image;
        }

        /// <summary>Пиксели оригинала 64×64 в ARGB-паковке (int), кэшируются.</summary>
        private int[] GetOriginalArgb(string name)
        {
            if (_originalPixels.TryGetValue(name, out var colors) && colors != null)
            {
                var ints = new int[colors.Length];
                for (int i = 0; i < colors.Length; i++)
                    ints[i] = Pack(colors[i].R, colors[i].G, colors[i].B, colors[i].A);
                return ints;
            }

            // Декодируем PNG в растр и читаем пиксели.
            var image = NImage.FromBytes(GetPng(name));
            if (image.ImageSource is NRasterImageSource rasterSource)
            {
                var raster = rasterSource.Raster;
                var result = new int[64 * 64];
                byte[] data = raster.PixelData;
                string fmt = raster.PixelFormat.ToString();
                for (int i = 0; i < 64 * 64; i++)
                {
                    int b = data[i * 4 + 0], g = data[i * 4 + 1], r = data[i * 4 + 2], a = data[i * 4 + 3];
                    if (fmt.Contains("ARGB"))
                    {
                        // порядок байтов ARGB: A R G B
                        a = data[i * 4 + 0]; r = data[i * 4 + 1]; g = data[i * 4 + 2]; b = data[i * 4 + 3];
                    }
                    result[i] = (a << 24) | (r << 16) | (g << 8) | b;
                }
                return result;
            }

            throw new InvalidOperationException($"Не удалось декодировать ассет {name}.png");
        }

        private byte[] GetPng(string name)
        {
            if (_pngs.TryGetValue(name, out var cached)) return cached;
            var png = Assets.GetPng(name);
            _pngs[name] = png;
            return png;
        }

        /// <summary>Качественный ресемплинг 64×64 → (w, h) с кэшем по (имя, размер).</summary>
        public NImage GetResampled(string name, int w, int h)
        {
            string key = $"{name}:{w}x{h}";
            if (_resampled.TryGetValue(key, out var cached)) return cached;

            var src = GetOriginalArgb(name);
            var pixels = ResampleBicubic(src, 64, 64, w, h);
            var colors = new NColor[pixels.Length];
            for (int i = 0; i < pixels.Length; i++)
            {
                int p = pixels[i];
                colors[i] = new NColor((byte)(p >> 24 & 0xFF), (byte)(p >> 16 & 0xFF), (byte)(p >> 8 & 0xFF), (byte)(p & 0xFF));
            }

            var image = NImage.FromRaster(new NRaster(w, h, colors));
            _resampled[key] = image;
            return image;
        }

        private static int Pack(byte r, byte g, byte b, byte a) => (a << 24) | (r << 16) | (g << 8) | b;

        /// <summary>Бикубический ресемплинг Catmull-Rom по обеим осям.</summary>
        private static int[] ResampleBicubic(int[] src, int sw, int sh, int dw, int dh)
        {
            var tmp = new int[dw * sh];
            double scaleX = (double)sw / dw;
            for (int y = 0; y < sh; y++)
                for (int x = 0; x < dw; x++)
                {
                    double center = (x + 0.5) * scaleX - 0.5;
                    int x0 = (int)Math.Floor(center);
                    double tx = center - x0;
                    double rr = 0, gg = 0, bb = 0, aa = 0, wSum = 0;
                    for (int m = -1; m <= 2; m++)
                    {
                        int sx = Math.Clamp(x0 + m, 0, sw - 1);
                        double wgt = CatmullRom(m - tx);
                        int p = src[y * sw + sx];
                        rr += wgt * ((p >> 16) & 0xFF);
                        gg += wgt * ((p >> 8) & 0xFF);
                        bb += wgt * (p & 0xFF);
                        aa += wgt * ((p >> 24) & 0xFF);
                        wSum += wgt;
                    }
                    tmp[y * dw + x] = PackBytes(rr / wSum, gg / wSum, bb / wSum, aa / wSum);
                }

            var result = new int[dw * dh];
            double scaleY = (double)sh / dh;
            for (int y = 0; y < dh; y++)
                for (int x = 0; x < dw; x++)
                {
                    double center = (y + 0.5) * scaleY - 0.5;
                    int y0 = (int)Math.Floor(center);
                    double ty = center - y0;
                    double rr = 0, gg = 0, bb = 0, aa = 0, wSum = 0;
                    for (int m = -1; m <= 2; m++)
                    {
                        int sy = Math.Clamp(y0 + m, 0, sh - 1);
                        double wgt = CatmullRom(m - ty);
                        int p = tmp[sy * dw + x];
                        rr += wgt * ((p >> 16) & 0xFF);
                        gg += wgt * ((p >> 8) & 0xFF);
                        bb += wgt * (p & 0xFF);
                        aa += wgt * ((p >> 24) & 0xFF);
                        wSum += wgt;
                    }
                    result[y * dw + x] = PackBytes(rr / wSum, gg / wSum, bb / wSum, aa / wSum);
                }
            return result;
        }

        private static double CatmullRom(double t)
        {
            t = Math.Abs(t);
            if (t <= 1) return 1.5 * t * t * t - 2.5 * t * t + 1;
            if (t < 2) return -0.5 * t * t * t + 2.5 * t * t - 4 * t + 2;
            return 0;
        }

        private static int PackBytes(double r, double g, double b, double a)
        {
            int A = Math.Clamp((int)Math.Round(a), 0, 255);
            int R = Math.Clamp((int)Math.Round(r), 0, 255);
            int G = Math.Clamp((int)Math.Round(g), 0, 255);
            int B = Math.Clamp((int)Math.Round(b), 0, 255);
            return (A << 24) | (R << 16) | (G << 8) | B;
        }
    }

    /// <summary>
    /// Главная форма: NOV-виджеты внутри WinForms-хоста (NNovWidgetHost — официальная
    /// интеграция NOV). Меню NMenuBar, поле и LED — NCanvas с PrePaint, смайлик — NButton.
    /// </summary>
    internal class MainForm : Form
    {
        private GameEngine _engine = null!;
        private IRecordStore _recordStore = null!;
        private readonly NovAssets _assets = new();

        private NCanvas _boardCanvas = null!;
        private NCanvas _mineLedCanvas = null!;
        private NCanvas _timerLedCanvas = null!;
        private NButton _smileyButton = null!;
        private NStackPanel _topPanel = null!;

        private NTimer _uiTimer = null!;
        private NTimer _longPressTimer = null!;

        private CellPoint? _triggerCell;
        private CellPoint? _longPressCell;
        private bool _suppressNextLeftUp;
        private bool _leftDownOnBoard;
        private DifficultyLevel _level = DifficultyLevel.Beginner;

        private const string ControlsHelpText =
            "ЛКМ — открыть клетку; повторный ЛКМ по открытой цифре — аккорд (открыть соседей).\n" +
            "ПКМ — метка: флаг → вопрос → пусто.\n" +
            "Ctrl+ЛКМ или долгое нажатие (~0,5 с) — то же, что ПКМ.";

        public MainForm()
        {
            Text = "Сапёр";
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;

            _recordStore = new JsonRecordStore();
            _engine = new GameEngine(new SystemRandomProvider(), _recordStore);
            _engine.CellChanged += OnCellChanged;
            _engine.CellsRevealed += OnCellsRevealed;
            _engine.BoardGenerated += OnBoardGenerated;
            _engine.GameStateChanged += OnGameStateChanged;

            // Корневой NOV-виджет: вертикальный стек (меню, TopPanel, поле).
            var root = new NStackPanel { Direction = Nevron.Nov.Layout.ENHVDirection.TopToBottom };
            BuildMenu(root);
            BuildTopPanel(root);

            _boardCanvas = new NCanvas();
            _boardCanvas.PrePaint += OnBoardPrePaint;
            _boardCanvas.MouseDown += OnBoardMouseDown;
            _boardCanvas.MouseUp += OnBoardMouseUp;
            root.Add(_boardCanvas);

            var host = new NNovWidgetHost<NWidget>(root) { Dock = DockStyle.Fill };
            Controls.Add(host);

            // Таймеры NOV (UI-поток).
            _uiTimer = new NTimer(100);
            _uiTimer.Tick += OnUiTimerTick;
            _uiTimer.Start();

            _longPressTimer = new NTimer(500);
            _longPressTimer.Tick += OnLongPressTick;

            StartGame(DifficultyPresets.Beginner);
        }

        /// <summary>Меню: NMenuBar + NMenuDropDown + NMenuItem/NMenuSeparator (идиома NOV).</summary>
        private void BuildMenu(NStackPanel root)
        {
            var menuBar = new NMenuBar();

            var gameMenu = new NMenuDropDown("Игра");
            AddMenuItem(gameMenu, "Новая игра", "new");
            gameMenu.Items.Add(new NMenuSeparator());
            AddMenuItem(gameMenu, "Новичок", "beginner");
            AddMenuItem(gameMenu, "Любитель", "intermediate");
            AddMenuItem(gameMenu, "Профессионал", "expert");
            gameMenu.Items.Add(new NMenuSeparator());
            AddMenuItem(gameMenu, "Выход", "exit");

            var helpMenu = new NMenuDropDown("Справка");
            AddMenuItem(helpMenu, "Лучшие результаты", "records");
            helpMenu.Items.Add(new NMenuSeparator());
            AddMenuItem(helpMenu, "Управление", "controls");
            helpMenu.Items.Add(new NMenuSeparator());
            AddMenuItem(helpMenu, "О программе", "about");

            menuBar.Items.Add(gameMenu);
            menuBar.Items.Add(helpMenu);

            root.Add(menuBar);
        }

        private void AddMenuItem(NMenuDropDown menu, string text, string tag)
        {
            var item = new NMenuItem(text) { Tag = tag };
            item.Click += OnMenuItemClick;
            menu.Items.Add(item);
        }

        private void OnMenuItemClick(NEventArgs args)
        {
            if (args.TargetNode is not NMenuItem item) return;
            switch (item.Tag as string)
            {
                case "new": StartGame(SettingsFor(_level)); break;
                case "beginner": StartGame(DifficultyPresets.Beginner); break;
                case "intermediate": StartGame(DifficultyPresets.Intermediate); break;
                case "expert": StartGame(DifficultyPresets.Expert); break;
                case "exit": Close(); break;
                case "records": ShowRecords(); break;
                case "controls": NMessageBox.Show(ControlsHelpText, "Управление", ENMessageBoxButtons.OK); break;
                case "about": ShowAbout(); break;
            }
        }

        private static GameSettings SettingsFor(DifficultyLevel level) => level switch
        {
            DifficultyLevel.Intermediate => DifficultyPresets.Intermediate,
            DifficultyLevel.Expert => DifficultyPresets.Expert,
            _ => DifficultyPresets.Beginner,
        };

        /// <summary>TopPanel: LED-счётчик мин | смайлик | LED-таймер.</summary>
        private void BuildTopPanel(NStackPanel root)
        {
            _topPanel = new NStackPanel { Direction = Nevron.Nov.Layout.ENHVDirection.LeftToRight };
            _topPanel.Padding = new NMargins(10, 8, 10, 8);

            _mineLedCanvas = new NCanvas { Width = 72, Height = 32 };
            _mineLedCanvas.PrePaint += e => PaintLed(e.PaintVisitor, _engine.RemainingMines, true);

            _timerLedCanvas = new NCanvas { Width = 72, Height = 32 };
            _timerLedCanvas.PrePaint += e => PaintLed(e.PaintVisitor, Math.Min((int)_engine.Elapsed.TotalSeconds, 999), false);

            // Смайлик — NButton с NImageBox-контентом (4 состояния).
            _smileyButton = new NButton(new NImageBox(_assets.GetResampled("smiley", 28, 28)) { Width = 28, Height = 28 })
            {
                Width = 32,
                Height = 32,
            };
            _smileyButton.Click += OnSmileyClick;

            _topPanel.Add(_mineLedCanvas);
            _topPanel.Add(_smileyButton);
            _topPanel.Add(_timerLedCanvas);
            root.Add(_topPanel);
        }

        private void OnSmileyClick(NEventArgs args) => StartGame(SettingsFor(_level));

        private void StartGame(GameSettings settings)
        {
            _triggerCell = null;
            _longPressCell = null;
            _suppressNextLeftUp = false;
            _level = DifficultyPresets.GetLevel(settings);

            _engine.StartNewGame(settings);

            // Размер окна подстраивается под поле; окно не растягивается мышью.
            int width = Math.Max(_engine.Width * 24 + 20, 320);
            int height = _engine.Height * 24 + 32 + 48 + 64;
            ClientSize = new Size(width, height);

            _boardCanvas.Width = _engine.Width * 24;
            _boardCanvas.Height = _engine.Height * 24;

            SetSmiley("smiley");
            RefreshAll();
        }

        private void SetSmiley(string name)
        {
            if (_smileyButton.Content is NImageBox box)
                box.Image = _assets.GetResampled(name, 28, 28);
        }

        private void RefreshAll()
        {
            _boardCanvas.InvalidateDisplay();
            _mineLedCanvas.InvalidateDisplay();
            _timerLedCanvas.InvalidateDisplay();
        }

        // --- Отрисовка ---

        private void PaintLed(NPaintVisitor visitor, int value, bool allowMinus)
        {
            visitor.SetFill(NColor.Black);
            visitor.PaintRectangle(0, 0, 72, 32);

            string s;
            int start;
            if (allowMinus && value < 0)
            {
                visitor.PaintImage(_assets.GetResampled("minus", 24, 32).ImageSource, new NRectangle(0, 0, 24, 32));
                s = Math.Min(Math.Abs(value), 99).ToString("D2");
                start = 1;
            }
            else
            {
                s = Math.Clamp(value, 0, 999).ToString("D3");
                start = 0;
            }
            for (int i = 0; i < 3 - start; i++)
            {
                var img = _assets.GetResampled($"timer_{s[i]}", 24, 32);
                visitor.PaintImage(img.ImageSource, new NRectangle((start + i) * 24, 0, 24, 32));
            }
        }

        private void OnBoardPrePaint(NPaintEventArgs args)
        {
            if (_engine == null) return;
            var visitor = args.PaintVisitor;
            for (int y = 0; y < _engine.Height; y++)
                for (int x = 0; x < _engine.Width; x++)
                    PaintCell(visitor, _engine.GetCell(new CellPoint(x, y)));
        }

        /// <summary>Отрисовка клетки по таблице §18 docs/02-GAME-RULES.md.</summary>
        private void PaintCell(NPaintVisitor visitor, CellInfo info)
        {
            var rect = new NRectangle(info.Position.X * 24, info.Position.Y * 24, 24, 24);
            void Bg(string n) => visitor.PaintImage(_assets.GetResampled(n, 24, 24).ImageSource, rect);

            bool won = _engine.State == GameState.Won;
            if (won && info.State is CellState.Closed or CellState.Flagged or CellState.Question)
            {
                Bg("cell_closed");
                Bg("cell_flag");
                return;
            }

            switch (info.State)
            {
                case CellState.WrongFlag: Bg("cell_wrong_flag"); break;
                case CellState.Opened when info.Position == _triggerCell: Bg("cell_exploded"); break;
                case CellState.Opened when info.Content == CellContent.Mine: Bg("cell_empty"); Bg("bomb"); break;
                case CellState.Opened when info.Content == CellContent.Number: Bg("cell_empty"); Bg($"digit_{info.AdjacentMines}"); break;
                case CellState.Opened: Bg("cell_empty"); break;
                case CellState.Flagged: Bg("cell_closed"); Bg("cell_flag"); break;
                case CellState.Question: Bg("cell_closed"); Bg("cell_question"); break;
                default: Bg("cell_closed"); break;
            }
        }

        // --- События ядра ---

        private void OnCellChanged(object? s, CellChangedEventArgs e) => RefreshAll();
        private void OnCellsRevealed(object? s, CellsRevealedEventArgs e) => RefreshAll();
        private void OnBoardGenerated(object? s, BoardGeneratedEventArgs e) => RefreshAll();

        private void OnGameStateChanged(object? s, GameStateChangedEventArgs e)
        {
            switch (e.NewState)
            {
                case GameState.Won:
                    SetSmiley("smiley_win");
                    break;
                case GameState.Lost:
                    SetSmiley("smiley_lose");
                    _triggerCell = e.TriggerCell?.Position;
                    break;
            }
            RefreshAll();
            if (e.NewState == GameState.Won)
                OnWon();
        }

        private void OnUiTimerTick() => _timerLedCanvas.InvalidateDisplay();

        // --- Ввод: действия по отпусканию кнопки мыши ---

        private CellPoint? ToCellPoint(NMouseButtonEventArgs e)
        {
            int x = (int)e.TargetPosition.X / 24;
            int y = (int)e.TargetPosition.Y / 24;
            if (x < 0 || y < 0 || x >= _engine.Width || y >= _engine.Height) return null;
            return new CellPoint(x, y);
        }

        private void OnBoardMouseDown(NMouseButtonEventArgs e)
        {
            if (e.Button != ENMouseButtons.Left) return;
            var p = ToCellPoint(e);
            if (p == null) return;
            _leftDownOnBoard = true;
            _longPressCell = p;
            _longPressTimer.Stop();
            _longPressTimer.Start();

            // Смайлик «о» — при зажатии ЛКМ над полем.
            if (_engine.State is GameState.InProgress or GameState.NotStarted)
                SetSmiley("smiley_oh");
        }

        private void OnBoardMouseUp(NMouseButtonEventArgs e)
        {
            var p = ToCellPoint(e);
            _longPressTimer.Stop();

            if (e.Button == ENMouseButtons.Left)
            {
                bool wasOnBoard = _leftDownOnBoard;
                _leftDownOnBoard = false;
                ResetSmileyForCurrentState();

                if (_suppressNextLeftUp)
                {
                    _suppressNextLeftUp = false;
                    _longPressCell = null;
                    return;
                }

                if (p is not CellPoint cell || !wasOnBoard) return;

                if ((NKeyboard.PressedModifiers & ENModifierKeys.Control) != 0)
                {
                    _engine.CycleMark(cell); // Ctrl+ЛКМ — метка
                }
                else if (_engine.GetCell(cell).State == CellState.Opened)
                {
                    _engine.Chord(cell); // ЛКМ по открытой цифре — аккорд
                }
                else
                {
                    _engine.OpenCell(cell);
                }
                RefreshAll();
            }
            else if (e.Button == ENMouseButtons.Right)
            {
                if (p is not CellPoint rcell) return;
                _engine.CycleMark(rcell); // ПКМ — метка
                RefreshAll();
            }
        }

        private void OnLongPressTick()
        {
            _longPressTimer.Stop();
            if (_longPressCell is CellPoint cell && _leftDownOnBoard
                && _engine.State is GameState.InProgress or GameState.NotStarted)
            {
                _suppressNextLeftUp = true;
                ResetSmileyForCurrentState();
                _engine.CycleMark(cell); // долгое нажатие — метка
                RefreshAll();
            }
        }

        private void ResetSmileyForCurrentState() => SetSmiley(_engine.State switch
        {
            GameState.Won => "smiley_win",
            GameState.Lost => "smiley_lose",
            _ => "smiley",
        });

        // --- Диалоги ---

        /// <summary>Records: NTab + NTableGrid по вкладкам уровней.</summary>
        private void ShowRecords()
        {
            var window = NApplication.CreateTopLevelWindow();
            window.SetupDialogWindow("Лучшие результаты", false);
            window.CloseOnEscape = true;

            var tab = new NTab();
            string[] names = { "Новичок", "Любитель", "Профессионал" };
            var levels = new[] { DifficultyLevel.Beginner, DifficultyLevel.Intermediate, DifficultyLevel.Expert };

            for (int i = 0; i < 3; i++)
            {
                // Таблица данных NOV: поля + строки, NTableGrid рендерит.
                var table = new NMemoryDataTable();
                table.AddField(new NFieldInfo("#", typeof(int)));
                table.AddField(new NFieldInfo("Имя", typeof(string)));
                table.AddField(new NFieldInfo("Время", typeof(string)));

                var records = _recordStore.LoadRecords(levels[i]).ToList();
                for (int r = 0; r < records.Count; r++)
                {
                    string player = string.IsNullOrWhiteSpace(records[r].PlayerName) ? "Аноним" : records[r].PlayerName;
                    table.AddRow(new object[] { r + 1, player, $"{records[r].TimeSeconds:F1} сек" });
                }

                var grid = new NTableGrid { DataSource = new NDataSource(table) };
                tab.TabPages.Add(new NTabPage(names[i], grid));
            }

            var okButton = new NButton("OK");
            okButton.Click += b => window.Close();

            var panel = new NStackPanel { Direction = Nevron.Nov.Layout.ENHVDirection.TopToBottom };
            panel.Add(tab);
            panel.Add(okButton);

            window.Content = panel;
            window.PositionRelativeToScreen(ENContentAlignment.MiddleCenter, new NPoint(0, 0));
            window.Open();
        }

        /// <summary>About: мина 64×64 без ресемплинга, NLinkLabel.</summary>
        private void ShowAbout()
        {
            var window = NApplication.CreateTopLevelWindow();
            window.SetupDialogWindow("О программе", false);
            window.CloseOnEscape = true;

            var panel = new NStackPanel { Direction = Nevron.Nov.Layout.ENHVDirection.LeftToRight };
            panel.Padding = new NMargins(20);

            var iconBox = new NImageBox(_assets.GetOriginal("bomb")) { Width = 64, Height = 64 }; // 64×64 без ресемплинга

            var textPanel = new NStackPanel { Direction = Nevron.Nov.Layout.ENHVDirection.TopToBottom };
            textPanel.Add(new NLabel("Сапёр") { Font = new NFont("Arial", 18) });
            textPanel.Add(new NLabel("Классическая игра «Сапёр»."));
            textPanel.Add(new NLabel("Автор: miptleha."));
            textPanel.Add(new NLinkLabel("Скачать последнюю версию с GitHub", "https://github.com/miptleha/cs-minesweeper"));

            panel.Add(iconBox);
            panel.Add(textPanel);

            var okButton = new NButton("OK");
            okButton.Click += b => window.Close();

            var rootPanel = new NStackPanel { Direction = Nevron.Nov.Layout.ENHVDirection.TopToBottom };
            rootPanel.Add(panel);
            rootPanel.Add(okButton);

            window.Content = rootPanel;
            window.PositionRelativeToScreen(ENContentAlignment.MiddleCenter, new NPoint(0, 0));
            window.Open();
        }

        /// <summary>NamePrompt: окно с NTextBox (по спецификации).</summary>
        private string? ShowNamePrompt()
        {
            string? name = null;

            var window = NApplication.CreateTopLevelWindow();
            window.SetupDialogWindow("Новый рекорд!", false);
            window.CloseOnEscape = true;

            var label = new NLabel("Введите ваше имя:");
            var box = new NTextBox("Игрок");

            var okButton = new NButton("OK");
            okButton.Click += b =>
            {
                name = string.IsNullOrWhiteSpace(box.Text) ? "Аноним" : box.Text.Trim();
                window.Close();
            };
            var cancelButton = new NButton("Отмена");
            cancelButton.Click += b => window.Close();

            var buttons = new NStackPanel { Direction = Nevron.Nov.Layout.ENHVDirection.LeftToRight };
            buttons.Add(okButton);
            buttons.Add(cancelButton);

            var panel = new NStackPanel { Direction = Nevron.Nov.Layout.ENHVDirection.TopToBottom };
            panel.Padding = new NMargins(14);
            panel.Add(label);
            panel.Add(box);
            panel.Add(buttons);

            window.Content = panel;
            window.PositionRelativeToScreen(ENContentAlignment.MiddleCenter, new NPoint(0, 0));
            window.Open();

            return name;
        }

        /// <summary>Победа: NamePrompt при попадании в топ-5, затем Records.</summary>
        private void OnWon()
        {
            if (_engine.Difficulty == DifficultyLevel.Custom) return;
            double seconds = _engine.Elapsed.TotalSeconds;
            bool isNewRecord = _engine.Records.Any(r => Math.Abs(r.TimeSeconds - seconds) < 0.1);
            if (isNewRecord)
            {
                var name = ShowNamePrompt();
                if (name != null && _recordStore is JsonRecordStore json)
                    json.RenameRecord(_engine.Difficulty, seconds, name);
            }
            ShowRecords();
        }
    }
}
