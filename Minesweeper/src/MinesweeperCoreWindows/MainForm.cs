using CoreWindowsWrapper;
using Diga.Core.Api.Win32;
using MinesweeperCore.Abstractions;
using MinesweeperCore.Domain;
using MinesweeperCore.Engine;
using MinesweeperCore.Events;
using MinesweeperCore.Infrastructure;

namespace MinesweeperCoreWindows
{
    /// <summary>
    /// Главное окно «Сапёра» на CoreWindowsWrapper (нативные Win32-контролы).
    /// Меню — NativeMenu; поле, LED-экраны и смайлик рисуются в Paint (пакет не даёт
    /// ни «холста», ни GDI+ — картинка выводится через SetDIBitsToDevice с
    /// бикубическим ресемплингом 64→24, результат кэшируется).
    /// </summary>
    internal class MainForm : NativeWindow
    {
        private readonly GameEngine _engine;
        private readonly IRecordStore _recordStore;

        private readonly NativeTimer _timer = new() { Interval = 100 };
        private readonly NativeTimer _longPressTimer = new() { Interval = 500 };

        private CellPoint? _triggerCell;
        private CellPoint? _longPressCell;
        private bool _isLeftDown;
        private bool _suppressNextMouseUp;
        private string _smiley = "smiley";

        // Кэш ресемплинга: (имя, ширина, высота) → готовая картинка BGRA.
        private readonly Dictionary<(string Name, int W, int H), byte[]> _imageCache = new();
        private readonly Dictionary<string, PngImage> _originals = new();

        private readonly float _scale;
        private readonly int _cellSize;
        private readonly int _topHeight;
        private readonly int _digitW;
        private readonly int _digitH;

        private const string ControlsHelpText =
            "ЛКМ — открыть клетку; повторный ЛКМ по открытой цифре — аккорд (открыть соседей)." + "\n" +
            "ПКМ — метка: флаг → вопрос → пусто." + "\n" +
            "Ctrl+ЛКМ или долгое нажатие (~0,5 с) — то же, что ПКМ.";

        public MainForm()
        {
            try
            {
                _recordStore = new JsonRecordStore();
                _engine = new GameEngine(new SystemRandomProvider(), _recordStore);

                Text = "Сапёр";

                // Системный масштаб фиксируется при запуске (события смены DPI в пакете нет).
                uint dpi = Win32Gdi.GetDpiForSystem();
                if (dpi == 0) dpi = 96;
                _scale = dpi / 96f;
                _cellSize = (int)Math.Round(24 * _scale);
                _topHeight = (int)Math.Round(48 * _scale);
                _digitW = (int)Math.Round(24 * _scale);
                _digitH = (int)Math.Round(32 * _scale);

                try
                {
                    IconFile = System.IO.Path.Combine(AppContext.BaseDirectory, "Resources", "icon.ico");
                }
                catch
                {
                    // иконка не критична
                }

                // Меню из пакета.
                var menu = new NativeMenu("mainMenu", "MainMenu");
                var gameMenu = new NativeMenuItem("gameMenu", "Игра");
                menu.Items.Add(gameMenu);
                AddItem(gameMenu, "Новая игра", () => StartGame(_engine.Settings));
                AddSeparator(gameMenu);
                AddItem(gameMenu, "Новичок", () => StartGame(DifficultyPresets.Beginner));
                AddItem(gameMenu, "Любитель", () => StartGame(DifficultyPresets.Intermediate));
                AddItem(gameMenu, "Профессионал", () => StartGame(DifficultyPresets.Expert));
                AddSeparator(gameMenu);
                AddItem(gameMenu, "Выход", Close);

                var helpMenu = new NativeMenuItem("helpMenu", "Справка");
                menu.Items.Add(helpMenu);
                AddItem(helpMenu, "Лучшие результаты", () => new RecordsWindow(_recordStore).ShowRecords(this));
                AddSeparator(helpMenu);
                AddItem(helpMenu, "Управление", ShowControlsHelp);
                AddSeparator(helpMenu);
                AddItem(helpMenu, "О программе", () => new AboutWindow().ShowModal(this));

                Menu = menu;

                // Таймеры пакета.
                _timer.Tick += (_, _) => Invalidate();
                _longPressTimer.Tick += OnLongPressTick;
                Controls.Add(_timer);
                Controls.Add(_longPressTimer);

                // Ввод и отрисовка — на уровне окна (пакет даёт события мыши с координатами).
                MouseDown += OnMouseDown;
                MouseUp += OnMouseUp;
                Paint += OnPaint;
                Destroyed += (_, _) => { _timer.StopTimer(); _longPressTimer.StopTimer(); };

                _engine.CellChanged += (_, _) => Invalidate();
                _engine.CellsRevealed += (_, _) => Invalidate();
                _engine.GameStateChanged += OnGameStateChanged;
                _engine.BoardGenerated += (_, _) => Invalidate();

                Create += (_, _) =>
                {
                    StartGame(DifficultyPresets.Beginner);
                    _timer.StartTimer();
                };
            }
            catch (Exception ex)
            {
                // Выводим ошибку в отладочный вывод (смотрите в окне "Вывод" Visual Studio)
                //System.Diagnostics.Debug.WriteLine($"[OnPaint] Исключение: {ex}");
                
                // Можно также показать сообщение, чтобы точно увидеть ошибку
                MessageBox.Show(Handle, ex.ToString(), "Ошибка конструктора");
            }
        }

        private static void AddItem(NativeMenuItem parent, string text, Action action)
        {
            var item = new NativeMenuItem(text, text);
            item.Click += (_, _) => action();
            parent.Items.Add(item);
        }

        private static void AddSeparator(NativeMenuItem parent) =>
            parent.Items.Add(new NativeMenuItem { IsSeparator = true });

        private void ShowControlsHelp() =>
            MessageBox.Show(Handle, ControlsHelpText, "Управление");

        // --- Геометрия ---

        private int BoardWidth => _engine.Width * _cellSize;
        private int BoardHeight => _engine.Height * _cellSize;

        private (int X, int Y, int W, int H) SmileyRect => (
            X: BoardWidth / 2 - (int)Math.Round(16 * _scale),
            Y: _topHeight / 2 - (int)Math.Round(16 * _scale),
            W: (int)Math.Round(32 * _scale),
            H: (int)Math.Round(32 * _scale));

        private CellPoint? ToCellPoint(int x, int y)
        {
            int cy = (y - _topHeight) / _cellSize;
            int cx = x / _cellSize;
            if (cx < 0 || cx >= _engine.Width || cy < 0 || cy >= _engine.Height)
                return null;
            return new CellPoint(cx, cy);
        }

        private void StartGame(GameSettings settings)
        {
		try
		{
	            _triggerCell = null;
	            StopLongPress();
	            _engine.StartNewGame(settings);
	
	            // Окно подстраивается под поле и не растягивается мышью (стиль окна пакета — фиксированный).
	            var windowRect = GetWindowRectByClientRect(new Rect(0, 0, BoardWidth, _topHeight + BoardHeight));
	            Win32Gdi.SetWindowPos(Handle, IntPtr.Zero, 0, 0, windowRect.Width, windowRect.Height, Win32Gdi.SWP_NOMOVE | Win32Gdi.SWP_NOZORDER);
	
	            _smiley = "smiley";
	            Invalidate();
            }
            catch (Exception ex)
            {
                // Выводим ошибку в отладочный вывод (смотрите в окне "Вывод" Visual Studio)
                //System.Diagnostics.Debug.WriteLine($"[OnPaint] Исключение: {ex}");
                
                // Можно также показать сообщение, чтобы точно увидеть ошибку
                MessageBox.Show(Handle, ex.ToString(), "Ошибка отрисовки");
            }
        }

        // --- Ввод: действия по отпусканию кнопки мыши ---

        private void OnMouseDown(object? sender, MouseClickPositionEventArgs e)
        {
            if (e.MouseButton.HasFlag(MouseKey.MK_LBUTTON))
            {
                _isLeftDown = true;
                _suppressNextMouseUp = false;

                // Смайлик «о» — при зажатии ЛКМ над полем (кроме Won/Lost).
                if (_engine.State is GameState.InProgress or GameState.NotStarted)
                {
                    var cell = ToCellPoint(e.Point.X, e.Point.Y);
                    if (cell != null)
                    {
                        _smiley = "smiley_oh";
                        _longPressCell = cell;
                        _longPressTimer.StartTimer();
                        Invalidate();
                    }
                }
            }
        }

        private void OnMouseUp(object? sender, MouseClickPositionEventArgs e)
        {
            StopLongPress();

            if (e.MouseButton.HasFlag(MouseKey.MK_LBUTTON))
            {
                _isLeftDown = false;

                // Долгое нажатие уже поставило метку — подавляем открытие.
                if (_suppressNextMouseUp)
                {
                    _suppressNextMouseUp = false;
                    ResetSmiley();
                    return;
                }

                ResetSmiley();

                // Клик по смайлику — новая игра.
                var (sx, sy, sw, sh) = SmileyRect;
                if (e.Point.X >= sx && e.Point.X < sx + sw && e.Point.Y >= sy && e.Point.Y < sy + sh)
                {
                    StartGame(_engine.Settings);
                    return;
                }

                var cell = ToCellPoint(e.Point.X, e.Point.Y);
                if (cell is null)
                    return;

                if (Win32Gdi.IsKeyPressed(Win32Gdi.VK_CONTROL))
                {
                    // Ctrl+ЛКМ = то же, что ПКМ (метка).
                    _engine.CycleMark(cell.Value);
                }
                else if (_engine.GetCell(cell.Value).State == CellState.Opened)
                {
                    // ЛКМ по открытой цифре — аккорд.
                    _engine.Chord(cell.Value);
                }
                else
                {
                    _engine.OpenCell(cell.Value);
                }
            }
            else if (e.MouseButton.HasFlag(MouseKey.MK_RBUTTON))
            {
                // ПКМ: метка (флаг → вопрос → пусто).
                var cell = ToCellPoint(e.Point.X, e.Point.Y);
                if (cell is null)
                    return;
                _engine.CycleMark(cell.Value);
            }
        }

        private void OnLongPressTick(object? sender, EventArgs e)
        {
            StopLongPress();
            if (!_isLeftDown || _longPressCell is not CellPoint cell)
                return;
            if (_engine.State is GameState.Won or GameState.Lost)
                return;

            // Метка долгим нажатием; последующий MouseUp подавляется.
            _suppressNextMouseUp = true;
            ResetSmiley();
            _engine.CycleMark(cell);
        }

        private void StopLongPress()
        {
            _longPressTimer.StopTimer();
            _longPressCell = null;
        }

        private void ResetSmiley() =>
            _smiley = _engine.State switch
            {
                GameState.Won => "smiley_win",
                GameState.Lost => "smiley_lose",
                _ => "smiley"
            };

        private void OnGameStateChanged(object? sender, GameStateChangedEventArgs e)
        {
            if (e.NewState == GameState.Won)
            {
                _smiley = "smiley_win";
                if (_engine.Difficulty != DifficultyLevel.Custom)
                {
                    // Ядро уже сохранило рекорд, если время попало в топ-5.
                    bool isNewRecord = _engine.Records.Any(r => Math.Abs(r.TimeSeconds - _engine.Elapsed.TotalSeconds) < 0.1);
                    if (isNewRecord)
                    {
                        var prompt = new NamePromptWindow();
                        prompt.ShowModal(this);
                        if (prompt.ResultOk)
                        {
                            _engine.PlayerName = prompt.PlayerName;
                            if (_recordStore is JsonRecordStore jsonStore)
                                jsonStore.RenameRecord(_engine.Difficulty, _engine.Elapsed.TotalSeconds, prompt.PlayerName);
                        }
                    }
                    new RecordsWindow(_recordStore).ShowModal(this);
                }
            }
            else if (e.NewState == GameState.Lost)
            {
                _smiley = "smiley_lose";
                _triggerCell = e.TriggerCell?.Position;
            }

            Invalidate();
        }

        // --- Отрисовка ---

        private void OnPaint(object? sender, PaintEventArgs e)
        {
            try
            {
                var hdc = e.PaintObject.Hdc;

                // LED-счётчик мин.
                int remaining = _engine.RemainingMines;
                string counter = remaining >= 0
                    ? Math.Clamp(remaining, 0, 999).ToString().PadLeft(3, '0')
                    : "-" + Math.Min(Math.Abs(remaining), 99).ToString().PadLeft(2, '0');
                DrawLed(hdc, 10 * _scale, counter);

                // LED-таймер.
                int seconds = Math.Min((int)_engine.Elapsed.TotalSeconds, 999);
                var timerRect = GetClientRect();
                DrawLed(hdc, timerRect.Right - 3 * _digitW - 10 * _scale, seconds.ToString().PadLeft(3, '0'));

                // Смайлик.
                var (sx, sy, sw, sh) = SmileyRect;
                int smileySize = (int)Math.Round(28 * _scale);
                Win32Gdi.Blit(hdc, sx, sy, sw, sh, GetImage(_smiley, smileySize, smileySize));

                // Поле.
                for (int x = 0; x < _engine.Width; x++)
                    for (int y = 0; y < _engine.Height; y++)
                    {
                        var info = _engine.GetCell(new CellPoint(x, y));
                        DrawCell(hdc, x * _cellSize, _topHeight + y * _cellSize, info);
                    }
            }
            catch (Exception ex)
            {
                // Выводим ошибку в отладочный вывод (смотрите в окне "Вывод" Visual Studio)
                //System.Diagnostics.Debug.WriteLine($"[OnPaint] Исключение: {ex}");
                
                // Можно также показать сообщение, чтобы точно увидеть ошибку
                MessageBox.Show(Handle, ex.ToString(), "Ошибка отрисовки");
            }
        }

        private void DrawLed(IntPtr hdc, double left, string text)
        {
            int x = (int)Math.Round(left);
            for (int i = 0; i < text.Length && i < 3; i++)
            {
                string name = text[i] == '-' ? "minus" : $"timer_{text[i]}";
                Win32Gdi.Blit(hdc, x + i * _digitW, (int)Math.Round(8 * _scale), _digitW, _digitH, GetImage(name, _digitW, _digitH));
            }
        }

        private void DrawCell(IntPtr hdc, int x, int y, CellInfo info)
        {
            void Draw(string name) => Win32Gdi.Blit(hdc, x, y, _cellSize, _cellSize, GetImage(name, _cellSize, _cellSize));

            switch (info.State)
            {
                case CellState.Closed:
                    Draw("cell_closed");
                    break;
                case CellState.Flagged:
                    Draw("cell_closed");
                    Draw("cell_flag");
                    break;
                case CellState.Question:
                    Draw("cell_closed");
                    Draw("cell_question");
                    break;
                case CellState.WrongFlag:
                    Draw("cell_wrong_flag");
                    break;
                case CellState.Opened:
                    if (info.Position == _triggerCell)
                    {
                        Draw("cell_exploded");
                    }
                    else
                    {
                        Draw("cell_empty");
                        if (info.Content == CellContent.Number && info.AdjacentMines is >= 1 and <= 8)
                            Draw($"digit_{info.AdjacentMines}");
                        else if (info.Content == CellContent.Mine)
                            Draw("bomb");
                    }
                    break;
            }

            // При победе ядру менять нечего: все Closed/Flagged/Question — гарантированно мины.
            if (_engine.State == GameState.Won
                && info.State is CellState.Closed or CellState.Flagged or CellState.Question)
            {
                Draw("cell_flag");
            }
        }

        /// <summary>Кэшированный ресемплинг ассета до заданного размера (бикубический, premultiplied alpha).</summary>
        private byte[] GetImage(string name, int width, int height)
        {
            var key = (name, width, height);
            if (_imageCache.TryGetValue(key, out var cached))
                return cached;

            if (!_originals.TryGetValue(name, out var original))
            {
                original = PngImage.Decode(Assets.GetPng(name));
                _originals[name] = original;
            }

            var resized = original.Resize(width, height);
            var bgra = resized.ToBgraRows();
            _imageCache[key] = bgra;
            return bgra;
        }
    }
}
