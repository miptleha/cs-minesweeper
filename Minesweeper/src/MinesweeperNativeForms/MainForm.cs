using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using Hawkynt.NativeForms;
using Hawkynt.NativeForms.Backends;
using Hawkynt.NativeForms.Drawing;
using MinesweeperCore.Abstractions;
using MinesweeperCore.Domain;
using MinesweeperCore.Engine;
using MinesweeperCore.Events;
using MinesweeperCore.Infrastructure;

namespace MinesweeperNativeForms;

/// <summary>
/// Кэш ассетов: PNG декодируется один раз (ImageDecoder пакета), затем
/// уменьшается качественным ресемплингом (бикубический Catmull-Rom) и
/// превращается в IImage через backend.CreateImage. Ключ — (имя, размер).
/// </summary>
internal static class Assets
{
    private static readonly Dictionary<string, int[]> _originals = new();
    private static readonly Dictionary<(string Name, int W, int H), IImage> _resampled = new();
    private static IPlatformBackend _backend = null!;

    public static void Init(IPlatformBackend backend) => _backend = backend;

    /// <summary>Оригинальный PNG 64×64 в ARGB-пикселях (для About — без ресемплинга).</summary>
    public static int[] GetOriginalPixels(string name)
    {
        if (_originals.TryGetValue(name, out var cached)) return cached;
        var decoded = ImageDecoder.Decode(Assets.GetPng(name));
        var pixels = decoded.Frames[0].Argb;
        _originals[name] = pixels;
        return pixels;
    }

    public static IImage GetOriginal(string name)
    {
        var px = GetOriginalPixels(name);
        return _backend.CreateImage(64, 64, px);
    }

    private static byte[] GetPng(string name) => PngResources.GetPng(name);

    /// <summary>Качественный ресемплинг 64×64 → (w, h), бикубический (Catmull-Rom), с кэшем.</summary>
    public static IImage GetResampled(string name, int w, int h)
    {
        var key = (name, w, h);
        if (_resampled.TryGetValue(key, out var cached)) return cached;

        var src = GetOriginalPixels(name);
        var dst = ResampleBicubic(src, 64, 64, w, h);
        var image = _backend.CreateImage(w, h, dst);
        _resampled[key] = image;
        return image;
    }

    /// <summary>Бикубический ресемплинг Catmull-Rom по обеим осям (ARGB, premultiply не нужен: альфа билинейна).</summary>
    private static int[] ResampleBicubic(int[] src, int sw, int sh, int dw, int dh)
    {
        // Промежуточный проход по X, затем по Y.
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
                    double w = CatmullRom(m - tx);
                    int p = src[y * sw + sx];
                    rr += w * ((p >> 16) & 0xFF);
                    gg += w * ((p >> 8) & 0xFF);
                    bb += w * (p & 0xFF);
                    aa += w * ((p >> 24) & 0xFF);
                    wSum += w;
                }
                tmp[y * dw + x] = Pack(rr / wSum, gg / wSum, bb / wSum, aa / wSum);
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
                    double w = CatmullRom(m - ty);
                    int p = tmp[sy * dw + x];
                    rr += w * ((p >> 16) & 0xFF);
                    gg += w * ((p >> 8) & 0xFF);
                    bb += w * (p & 0xFF);
                    aa += w * ((p >> 24) & 0xFF);
                    wSum += w;
                }
                result[y * dw + x] = Pack(rr / wSum, gg / wSum, bb / wSum, aa / wSum);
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

    private static int Pack(double r, double g, double b, double a)
    {
        int A = Math.Clamp((int)Math.Round(a), 0, 255);
        int R = Math.Clamp((int)Math.Round(r), 0, 255);
        int G = Math.Clamp((int)Math.Round(g), 0, 255);
        int B = Math.Clamp((int)Math.Round(b), 0, 255);
        return (A << 24) | (R << 16) | (G << 8) | B;
    }
}

/// <summary>
/// LED-индикатор: OwnerDrawnControl, рисующий 3 цифры (или минус + 2 цифры).
/// </summary>
internal sealed class LedDisplay : OwnerDrawnControl
{
    private int _value;
    private bool _allowMinus;

    public void SetValue(int value, bool allowMinus)
    {
        _value = value;
        _allowMinus = allowMinus;
        Invalidate();
    }

    protected override void OnPaint(Hawkynt.NativeForms.PaintEventArgs e)
    {
        var g = e.Graphics;
        // Чёрный фон LED
        g.FillRectangle(System.Drawing.Color.Black, new(0, 0, Width, Height));

        string s;
        int start;
        if (_allowMinus && _value < 0)
        {
            DrawLed(g, "minus", 0);
            s = Math.Min(Math.Abs(_value), 99).ToString("D2");
            start = 1;
        }
        else
        {
            s = Math.Clamp(_value, 0, 999).ToString("D3");
            start = 0;
        }
        for (int i = 0; i < 3 - start; i++)
            DrawLed(g, $"timer_{s[i]}", start + i);
    }

    private void DrawLed(IGraphics g, string name, int index)
    {
        var image = Assets.GetResampled(name, 24, 32);
        g.DrawImage(image, new(index * 24, 0, 24, 32));
    }
}

/// <summary>
/// Игровое поле: OwnerDrawnControl с клетками 24×24 вплотную.
/// Ввод — MouseDown/MouseUp (действия по отпусканию).
/// </summary>
internal sealed class BoardControl : OwnerDrawnControl
{
    private GameEngine _engine = null!;
    private CellPoint? _triggerCell;

    public event Action<CellPoint>? CellPressed;   // ЛКМ нажата (для смайлика «о»)
    public event Action<CellPoint, bool>? LeftReleased;  // ЛКМ отпущена над клеткой (второй аргумент — Ctrl зажат)
    public event Action<CellPoint>? RightReleased; // ПКМ отпущена над клеткой

    public void SetEngine(GameEngine engine) => _engine = engine;

    public void SetTriggerCell(CellPoint? trigger) => _triggerCell = trigger;

    protected override void OnMouseDown(Hawkynt.NativeForms.MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left)
        {
            var p = ToCellPoint(e.X, e.Y);
            if (p is CellPoint cp1) CellPressed?.Invoke(cp1);
        }
    }

    protected override void OnMouseUp(Hawkynt.NativeForms.MouseEventArgs e)
    {
        base.OnMouseUp(e);
        var p = ToCellPoint(e.X, e.Y);
        if (p == null) return;
        if (e.Button == MouseButtons.Left && p is CellPoint cp2) LeftReleased?.Invoke(cp2, e.Control);
        else if (e.Button == MouseButtons.Right && p is CellPoint cp3) RightReleased?.Invoke(cp3);
    }

    private CellPoint? ToCellPoint(int x, int y)
    {
        int cx = x / 24, cy = y / 24;
        if (cx < 0 || cy < 0 || cx >= _engine.Width || cy >= _engine.Height) return null;
        return new CellPoint(cx, cy);
    }

    protected override void OnPaint(Hawkynt.NativeForms.PaintEventArgs e)
    {
        if (_engine == null) return;
        var g = e.Graphics;
        for (int y = 0; y < _engine.Height; y++)
            for (int x = 0; x < _engine.Width; x++)
                DrawCell(g, _engine.GetCell(new CellPoint(x, y)));
    }

    /// <summary>Отрисовка клетки по таблице §18 docs/02-GAME-RULES.md.</summary>
    private void DrawCell(IGraphics g, CellInfo info)
    {
        var rect = new System.Drawing.Rectangle(info.Position.X * 24, info.Position.Y * 24, 24, 24);
        void Bg(string n) => g.DrawImage(Assets.GetResampled(n, 24, 24), rect);
        void Ov(string n) => g.DrawImage(Assets.GetResampled(n, 24, 24), rect);

        bool won = _engine.State == GameState.Won;
        if (won && info.State is CellState.Closed or CellState.Flagged or CellState.Question)
        {
            Bg("cell_closed");
            Ov("cell_flag");
            return;
        }

        switch (info.State)
        {
            case CellState.WrongFlag: Bg("cell_wrong_flag"); break;
            case CellState.Opened when info.Position == _triggerCell: Bg("cell_exploded"); break;
            case CellState.Opened when info.Content == CellContent.Mine: Bg("cell_empty"); Ov("bomb"); break;
            case CellState.Opened when info.Content == CellContent.Number: Bg("cell_empty"); Ov($"digit_{info.AdjacentMines}"); break;
            case CellState.Opened: Bg("cell_empty"); break;
            case CellState.Flagged: Bg("cell_closed"); Ov("cell_flag"); break;
            case CellState.Question: Bg("cell_closed"); Ov("cell_question"); break;
            default: Bg("cell_closed"); break;
        }
    }
}

/// <summary>
/// Кнопка-смайлик: OwnerDrawnControl 32×32 с изображением-состоянием.
/// </summary>
internal sealed class SmileyButton : OwnerDrawnControl
{
    private string _image = "smiley";
    public event Action? Clicked;

    public SmileyButton()
    {
        Width = 32;
        Height = 32;
    }

    public void SetImage(string name)
    {
        _image = name;
        Invalidate();
    }

    protected override void OnMouseUp(Hawkynt.NativeForms.MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left)
            Clicked?.Invoke();
    }

    protected override void OnPaint(Hawkynt.NativeForms.PaintEventArgs e)
    {
        e.Graphics.DrawImage(Assets.GetResampled(_image, 28, 28), new(2, 2, 28, 28));
    }
}

/// <summary>
/// Главная форма: меню MenuStrip, TopPanel (LED | смайлик | LED), поле.
/// </summary>
internal class MainForm : Form
{
    private GameEngine _engine = null!;
    private IRecordStore _recordStore = null!;
    private BoardControl _board = null!;
    private LedDisplay _mineLed = null!;
    private LedDisplay _timerLed = null!;
    private SmileyButton _smiley = null!;
        private readonly Hawkynt.NativeForms.Timer _uiTimer = new(); // таймер пакета
    private readonly Hawkynt.NativeForms.Timer _longPressTimer = new();
    private CellPoint? _longPressCell;
    private bool _suppressNextLeftUp;
    private CellPoint? _triggerCell;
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

        // Иконка окна — мина (та же картинка, что и на поле), без файла .ico.
        var bombPixels = Assets.GetOriginalPixels("bomb");
        SetIcon(64, 64, bombPixels);

        _recordStore = new JsonRecordStore();
        _engine = new GameEngine(new SystemRandomProvider(), _recordStore);
        _engine.CellChanged += OnCellChanged;
        _engine.CellsRevealed += OnCellsRevealed;
        _engine.BoardGenerated += OnBoardGenerated;
        _engine.GameStateChanged += OnGameStateChanged;

        BuildMenu();
        BuildTopPanel();
        BuildBoard();

        _uiTimer.Interval = 100;
        _uiTimer.Tick += (s, e) => UpdateTimer();

        _longPressTimer.Interval = 500;
        _longPressTimer.Tick += OnLongPressTick;

        StartGame(DifficultyPresets.Beginner);
    }

    /// <summary>Меню: MenuStrip + ToolStripMenuItem/ToolStripSeparator — идиома пакета.</summary>
    private void BuildMenu()
    {
        var menu = new MenuStrip();

        var game = new ToolStripMenuItem("Игра");
        game.DropDownItems.Add(new ToolStripMenuItem("Новая игра") { Tag = "new" });
        game.DropDownItems.Add(new ToolStripSeparator());
        game.DropDownItems.Add(new ToolStripMenuItem("Новичок") { Tag = "beginner" });
        game.DropDownItems.Add(new ToolStripMenuItem("Любитель") { Tag = "intermediate" });
        game.DropDownItems.Add(new ToolStripMenuItem("Профессионал") { Tag = "expert" });
        game.DropDownItems.Add(new ToolStripSeparator());
        game.DropDownItems.Add(new ToolStripMenuItem("Выход") { Tag = "exit" });

        var help = new ToolStripMenuItem("Справка");
        help.DropDownItems.Add(new ToolStripMenuItem("Лучшие результаты") { Tag = "records" });
        help.DropDownItems.Add(new ToolStripSeparator());
        help.DropDownItems.Add(new ToolStripMenuItem("Управление") { Tag = "controls" });
        help.DropDownItems.Add(new ToolStripSeparator());
        help.DropDownItems.Add(new ToolStripMenuItem("О программе") { Tag = "about" });

        // MenuStrip — OwnerDrawnControl: без явного размера и стыковки он не виден.
        menu.Dock = DockStyle.Top;
        menu.Height = 28;
        menu.Items.Add(game);
        menu.Items.Add(help);

        void OnItemClick(object? s, EventArgs e)
        {
            if (s is not ToolStripMenuItem item || item.Tag is not string tag) return;
            switch (tag)
            {
                case "new": StartGame(SettingsFor(_level)); break;
                case "beginner": StartGame(DifficultyPresets.Beginner); break;
                case "intermediate": StartGame(DifficultyPresets.Intermediate); break;
                case "expert": StartGame(DifficultyPresets.Expert); break;
                case "exit": Close(); break;
                case "records": ShowRecords(); break;
                case "controls": MessageBox.Show(this, ControlsHelpText, "Управление"); break;
                case "about": ShowAbout(); break;
            }
        }

        foreach (var top in menu.Items.OfType<ToolStripMenuItem>())
        {
            top.Click += OnItemClick;
            foreach (var sub in top.DropDownItems.OfType<ToolStripMenuItem>())
                sub.Click += OnItemClick;
        }

        Controls.Add(menu);
    }

    private static GameSettings SettingsFor(DifficultyLevel level) => level switch
    {
        DifficultyLevel.Intermediate => DifficultyPresets.Intermediate,
        DifficultyLevel.Expert => DifficultyPresets.Expert,
        _ => DifficultyPresets.Beginner,
    };

    /// <summary>TopPanel: LED-счётчик мин | смайлик | LED-таймер (LED к краям, смайлик по центру).</summary>
    private void BuildTopPanel()
    {
        const int menuHeight = 28;   // высота MenuStrip
        const int sideMargin = 10;   // отступы по бокам от поля
        int topY = menuHeight + 6;

        _mineLed = new LedDisplay { Left = sideMargin, Top = topY, Width = 72, Height = 32 };

        _smiley = new SmileyButton { Top = topY };
        _smiley.Clicked += () => StartGame(SettingsFor(_level));

        _timerLed = new LedDisplay { Top = topY, Width = 72, Height = 32 };

        Controls.Add(_mineLed);
        Controls.Add(_smiley);
        Controls.Add(_timerLed);
    }

    private void BuildBoard()
    {
        _board = new BoardControl { Left = 10, Top = 70 };
        _board.SetEngine(_engine);
        _board.CellPressed += OnCellPressed;
        _board.LeftReleased += OnLeftReleased;
        _board.RightReleased += OnRightReleased;
        Controls.Add(_board);
    }

    private void StartGame(GameSettings settings)
    {
        _triggerCell = null;
        _longPressCell = null;
        _suppressNextLeftUp = false;
        _level = DifficultyPresets.GetLevel(settings);

        _engine.StartNewGame(settings);
        _board.SetTriggerCell(null);

        // Размер окна подстраивается под поле: меню + TopPanel + Board, без лишних марджинов.
        const int menuHeight = 28;
        const int sideMargin = 10;
        const int bottomMargin = 10;
        int width = _engine.Width * 24 + sideMargin * 2;
        int height = menuHeight + 6 + 32 + 4 + _engine.Height * 24 + bottomMargin;
        ClientSize = new(width, height);

        // LED-экраны разъезжаются к краям, смайлик остаётся по центру.
        int topY = menuHeight + 6;
        _mineLed.Left = sideMargin;
        _mineLed.Top = topY;
        _timerLed.Left = width - 72 - sideMargin;
        _timerLed.Top = topY;
        _smiley.Left = (width - 32) / 2;
        _smiley.Top = topY;
        _board.Left = sideMargin;
        _board.Top = menuHeight + 6 + 32 + 4;
        _board.Width = _engine.Width * 24;
        _board.Height = _engine.Height * 24;

        SetSmiley("smiley");
        UpdateMineCounter();
        UpdateTimer();
        _board.Invalidate();
    }

    private void SetSmiley(string name) => _smiley.SetImage(name);

    private void UpdateMineCounter() => _mineLed.SetValue(_engine.RemainingMines, true);
    private void UpdateTimer() => _timerLed.SetValue(Math.Min((int)_engine.Elapsed.TotalSeconds, 999), false);

    // --- События ядра ---

    private void OnCellChanged(object? s, CellChangedEventArgs e) { UpdateMineCounter(); _board.Invalidate(); }
    private void OnCellsRevealed(object? s, CellsRevealedEventArgs e) { UpdateMineCounter(); _board.Invalidate(); }
    private void OnBoardGenerated(object? s, BoardGeneratedEventArgs e) => UpdateMineCounter();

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
                _board.SetTriggerCell(_triggerCell);
                break;
        }
        UpdateMineCounter();
        UpdateTimer();
        _board.Invalidate();

        if (e.NewState == GameState.Won)
            OnWon();
    }

    // --- Ввод ---

    private void OnCellPressed(CellPoint point)
    {
        // Долгое нажатие ЛКМ (~0,5 с) — метка (эквивалент ПКМ).
        _longPressCell = point;
        _longPressTimer.Stop();
        _longPressTimer.Start();

        // Смайлик «о» — при зажатии ЛКМ над полем.
        if (_engine.State is GameState.InProgress or GameState.NotStarted)
            SetSmiley("smiley_oh");
    }

    private void OnLongPressTick(object? s, EventArgs e)
    {
        _longPressTimer.Stop();
        if (_longPressCell is CellPoint cell && _engine.State is GameState.InProgress or GameState.NotStarted)
        {
            _suppressNextLeftUp = true;
            ResetSmileyForCurrentState();
            _engine.CycleMark(cell);
            UpdateMineCounter();
            _board.Invalidate();
        }
    }

    private void ResetSmileyForCurrentState() => SetSmiley(_engine.State switch
    {
        GameState.Won => "smiley_win",
        GameState.Lost => "smiley_lose",
        _ => "smiley",
    });

    private void OnLeftReleased(CellPoint point, bool ctrlDown)
    {
        if (_suppressNextLeftUp)
        {
            _suppressNextLeftUp = false;
            _longPressCell = null;
            ResetSmileyForCurrentState();
            return;
        }

        _longPressTimer.Stop();
        _longPressCell = null;
        ResetSmileyForCurrentState();

        if (_engine.State is not (GameState.InProgress or GameState.NotStarted)) return;

        // Ctrl+ЛКМ — метка (то же, что ПКМ; модификатор приходит с MouseEventArgs пакета).
        if (ctrlDown)
        {
            _engine.CycleMark(point);
            UpdateMineCounter();
            _board.Invalidate();
            return;
        }

        if (_engine.GetCell(point).State == CellState.Opened)
            _engine.Chord(point);
        else
            _engine.OpenCell(point);

        UpdateMineCounter();
        _board.Invalidate();
    }

    private void OnRightReleased(CellPoint point)
    {
        _engine.CycleMark(point);
        UpdateMineCounter();
        _board.Invalidate();
    }

    // --- Диалоги: модальные формы пакета (Form.ShowDialog) ---

    /// <summary>Records: TabControl + DataGridView с колонками пакета.</summary>
    private void ShowRecords()
    {
        var form = new Form
        {
            Text = "Лучшие результаты",
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            StartPosition = FormStartPosition.CenterParent,
            ClientSize = new(400, 280),
        };

        var tabs = new TabControl { Left = 8, Top = 8, Width = 384, Height = 232 };
        string[] names = { "Новичок", "Любитель", "Профессионал" };
        var levels = new[] { DifficultyLevel.Beginner, DifficultyLevel.Intermediate, DifficultyLevel.Expert };

        for (int i = 0; i < 3; i++)
        {
            var records = _recordStore.LoadRecords(levels[i]).ToList();
            var rows = records.Select((r, idx) => new RecordRow
            {
                Rank = (idx + 1).ToString(),
                PlayerName = string.IsNullOrWhiteSpace(r.PlayerName) ? "Аноним" : r.PlayerName,
                TimeDisplay = $"{r.TimeSeconds:F1} сек",
            }).ToList();

            var grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                ShowRowHeaders = false,
                ShowGridLines = true,
            };
            grid.Columns.Add(new DataGridViewColumn("#", row => (row as RecordRow)?.Rank ?? "") { Width = 50 });
            grid.Columns.Add(new DataGridViewColumn("Имя", row => (row as RecordRow)?.PlayerName ?? "") { Width = 210 });
            grid.Columns.Add(new DataGridViewColumn("Время", row => (row as RecordRow)?.TimeDisplay ?? "") { Width = 100 });
            foreach (var row in rows)
                grid.Items.Add(row);

            var page = new TabPage(names[i]);
            page.Controls.Add(grid);
            tabs.TabPages.Add(page);
        }

        var ok = new Button { Text = "OK", Left = 160, Top = 246, Width = 80, Height = 28 };
        ok.Click += (s, e) => form.Close();
        form.AcceptButton = ok;

        form.Controls.Add(tabs);
        form.Controls.Add(ok);
        form.ShowDialog(this);
    }

    private sealed class RecordRow
    {
        public string Rank { get; set; } = "";
        public string PlayerName { get; set; } = "";
        public string TimeDisplay { get; set; } = "";
    }

    /// <summary>About: мина 64×64 без ресемплинга + LinkLabel пакета.</summary>
    private void ShowAbout()
    {
        var form = new Form
        {
            Text = "О программе",
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            StartPosition = FormStartPosition.CenterParent,
            ClientSize = new(380, 200),
        };

        var icon = new PictureBox
        {
            Image = Assets.GetOriginal("bomb"), // 64×64 без ресемплинга
            Left = 16,
            Top = 16,
            Width = 64,
            Height = 64,
            SizeMode = PictureBoxSizeMode.StretchImage,
        };

        var title = new Label { Text = "Сапёр", Left = 96, Top = 14, Width = 200, Height = 28 };
        var desc = new Label { Text = "Классическая игра «Сапёр».", Left = 96, Top = 44, Width = 260, Height = 18 };
        var author = new Label { Text = "Автор: miptleha.", Left = 96, Top = 64, Width = 260, Height = 18 };

        var link = new LinkLabel
        {
            Text = "Скачать последнюю версию с GitHub",
            Left = 16,
            Top = 104,
            Width = 340,
            Height = 20,
        };
        link.LinkClicked += (s, e) =>
        {
            try { Process.Start(new ProcessStartInfo { FileName = "https://github.com/miptleha/cs-minesweeper", UseShellExecute = true }); }
            catch { /* браузер недоступен — игнорируем */ }
        };

        var ok = new Button { Text = "OK", Left = 284, Top = 160, Width = 80, Height = 28 };
        ok.Click += (s, e) => form.Close();
        form.AcceptButton = ok;

        form.Controls.Add(icon);
        form.Controls.Add(title);
        form.Controls.Add(desc);
        form.Controls.Add(author);
        form.Controls.Add(link);
        form.Controls.Add(ok);
        form.ShowDialog(this);
    }

    /// <summary>NamePrompt: модальная форма с TextBox (по спецификации).</summary>
    private string? ShowNamePrompt()
    {
        var form = new Form
        {
            Text = "Новый рекорд!",
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            StartPosition = FormStartPosition.CenterParent,
            ClientSize = new(320, 130),
        };

        var label = new Label { Text = "Введите ваше имя:", Left = 14, Top = 14, Width = 280, Height = 18 };
        var box = new TextBox { Text = "Игрок", Left = 14, Top = 38, Width = 290, Height = 24 };

        string? name = null;
        var ok = new Button { Text = "OK", Left = 120, Top = 84, Width = 80, Height = 28 };
        ok.Click += (s, e) => { name = string.IsNullOrWhiteSpace(box.Text) ? "Аноним" : box.Text.Trim(); form.Close(); };
        var cancel = new Button { Text = "Отмена", Left = 210, Top = 84, Width = 80, Height = 28 };
        cancel.Click += (s, e) => form.Close();

        form.Controls.Add(label);
        form.Controls.Add(box);
        form.Controls.Add(ok);
        form.Controls.Add(cancel);
        form.ShowDialog(this);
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
