using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using MinesweeperCore.Abstractions;
using MinesweeperCore.Domain;
using MinesweeperCore.Engine;
using MinesweeperCore.Events;
using MinesweeperCore.Infrastructure;
using Myra;
using Myra.Graphics2D;
using Myra.Graphics2D.Brushes;
using Myra.Graphics2D.TextureAtlases;
using Myra.Graphics2D.UI;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace MinesweeperMyra;

/// <summary>
/// LED-дисплей из трёх Image (минус + цифры timer_N).
/// </summary>
internal sealed class LedDisplay : HorizontalStackPanel
{
    private readonly Image[] _digits = new Image[3];

    public LedDisplay()
    {
        Spacing = 0;
        for (int i = 0; i < 3; i++)
        {
            _digits[i] = new Image { Width = 24, Height = 32 };
            Widgets.Add(_digits[i]);
        }
        Background = new SolidBrush(Color.Black);
    }

    public void SetValue(int value, bool allowMinus)
    {
        string s;
        int start;
        if (allowMinus && value < 0)
        {
            // Знак минуса занимает одну позицию (как в Windows XP).
            _digits[0].Renderable = MakeRegion("minus");
            s = Math.Min(Math.Abs(value), 99).ToString("D2");
            start = 1;
        }
        else
        {
            s = Math.Clamp(value, 0, 999).ToString("D3");
            start = 0;
        }
        for (int i = 0; i < 3 - start; i++)
            _digits[start + i].Renderable = MakeRegion($"timer_{s[i]}");
    }

    private static TextureRegion MakeRegion(string name) => new(Assets.GetResampled(name, 24, 32));
}

/// <summary>
/// Загрузка и кэш ассетов: PNG читается из Content, затем уменьшается
/// до целевого размера качественным ресемплингом.
/// </summary>
internal static class Assets
{
    private static Game? _game;
    private static readonly Dictionary<string, Texture2D> _originals = new();
    private static readonly Dictionary<(string Name, int W, int H), Texture2D> _resampled = new();

    public static void Init(Game game) => _game = game;

    /// <summary>Оригинальная текстура 64×64 (для About — без ресемплинга).</summary>
    public static Texture2D GetOriginal(string name)
    {
        if (_originals.TryGetValue(name, out var cached)) return cached;
        var tex = _game!.Content.Load<Texture2D>(name);
        _originals[name] = tex;
        return tex;
    }

    /// <summary>
    /// Качественный ресемплинг 64×64 → (w, h): рендерим спрайт в RenderTarget2D
    /// с линейной фильтрацией (GPU-аналог HighQualityBicubic; nearest не используется).
    /// Результат кэшируется по (имя, размер).
    /// </summary>
    public static Texture2D GetResampled(string name, int w, int h)
    {
        var key = (name, w, h);
        if (_resampled.TryGetValue(key, out var cached)) return cached;

        var device = _game!.GraphicsDevice;
        var source = GetOriginal(name);
        var prevTargets = device.GetRenderTargets();
        var prevDepth = device.DepthStencilState;
        var prevBlend = device.BlendState;

        using var target = new RenderTarget2D(device, w, h, false, SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.DiscardContents);
        device.SetRenderTarget(target);
        device.Clear(Color.Transparent);
        using var sb = new SpriteBatch(device);
        sb.Begin(samplerState: SamplerState.LinearClamp);
        sb.Draw(source, new Rectangle(0, 0, w, h), Color.White);
        sb.End();

        device.SetRenderTargets(prevTargets);
        device.DepthStencilState = prevDepth;
        device.BlendState = prevBlend;

        var data = new Color[w * h];
        target.GetData(data);
        var result = new Texture2D(device, w, h);
        result.SetData(data);
        _resampled[key] = result;
        return result;
    }
}

/// <summary>
/// Клетка поля: контейнер с фоном и наложением (флаг/цифра/мина).
/// </summary>
internal sealed class CellWidget : Panel
{
    public CellPoint Position { get; }
    public Image BgImage { get; } = new();
    public Image OvImage { get; } = new();

    public CellWidget(CellPoint position)
    {
        Position = position;
        Widgets.Add(BgImage);
        Widgets.Add(OvImage);
    }
}

public class MinesweeperGame : Game
{
    private readonly GraphicsDeviceManager _graphics;
    private Desktop? _desktop;

    private GameEngine _engine = null!;
    private IRecordStore _recordStore = null!;

    // Виджеты
    private Grid _root = null!;
    private Grid _boardGrid = null!;
    private Grid _topGrid = null!;
    private LedDisplay _mineLed = null!;
    private LedDisplay _timerLed = null!;
    private Button _smileyButton = null!;
    private readonly Dictionary<CellPoint, CellWidget> _cells = new();

    private string _smiley = "smiley";
    private CellPoint? _triggerCell;

    // Ввод по отпусканию (семантика Click/MouseUp)
    private MouseState _prevMouse;
    private bool _suppressNextLeftUp;
    private CellPoint? _longPressCell;
    private int _longPressStartMs;

    private DifficultyLevel _level = DifficultyLevel.Beginner;

    private const string ControlsHelpText =
        "ЛКМ — открыть клетку; повторный ЛКМ по открытой цифре — аккорд (открыть соседей).\n" +
        "ПКМ — метка: флаг → вопрос → пусто.\n" +
        "Ctrl+ЛКМ или долгое нажатие (~0,5 с) — то же, что ПКМ.";

    public MinesweeperGame()
    {
        _graphics = new GraphicsDeviceManager(this);
        Content.RootDirectory = "Content";
        IsMouseVisible = true;
        Window.AllowUserResizing = false;
    }

    protected override void Initialize()
    {
        Window.Title = "Сапёр";
        MyraEnvironment.Game = this;

        _recordStore = new JsonRecordStore();
        _engine = new GameEngine(new SystemRandomProvider(), _recordStore);
        _engine.CellChanged += OnCellChanged;
        _engine.CellsRevealed += OnCellsRevealed;
        _engine.BoardGenerated += OnBoardGenerated;
        _engine.GameStateChanged += OnGameStateChanged;

        Assets.Init(this);

        _desktop = new Desktop();
        BuildUi();

        StartGame(DifficultyPresets.Beginner);
        base.Initialize();
    }

    /// <summary>Строит UI: меню (Desktop.MenuBar), TopPanel (LED|смайлик|LED), поле.</summary>
    private void BuildUi()
    {
        _root = new Grid();
        _root.RowsProportions.Add(new Proportion(ProportionType.Auto)); // меню-строка (Desktop.MenuBar рисуется отдельно, резерв не нужен)
        _root.RowsProportions.Add(new Proportion(ProportionType.Auto)); // TopPanel
        _root.RowsProportions.Add(new Proportion(ProportionType.Auto)); // Board

        BuildTopPanel();

        // Поле: Grid со строками/столбцами по 24 px, клетки вплотную.
        _boardGrid = new Grid();
        _root.Widgets.Add(_boardGrid);
        Grid.SetRow(_boardGrid, 2);

        _desktop!.Root = _root;
        BuildMenu();
    }

    /// <summary>Меню Myra: HorizontalMenu + MenuItem/MenuSeparator (Desktop.MenuBar).</summary>
    private void BuildMenu()
    {
        // Desktop.MenuBar — get-only и заполняется при раскладке: ищется первый
        // HorizontalMenu в дереве виджетов. Поэтому создаём меню сами и добавляем
        // его в корневой Grid (строка 0).
        var menu = new HorizontalMenu();
        Grid.SetRow(menu, 0);
        _root.Widgets.Add(menu);

        var gameMenu = new MenuItem { Id = "game", Text = "Игра" };
        gameMenu.Items.Add(new MenuItem("new", "Новая игра"));
        gameMenu.Items.Add(new MenuSeparator());
        gameMenu.Items.Add(new MenuItem("beginner", "Новичок"));
        gameMenu.Items.Add(new MenuItem("intermediate", "Любитель"));
        gameMenu.Items.Add(new MenuItem("expert", "Профессионал"));
        gameMenu.Items.Add(new MenuSeparator());
        gameMenu.Items.Add(new MenuItem("exit", "Выход"));

        var helpMenu = new MenuItem { Id = "help", Text = "Справка" };
        helpMenu.Items.Add(new MenuItem("records", "Лучшие результаты"));
        helpMenu.Items.Add(new MenuSeparator());
        helpMenu.Items.Add(new MenuItem("controls", "Управление"));
        helpMenu.Items.Add(new MenuSeparator());
        helpMenu.Items.Add(new MenuItem("about", "О программе"));

        menu.Items.Add(gameMenu);
        menu.Items.Add(helpMenu);

        void OnItemSelected(object? s, Myra.Events.MyraEventArgs e)
        {
            if (s is not MenuItem item) return;
            switch (item.Id)
            {
                case "new": StartGame(SettingsFor(_level)); break;
                case "beginner": StartGame(DifficultyPresets.Beginner); break;
                case "intermediate": StartGame(DifficultyPresets.Intermediate); break;
                case "expert": StartGame(DifficultyPresets.Expert); break;
                case "exit": Exit(); break;
                case "records": ShowRecords(); break;
                case "controls": ShowControls(); break;
                case "about": ShowAbout(); break;
            }
        }

        foreach (var top in menu.Items.OfType<MenuItem>())
        {
            top.Selected += OnItemSelected;
            foreach (var sub in top.Items.OfType<MenuItem>())
                sub.Selected += OnItemSelected;
        }
    }

    private static GameSettings SettingsFor(DifficultyLevel level) => level switch
    {
        DifficultyLevel.Intermediate => DifficultyPresets.Intermediate,
        DifficultyLevel.Expert => DifficultyPresets.Expert,
        _ => DifficultyPresets.Beginner,
    };

    /// <summary>TopPanel: LED-счётчик мин | смайлик (по центру) | LED-таймер.</summary>
    private void BuildTopPanel()
    {
        _topGrid = new Grid { Margin = new Thickness(10, 8, 10, 8) };
        _topGrid.ColumnsProportions.Add(new Proportion(ProportionType.Auto));   // LED1
        _topGrid.ColumnsProportions.Add(new Proportion(ProportionType.Fill));   // распорка
        _topGrid.ColumnsProportions.Add(new Proportion(ProportionType.Auto));   // смайлик
        _topGrid.ColumnsProportions.Add(new Proportion(ProportionType.Fill));   // распорка
        _topGrid.ColumnsProportions.Add(new Proportion(ProportionType.Auto));   // LED2
        _root.Widgets.Add(_topGrid);
        Grid.SetRow(_topGrid, 1);

        _mineLed = new LedDisplay();
        _mineLed.SetValue(0, true);
        _topGrid.Widgets.Add(_mineLed);
        Grid.SetColumn(_mineLed, 0);

        // Смайлик-кнопка Myra с Image-контентом.
        _smileyButton = new Button
        {
            Width = 32,
            Height = 32,
            Content = new Image { Width = 28, Height = 28 },
        };
        _topGrid.Widgets.Add(_smileyButton);
        Grid.SetColumn(_smileyButton, 2);
        _smileyButton.Click += (s, e) => StartGame(SettingsFor(_level));

        _timerLed = new LedDisplay();
        _timerLed.SetValue(0, false);
        _topGrid.Widgets.Add(_timerLed);
        Grid.SetColumn(_timerLed, 4);
    }

    private void StartGame(GameSettings settings)
    {
        _triggerCell = null;
        _longPressCell = null;
        _suppressNextLeftUp = false;
        _level = DifficultyPresets.GetLevel(settings);

        _engine.StartNewGame(settings);
        SetSmiley("smiley");
        RebuildBoard();
        ApplyWindowSize();
        UpdateMineCounter();
        UpdateTimer();
    }

    /// <summary>Пересобирает Grid поля под новый размер.</summary>
    private void RebuildBoard()
    {
        _boardGrid.Widgets.Clear();
        _boardGrid.ColumnsProportions.Clear();
        _boardGrid.RowsProportions.Clear();
        _cells.Clear();

        for (int x = 0; x < _engine.Width; x++)
            _boardGrid.ColumnsProportions.Add(new Proportion(ProportionType.Pixels, 24));
        for (int y = 0; y < _engine.Height; y++)
            _boardGrid.RowsProportions.Add(new Proportion(ProportionType.Pixels, 24));

        for (int y = 0; y < _engine.Height; y++)
            for (int x = 0; x < _engine.Width; x++)
            {
                var point = new CellPoint(x, y);
                var cell = new CellWidget(point);
                Grid.SetColumn(cell, x);
                Grid.SetRow(cell, y);
                _boardGrid.Widgets.Add(cell);
                _cells[point] = cell;
            }

        // Начальная отрисовка всех клеток.
        foreach (var pair in _cells)
            UpdateCellWidget(pair.Value, _engine.GetCell(pair.Key));
    }

    /// <summary>Обновление одной клетки по таблице §18 docs/02-GAME-RULES.md.</summary>
    private void UpdateCellWidget(CellWidget widget, CellInfo info)
    {
        void Bg(string name) => widget.BgImage.Renderable = new TextureRegion(Assets.GetResampled(name, 24, 24));
        void Ov(string? name) => widget.OvImage.Renderable = name == null ? null : new TextureRegion(Assets.GetResampled(name, 24, 24));

        // Победа: все закрытые клетки гарантированно мины — рисуем флаг (§17.1)
        bool won = _engine.State == GameState.Won;
        if (won && info.State is CellState.Closed or CellState.Flagged or CellState.Question)
        {
            Bg("cell_closed");
            Ov("cell_flag");
            return;
        }

        switch (info.State)
        {
            case CellState.WrongFlag:
                Bg("cell_wrong_flag"); Ov(null); break;

            case CellState.Opened when info.Position == _triggerCell:
                Bg("cell_exploded"); Ov(null); break;

            case CellState.Opened when info.Content == CellContent.Mine:
                Bg("cell_empty"); Ov("bomb"); break;

            case CellState.Opened when info.Content == CellContent.Number:
                Bg("cell_empty"); Ov($"digit_{info.AdjacentMines}"); break;

            case CellState.Opened:
                Bg("cell_empty"); Ov(null); break;

            case CellState.Flagged:
                Bg("cell_closed"); Ov("cell_flag"); break;

            case CellState.Question:
                Bg("cell_closed"); Ov("cell_question"); break;

            default:
                Bg("cell_closed"); Ov(null); break;
        }
    }

    private void ApplyWindowSize()
    {
        // Размер окна подстраивается под поле; окно не растягивается мышью.
        _graphics.PreferredBackBufferWidth = Math.Max(_engine.Width * 24 + 20, 320);
        _graphics.PreferredBackBufferHeight = _engine.Height * 24 + 48 + 24 + 40;
        _graphics.ApplyChanges();
    }

    private void SetSmiley(string name)
    {
        _smiley = name;
        if (_smileyButton.Content is Image img)
            img.Renderable = new TextureRegion(Assets.GetResampled(name, 28, 28));
    }

    private void UpdateMineCounter() => _mineLed.SetValue(_engine.RemainingMines, true);
    private void UpdateTimer() => _timerLed.SetValue(Math.Min((int)_engine.Elapsed.TotalSeconds, 999), false);

    // --- События ядра ---

    private void OnCellChanged(object? s, CellChangedEventArgs e) => UpdateCellWidget(GetCell(e.Change.Position), e.CellInfo);

    private void OnCellsRevealed(object? s, CellsRevealedEventArgs e)
    {
        foreach (var info in e.CellInfos)
            UpdateCellWidget(GetCell(info.Position), info);
    }

    private void OnBoardGenerated(object? s, BoardGeneratedEventArgs e) => UpdateMineCounter();

    private void OnGameStateChanged(object? s, GameStateChangedEventArgs e)
    {
        switch (e.NewState)
        {
            case GameState.Won:
                SetSmiley("smiley_win");
                foreach (var c in _cells.Values)
                    UpdateCellWidget(c, _engine.GetCell(c.Position));
                OnWon();
                break;
            case GameState.Lost:
                SetSmiley("smiley_lose");
                _triggerCell = e.TriggerCell?.Position;
                foreach (var c in _cells.Values)
                    UpdateCellWidget(c, _engine.GetCell(c.Position));
                break;
        }
        UpdateMineCounter();
        UpdateTimer();
    }

    private CellWidget GetCell(CellPoint p) => _cells[p];

    // --- Ввод: действия выполняются по отпусканию кнопки мыши ---

    protected override void Update(GameTime gameTime)
    {
        HandleMouseInput();
        UpdateTimer();
        base.Update(gameTime);
    }

    private bool IsMouseOverBoard(Point pos) => _boardGrid.Bounds.Contains(pos);

    private CellPoint? ToCellPoint(Point pos)
    {
        var local = pos - new Point(_boardGrid.Bounds.X, _boardGrid.Bounds.Y);
        int x = local.X / 24, y = local.Y / 24;
        if (x < 0 || y < 0 || x >= _engine.Width || y >= _engine.Height) return null;
        return new CellPoint(x, y);
    }

    private void HandleMouseInput()
    {
        if (_desktop == null) return;
        var m = Mouse.GetState();
        var pos = m.Position;

        // Модальное окно поверх — игровой ввод не обрабатываем.
        if (_desktop.HasModalWidget)
        {
            _prevMouse = m;
            return;
        }

        bool leftPressed = m.LeftButton == ButtonState.Pressed;
        bool prevLeftPressed = _prevMouse.LeftButton == ButtonState.Pressed;
        bool rightPressed = m.RightButton == ButtonState.Pressed;
        bool prevRightPressed = _prevMouse.RightButton == ButtonState.Pressed;
        bool leftJustDown = leftPressed && !prevLeftPressed;

        // Долгое нажатие ЛКМ (~0,5 с) — метка (эквивалент ПКМ).
        if (leftJustDown && IsMouseOverBoard(pos))
        {
            _longPressCell = ToCellPoint(pos);
            _longPressStartMs = Environment.TickCount;
        }

        if (leftPressed && _longPressCell is CellPoint lp
            && Environment.TickCount - _longPressStartMs >= 500
            && (_engine.State == GameState.InProgress || _engine.State == GameState.NotStarted))
        {
            _longPressCell = null;
            _suppressNextLeftUp = true;
            ResetSmileyForCurrentState();
            _engine.CycleMark(lp);
            UpdateMineCounter();
        }

        // Смайлик «о» — при зажатии ЛКМ над полем (и по закрытой, и по открытой клетке).
        if (leftJustDown && IsMouseOverBoard(pos)
            && (_engine.State == GameState.InProgress || _engine.State == GameState.NotStarted))
            SetSmiley("smiley_oh");

        // Сброс «о» при уходе курсора за пределы поля.
        if (_smiley == "smiley_oh" && leftPressed && !IsMouseOverBoard(pos))
            ResetSmileyForCurrentState();

        // Все игровые действия — по отпусканию кнопки.
        if (!leftPressed && prevLeftPressed)
            OnLeftUp(pos);
        if (!rightPressed && prevRightPressed)
            OnRightUp(pos);

        _prevMouse = m;
    }

    private void ResetSmileyForCurrentState() => SetSmiley(_engine.State switch
    {
        GameState.Won => "smiley_win",
        GameState.Lost => "smiley_lose",
        _ => "smiley",
    });

    private void OnLeftUp(Point pos)
    {
        if (_suppressNextLeftUp)
        {
            _suppressNextLeftUp = false;
            ResetSmileyForCurrentState();
            return;
        }

        ResetSmileyForCurrentState();
        _longPressCell = null;

        if (!IsMouseOverBoard(pos)) return;
        var point = ToCellPoint(pos);
        if (!point.HasValue) return;

        var kb = Keyboard.GetState();
        if (kb.IsKeyDown(Keys.LeftControl) || kb.IsKeyDown(Keys.RightControl))
        {
            _engine.CycleMark(point.Value); // Ctrl+ЛКМ — метка
        }
        else if (_engine.GetCell(point.Value).State == CellState.Opened)
        {
            _engine.Chord(point.Value); // ЛКМ по открытой цифре — аккорд
        }
        else
        {
            _engine.OpenCell(point.Value);
        }
        UpdateMineCounter();
    }

    private void OnRightUp(Point pos)
    {
        if (!IsMouseOverBoard(pos)) return;
        var point = ToCellPoint(pos);
        if (!point.HasValue) return;
        _engine.CycleMark(point.Value); // ПКМ — метка
        UpdateMineCounter();
    }

    // --- Диалоги: модальные окна Myra Window.ShowModal ---

    /// <summary>Окно Records: вкладки TabControl с таблицами топ-5.</summary>
    private void ShowRecords()
    {
        var tabs = new TabControl();
        string[] names = { "Новичок", "Любитель", "Профессионал" };
        var levels = new[] { DifficultyLevel.Beginner, DifficultyLevel.Intermediate, DifficultyLevel.Expert };

        for (int i = 0; i < 3; i++)
        {
            var grid = new Grid { Padding = new Thickness(8) };
            grid.ColumnsProportions.Add(new Proportion(ProportionType.Pixels, 40));  // #
            grid.ColumnsProportions.Add(new Proportion(ProportionType.Fill));          // Имя
            grid.ColumnsProportions.Add(new Proportion(ProportionType.Pixels, 90));  // Время

            // Заголовок таблицы
            string[] header = { "#", "Имя", "Время" };
            for (int c = 0; c < 3; c++)
            {
                var lbl = new Label { Text = header[c], TextColor = Color.Gray };
                Grid.SetColumn(lbl, c);
                grid.Widgets.Add(lbl);
            }

            var records = _recordStore.LoadRecords(levels[i]).ToList();
            for (int r = 0; r < Math.Max(records.Count, 1); r++)
            {
                string rank = (r + 1).ToString();
                string player = string.IsNullOrWhiteSpace(records[r].PlayerName) ? "Аноним" : records[r].PlayerName;
                string time = $"{records[r].TimeSeconds:F1} сек";

                var l1 = new Label { Text = rank };
                var l2 = new Label { Text = player };
                var l3 = new Label { Text = time };
                Grid.SetColumn(l1, 0); Grid.SetColumn(l2, 1); Grid.SetColumn(l3, 2);
                Grid.SetRow(l1, r + 1); Grid.SetRow(l2, r + 1); Grid.SetRow(l3, r + 1);
                grid.Widgets.Add(l1); grid.Widgets.Add(l2); grid.Widgets.Add(l3);
            }

            tabs.Items.Add(new TabItem(names[i], grid));
        }

        ShowDialog("Лучшие результаты", tabs, 340, 240);
    }

    /// <summary>Окно «Управление».</summary>
    private void ShowControls()
    {
        var panel = new VerticalStackPanel { Spacing = 6, Padding = new Thickness(12) };
        foreach (var line in ControlsHelpText.Split('\n'))
            panel.Widgets.Add(new Label { Text = line, Wrap = true });
        ShowDialog("Управление", panel, 430, 180);
    }

    /// <summary>Окно «О программе»: мина 64×64, текст, ссылка GitHub, OK.</summary>
    private void ShowAbout()
    {
        var panel = new Grid { Padding = new Thickness(16) };
        panel.ColumnsProportions.Add(new Proportion(ProportionType.Auto));
        panel.ColumnsProportions.Add(new Proportion(ProportionType.Fill));

        var icon = new Image
        {
            Renderable = new TextureRegion(Assets.GetOriginal("bomb")), // 64×64 без ресемплинга
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 0, 12, 0),
        };
        panel.Widgets.Add(icon);

        var text = new VerticalStackPanel { Spacing = 4 };
        text.Widgets.Add(new Label { Text = "Сапёр" });
        text.Widgets.Add(new Label { Text = "Классическая игра «Сапёр»." });
        text.Widgets.Add(new Label { Text = "Автор: miptleha." });
        text.Widgets.Add(new Label { Text = " " });

        // Ссылка GitHub — кнопка без фона с синим текстом (гиперссылок в Myra нет).
        var link = new Button
        {
            Content = new Label { Text = "Скачать последнюю версию с GitHub", TextColor = Color.Blue },
            Background = null,
            Border = null,
            OverBackground = null,
        };
        link.Click += (s, e) =>
        {
            try
            {
                Process.Start(new ProcessStartInfo { FileName = "https://github.com/miptleha/cs-minesweeper", UseShellExecute = true });
            }
            catch { /* браузер недоступен — игнорируем */ }
        };
        text.Widgets.Add(link);

        panel.Widgets.Add(text);
        Grid.SetColumn(text, 1);

        ShowDialog("О программе", panel, 370, 200);
    }

    /// <summary>Показывает модальное окно Myra с кнопкой OK (Esc закрывает).</summary>
    private void ShowDialog(string title, Widget content, int width, int height)
    {
        var root = new VerticalStackPanel { Spacing = 12 };
        content.Width = width;
        content.Height = height;
        root.Widgets.Add(content);

        var ok = new Button { Content = new Label { Text = "OK" }, HorizontalAlignment = HorizontalAlignment.Center };
        root.Widgets.Add(ok);

        var window = new Window { Title = title, Content = root, CloseKey = Keys.Escape };
        ok.Click += (s, e) => window.Close();
        window.ShowModal(_desktop!, null);
    }

    /// <summary>Диалог ввода имени при рекорде: Label + TextBox + OK/Cancel.</summary>
    private void ShowNamePrompt()
    {
        var panel = new VerticalStackPanel { Spacing = 10, Padding = new Thickness(14) };
        panel.Widgets.Add(new Label { Text = "Введите ваше имя:" });

        var box = new TextBox { Text = "Игрок", Width = 240 };
        panel.Widgets.Add(box);

        var buttons = new HorizontalStackPanel { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center };
        var ok = new Button { Content = new Label { Text = "OK" } };
        var cancel = new Button { Content = new Label { Text = "Отмена" } };
        buttons.Widgets.Add(ok);
        buttons.Widgets.Add(cancel);
        panel.Widgets.Add(buttons);

        var window = new Window { Title = "Новый рекорд!", Content = panel, CloseKey = Keys.Escape };

        ok.Click += (s, e) =>
        {
            string name = string.IsNullOrWhiteSpace(box.Text) ? "Аноним" : box.Text.Trim();
            if (_recordStore is JsonRecordStore json)
                json.RenameRecord(_engine.Difficulty, _engine.Elapsed.TotalSeconds, name);
            window.Close();
            ShowRecords();
        };
        cancel.Click += (s, e) => { window.Close(); ShowRecords(); };

        window.ShowModal(_desktop!, null);
        box.SetKeyboardFocus();
    }

    /// <summary>Победа: NamePrompt при попадании в топ-5, затем Records.</summary>
    private void OnWon()
    {
        if (_engine.Difficulty == DifficultyLevel.Custom) return;
        double seconds = _engine.Elapsed.TotalSeconds;
        bool isNewRecord = _engine.Records.Any(r => Math.Abs(r.TimeSeconds - seconds) < 0.1);
        if (isNewRecord)
            ShowNamePrompt();
        else
            ShowRecords();
    }

    protected override void Draw(GameTime gameTime)
    {
        GraphicsDevice.Clear(new Color(240, 240, 240));
        _desktop?.Render();
        base.Draw(gameTime);
    }

    protected override void OnExiting(object sender, ExitingEventArgs args)
    {
        _engine.Dispose();
        base.OnExiting(sender, args);
    }
}
