using Jalium.UI;
using Jalium.UI.Controls;
using Jalium.UI.Input;
using Jalium.UI.Media;
using Jalium.UI.Media.Imaging;
using MinesweeperCore.Abstractions;
using MinesweeperCore.Domain;
using MinesweeperCore.Engine;
using MinesweeperCore.Events;
using MinesweeperCore.Infrastructure;
using MinesweeperJaliumUi;

// Точка входа: создаёт приложение и главное окно (код-фёрст, без XAML —
// Jalium позволяет строить UI из кода, как WPF).

var builder = AppBuilder.CreateBuilder(args);
builder.ConfigureApplication(app =>
{
    var window = new MainWindow();
    app.MainWindow = window;
});

using var jalium = builder.Build();
return jalium.Run();

/// <summary>
/// Главное окно: меню Jalium, TopPanel (LED, смайлик-кнопка), поле на Canvas.
/// Клетки 24×24 вплотную (Canvas — абсолютное позиционирование без зазоров).
/// </summary>
public sealed class MainWindow : Window
{
    private readonly GameEngine _engine;
    private readonly JsonRecordStore _recordStore;

    private readonly Menu _menu = new() { IsMainMenu = true };
    private readonly Canvas _boardCanvas = new();
    private readonly Grid _topPanel = new();
    private readonly Canvas _mineLedHost = new();
    private readonly Canvas _timerLedHost = new();
    private readonly Button _smileyButton = new();
    private Image _smileyHost = null!;

    private readonly Dictionary<(string Name, int Size), ImageSource> _imageCache = new();
    private readonly Dictionary<(int X, int Y), Image> _cellImages = new();

    private CellPoint? _triggerCell;
    private string _smiley = "smiley";

    private bool _suppressNextMouseUp;
    private CellPoint? _longPressCell;
    private readonly System.Diagnostics.Stopwatch _longPressWatch = new();
    // Время (Environment.TickCount) последнего клика по пункту меню: защита от
    // «провала» mouse-up из выпавшего меню на поле (клик сразу бьёт по клетке).
    private Jalium.UI.Threading.DispatcherTimer? _timer;

    private const int CellSize = 24;

    private const string ControlsHelpText =
        "ЛКМ — открыть клетку; повторный ЛКМ по открытой цифре — аккорд (открыть соседей)." + "\n" +
        "ПКМ — метка: флаг → вопрос → пусто." + "\n" +
        "Ctrl+ЛКМ или долгое нажатие (~0,5 с) — то же, что ПКМ.";

    public MainWindow()
    {
        _recordStore = new JsonRecordStore();
        _engine = new GameEngine(new SystemRandomProvider(), _recordStore);

        Title = "Сапёр";
        ResizeMode = ResizeMode.NoResize;
        IsShowMaximizeButton = false;
        IsShowMinimizeButton = false;
        Icon = LoadBitmap("bomb", 32);

        _engine.CellChanged += (s, e) => InvalidateBoard();
        _engine.CellsRevealed += (s, e) => InvalidateBoard();
        _engine.BoardGenerated += (s, e) => InvalidateBoard();
        _engine.GameStateChanged += OnGameStateChanged;
        DpiChanged += (s, e) => StartGame(_engine.Settings);

        BuildMenu();
        BuildLayout();

        StartGame(DifficultyPresets.Beginner);

        // Таймер LED-дисплея + проверка long-press (~0,5 с)
        _timer = new Jalium.UI.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _timer.Tick += (s, e) =>
        {
            UpdateLed();

            // Долгое нажатие — метка (тачпад/тачскрин)
            if (_longPressCell is CellPoint lp
                && _longPressWatch.ElapsedMilliseconds >= 500
                && _engine.State is GameState.InProgress or GameState.NotStarted)
            {
                _longPressCell = null;
                _longPressWatch.Stop();
                _suppressNextMouseUp = true;
                SetSmileyImage(_smiley);
                _engine.CycleMark(lp);
                UpdateLed();
            }
        };
        _timer.Start();
    }

    // --- Построение UI ---

    private void BuildMenu()
    {
        var gameMenu = new MenuItem { Header = "Игра" };
        gameMenu.Items.Add(Mi("Новая игра", () => StartGame(_engine.Settings)));
        gameMenu.Items.Add(new Separator());
        gameMenu.Items.Add(Mi("Новичок", () => StartGame(DifficultyPresets.Beginner)));
        gameMenu.Items.Add(Mi("Любитель", () => StartGame(DifficultyPresets.Intermediate)));
        gameMenu.Items.Add(Mi("Профессионал", () => StartGame(DifficultyPresets.Expert)));
        gameMenu.Items.Add(new Separator());
        gameMenu.Items.Add(Mi("Выход", Close));

        var helpMenu = new MenuItem { Header = "Справка" };
        helpMenu.Items.Add(Mi("Лучшие результаты", ShowRecords));
        helpMenu.Items.Add(new Separator());
        helpMenu.Items.Add(Mi("Управление", () =>
            MessageBox.Show(this, ControlsHelpText, "Управление", MessageBoxButton.OK, MessageBoxImage.Information)));
        helpMenu.Items.Add(new Separator());
        helpMenu.Items.Add(Mi("О программе", ShowAbout));

        _menu.Items.Add(gameMenu);
        _menu.Items.Add(helpMenu);
    }

    private static MenuItem Mi(string header, Action onClick)
    {
        var mi = new MenuItem { Header = header };
        mi.Click += (s, e) =>
        {
            // Запоминаем время клика: отпускание кнопки сразу после закрытия
            // меню не должно «проваливаться» на клетки поля.
            MainWindow.SnapshotMenuClick();
            onClick();
        };
        return mi;
    }

    private static int _menuClickTime;

    private static void SnapshotMenuClick() => _menuClickTime = Environment.TickCount;

    private bool IsMenuClickEcho()
    {
        // 250 мс после клика по пункту меню — игнорируем mouse-up над полем.
        uint dt = (uint)(Environment.TickCount - _menuClickTime);
        return dt < 250;
    }

    private void BuildLayout()
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(0, GridUnitType.Auto) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(48) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(0, GridUnitType.Auto) });

        // TopPanel: LED мин (слева), смайлик (центр), LED таймера (справа)
        _topPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _topPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0, GridUnitType.Auto) });
        _topPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // LED-экраны 72×32 + отступ 10 px до края панели; Canvas фиксируем
        // по ширине и прижимаем к краям, чтобы правый LED не обрезался.
        var mineLed = new Canvas { Width = 82, HorizontalAlignment = HorizontalAlignment.Left };
        Canvas.SetLeft(_mineLedHost, 10);
        Canvas.SetTop(_mineLedHost, 8);
        mineLed.Children.Add(_mineLedHost);
        Grid.SetColumn(mineLed, 0);
        _topPanel.Children.Add(mineLed);

        _smileyButton.Width = 32;
        _smileyButton.Height = 32;
        _smileyButton.VerticalAlignment = VerticalAlignment.Top;
        _smileyButton.Margin = new Thickness(0, 8, 0, 0);
        _smileyButton.Focusable = false;
        _smileyButton.Click += (s, e) => StartGame(_engine.Settings);
        _smileyHost = new Image { Width = 28, Height = 28 };
        _smileyButton.Content = _smileyHost;
        Grid.SetColumn(_smileyButton, 1);
        _topPanel.Children.Add(_smileyButton);

        var timerLed = new Canvas { Width = 82, HorizontalAlignment = HorizontalAlignment.Right };
        Canvas.SetLeft(_timerLedHost, 0);
        Canvas.SetTop(_timerLedHost, 8);
        timerLed.Children.Add(_timerLedHost);
        Grid.SetColumn(timerLed, 2);
        _topPanel.Children.Add(timerLed);

        Grid.SetRow(_menu, 0);
        Grid.SetRow(_topPanel, 1);
        Grid.SetRow(_boardCanvas, 2);
        root.Children.Add(_menu);
        root.Children.Add(_topPanel);
        root.Children.Add(_boardCanvas);

        _boardCanvas.MouseLeftButtonDown += OnBoardMouseDown;
        _boardCanvas.MouseLeftButtonUp += OnBoardMouseUp;
        _boardCanvas.MouseRightButtonUp += OnBoardRightUp;

        Content = root;
    }

    // --- Ассеты: BitmapImage(StreamSource) + TransformedBitmap (бикубический
    // ресемплинг 64→24/28), кэш по (имя, размер), пересчёт только при новых размерах ---

    private ImageSource LoadBitmap(string name, int size)
    {
        var key = (name, size);
        if (_imageCache.TryGetValue(key, out var cached)) return cached;

        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.StreamSource = new MemoryStream(Assets.GetPng(name));
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.EndInit();
        bmp.Freeze();

        ImageSource result = bmp;
        if (size > 0 && (bmp.PixelWidth != size || bmp.PixelHeight != size))
        {
            double scale = size / (double)bmp.PixelWidth;
            var transformed = new TransformedBitmap(bmp, new ScaleTransform(scale, scale));
            transformed.Freeze();
            result = transformed;
        }

        _imageCache[key] = result;
        return result;
    }

    private ImageSource CellAsset(string name) => LoadBitmap(name, CellSize);
    private ImageSource LedAsset(string name) => LoadBitmap(name, CellSize);

    // --- Игровой цикл ---

    private void StartGame(GameSettings settings)
    {
        _triggerCell = null;
        _longPressCell = null;
        _suppressNextMouseUp = false;
        _smiley = "smiley";

        _engine.StartNewGame(settings);

        // Перестроить поле
        _boardCanvas.Children.Clear();
        _cellImages.Clear();
        for (int y = 0; y < _engine.Height; y++)
            for (int x = 0; x < _engine.Width; x++)
            {
                var img = new Image { Width = CellSize, Height = CellSize };
                // Высококачественный ресемплинг (Fant) — иначе теряются границы клеток.
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                Canvas.SetLeft(img, x * CellSize);
                Canvas.SetTop(img, y * CellSize);
                _boardCanvas.Children.Add(img);
                _cellImages[(x, y)] = img;
            }

        Width = _engine.Width * CellSize + 16;
        Height = _engine.Height * CellSize + 48 + 40;

        SetSmileyImage("smiley");
        InvalidateBoard();
        UpdateLed();
    }

    private void InvalidateBoard()
    {
        bool won = _engine.State == GameState.Won;
        for (int y = 0; y < _engine.Height; y++)
            for (int x = 0; x < _engine.Width; x++)
            {
                var info = _engine.GetCell(new CellPoint(x, y));
                _cellImages[(x, y)].Source = CellImageFor(info, won);
            }
    }

    private ImageSource? CellImageFor(CellInfo info, bool won)
    {
        // Победа: все закрытые клетки гарантированно мины — рисуем флаг (§17.1)
        if (won && info.State is CellState.Closed or CellState.Flagged or CellState.Question)
            return CellAsset("cell_flag");

        return info.State switch
        {
            CellState.Closed => CellAsset("cell_closed"),
            CellState.Flagged => CellAsset("cell_flag"),
            CellState.Question => CellAsset("cell_question"),
            CellState.WrongFlag => CellAsset("cell_wrong_flag"),
            CellState.Opened when info.Position == _triggerCell => CellAsset("cell_exploded"),
            CellState.Opened when info.Content == CellContent.Mine => CellAsset("bomb"),
            CellState.Opened when info.Content == CellContent.Number && info.AdjacentMines is >= 1 and <= 8
                => CellAsset($"digit_{info.AdjacentMines}"),
            CellState.Opened => CellAsset("cell_empty"),
            _ => CellAsset("cell_closed")
        };
    }

    private void OnGameStateChanged(object? sender, GameStateChangedEventArgs e)
    {
        if (e.NewState == GameState.Won)
        {
            _smiley = "smiley_win";
            SetSmileyImage(_smiley);
            InvalidateBoard();

            if (_engine.Difficulty != DifficultyLevel.Custom)
            {
                bool isNewRecord = _engine.Records.Any(r => Math.Abs(r.TimeSeconds - _engine.Elapsed.TotalSeconds) < 0.1);
                if (isNewRecord)
                {
                    var prompt = new NamePromptWindow { Owner = this };
                    if (prompt.ShowDialog() == true)
                        _recordStore.RenameRecord(_engine.Difficulty, _engine.Elapsed.TotalSeconds, prompt.PlayerName);
                }
                ShowRecords();
            }
        }
        else if (e.NewState == GameState.Lost)
        {
            _smiley = "smiley_lose";
            _triggerCell = e.TriggerCell?.Position;
            SetSmileyImage(_smiley);
            InvalidateBoard();
        }
        UpdateLed();
    }

    private void SetSmileyImage(string name)
    {
        _smileyHost.Source = LoadBitmap(name, 28);
        RenderOptions.SetBitmapScalingMode(_smileyHost, BitmapScalingMode.HighQuality);
    }

    // --- LED: счётчик мин (минус + 2 цифры при отрицательном) и таймер ---

    private void UpdateLed()
    {
        DrawLedInto(_mineLedHost, _engine.RemainingMines, allowMinus: true);
        DrawLedInto(_timerLedHost, Math.Min((int)_engine.Elapsed.TotalSeconds, 999), allowMinus: false);
    }

    private void DrawLedInto(Canvas host, int value, bool allowMinus)
    {
        host.Children.Clear();
        var digits = new List<ImageSource>();
        if (allowMinus && value < 0)
        {
            digits.Add(LoadBitmap("minus", CellSize));
            foreach (var c in Math.Min(Math.Abs(value), 99).ToString("D2"))
                digits.Add(LoadBitmap($"timer_{c}", CellSize));
        }
        else
        {
            foreach (var c in Math.Clamp(value, 0, 999).ToString("D3"))
                digits.Add(LoadBitmap($"timer_{c}", CellSize));
        }

        for (int i = 0; i < digits.Count; i++)
        {
            var img = new Image { Source = digits[i], Width = 24, Height = 32 };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            Canvas.SetLeft(img, i * 24);
            Canvas.SetTop(img, 0);
            host.Children.Add(img);
        }
    }

    // --- Ввод: действия по отпусканию (MouseUp-семантика), long-press, Ctrl+ЛКМ ---

    private CellPoint? ToCellPoint(Jalium.UI.Point p)
    {
        int x = (int)(p.X / CellSize);
        int y = (int)(p.Y / CellSize);
        if (x < 0 || y < 0 || x >= _engine.Width || y >= _engine.Height) return null;
        return new CellPoint(x, y);
    }

    private void OnBoardMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        _longPressCell = ToCellPoint(e.GetPosition(_boardCanvas));
        _longPressWatch.Restart();

        // Смайлик «о» — при зажатии ЛКМ над полем (по закрытой клетке).
        if (_engine.State is GameState.InProgress or GameState.NotStarted)
        {
            var p = ToCellPoint(e.GetPosition(_boardCanvas));
            if (p.HasValue && _engine.GetCell(p.Value).State != CellState.Opened)
                SetSmileyImage("smiley_oh");
        }
    }

    private void OnBoardMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;

        // Отпускание сразу после клика по пункту меню — не игровое действие.
        if (IsMenuClickEcho()) return;

        _longPressWatch.Stop();
        _longPressCell = null;

        if (_suppressNextMouseUp)
        {
            _suppressNextMouseUp = false;
            SetSmileyImage(_smiley);
            return;
        }

        SetSmileyImage(_smiley);
        var point = ToCellPoint(e.GetPosition(_boardCanvas));
        if (!point.HasValue) return;

        if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            // Ctrl+ЛКМ — то же, что ПКМ (метка).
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
        UpdateLed();
    }

    private void OnBoardRightUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Right) return;
        var point = ToCellPoint(e.GetPosition(_boardCanvas));
        if (!point.HasValue) return;
        _engine.CycleMark(point.Value);
        UpdateLed();
    }

    // --- Диалоги (модальные окна Jalium Window: ShowDialog) ---

    private void ShowRecords()
    {
        var dlg = new RecordsWindow(_recordStore) { Owner = this };
        dlg.ShowDialog();
    }

    private void ShowAbout()
    {
        var dlg = new AboutWindow { Owner = this };
        dlg.ShowDialog();
    }
}

/// <summary>
/// Окно «Лучшие результаты»: TabControl + DataGrid из Jalium.UI.Controls.
/// </summary>
public sealed class RecordsWindow : Window
{
    public RecordsWindow(IRecordStore store)
    {
        Title = "Лучшие результаты";
        Width = 360;
        Height = 280;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocationCenterOwner();

        var tabs = new TabControl();
        tabs.Items.Add(CreateTab("Новичок", DifficultyLevel.Beginner, store));
        tabs.Items.Add(CreateTab("Любитель", DifficultyLevel.Intermediate, store));
        tabs.Items.Add(CreateTab("Профессионал", DifficultyLevel.Expert, store));
        Content = tabs;

        KeyDown += (s, e) => { if (e.Key == Key.Escape) Close(); };
    }

    private TabItem CreateTab(string title, DifficultyLevel level, IRecordStore store)
    {
        var grid = new DataGrid
        {
            AutoGenerateColumns = false,
            IsReadOnly = true,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            GridLinesVisibility = DataGridGridLinesVisibility.All,
            CanUserAddRows = false
        };
        grid.Columns.Add(new DataGridTextColumn { Header = "#", Binding = new Jalium.UI.Data.Binding("Rank"), Width = new DataGridLength(60) });
        grid.Columns.Add(new DataGridTextColumn { Header = "Имя", Binding = new Jalium.UI.Data.Binding("PlayerName"), Width = new DataGridLength(160) });
        grid.Columns.Add(new DataGridTextColumn { Header = "Время", Binding = new Jalium.UI.Data.Binding("TimeDisplay"), Width = new DataGridLength(90) });

        var records = store.LoadRecords(level).ToList();
        var rows = new List<RecordRow>();
        for (int i = 0; i < records.Count; i++)
        {
            rows.Add(new RecordRow
            {
                Rank = i + 1,
                PlayerName = string.IsNullOrWhiteSpace(records[i].PlayerName) ? "Аноним" : records[i].PlayerName,
                TimeDisplay = $"{records[i].TimeSeconds:F1} сек"
            });
        }
        grid.ItemsSource = rows;

        return new TabItem { Header = title, Content = grid };
    }

    private sealed class RecordRow
    {
        public int Rank { get; set; }
        public string PlayerName { get; set; } = "Аноним";
        public string TimeDisplay { get; set; } = "";
    }

    private void WindowStartupLocationCenterOwner()
    {
        // Jalium Window: центрирование на владельце
        try { CenterOnOwner(); } catch { /* окно ещё не показано — центр экрана */ }
    }
}

/// <summary>
/// Окно «О программе»: бомба 64×64 без ресемплинга, текст, ссылка GitHub, OK.
/// </summary>
public sealed class AboutWindow : Window
{
    public AboutWindow()
    {
        Title = "О программе";
        Width = 380;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;

        var root = new Grid { Margin = new Thickness(15) };
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0, GridUnitType.Auto) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(0, GridUnitType.Auto) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(0, GridUnitType.Auto) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(0, GridUnitType.Auto) });

        // Бомба в исходном размере 64×64 (без ресемплинга)
        var icon = new Image { Width = 64, Height = 64, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 15, 0) };
        icon.SetSourceFromPng("bomb", 0);
        Grid.SetRow(icon, 0); Grid.SetColumn(icon, 0);
        root.Children.Add(icon);

        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = "Сапёр", FontSize = 20, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 5) });
        text.Children.Add(new TextBlock { Text = "Классическая игра «Сапёр».", Margin = new Thickness(0, 0, 0, 3) });
        text.Children.Add(new TextBlock { Text = "Автор: miptleha." });
        Grid.SetRow(text, 0); Grid.SetColumn(text, 1);
        root.Children.Add(text);

        // Ссылка: HyperlinkButton из Jalium.UI.Controls — настоящий элемент-ссылка.
        var link = new HyperlinkButton
        {
            Content = "Скачать последнюю версию с GitHub",
            NavigateUri = new Uri("https://github.com/miptleha/cs-minesweeper"),
            IsUnderlined = true,
            Margin = new Thickness(0, 12, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        link.Click += (s, e) =>
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "https://github.com/miptleha/cs-minesweeper",
                    UseShellExecute = true
                });
            }
            catch { }
        };
        Grid.SetRow(link, 1); Grid.SetColumn(link, 0); Grid.SetColumnSpan(link, 2);
        root.Children.Add(link);

        var ok = new Button { Content = "OK", Width = 80, Height = 30, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0), IsDefault = true, IsCancel = true };
        Grid.SetRow(ok, 2); Grid.SetColumn(ok, 0); Grid.SetColumnSpan(ok, 2);
        root.Children.Add(ok);

        Content = root;
        KeyDown += (s, e) => { if (e.Key == Key.Escape) Close(); };
    }
}

/// <summary>
/// Диалог ввода имени: Label + TextBox (PlaceholderText — фишка Jalium) + OK/Отмена.
/// </summary>
public sealed class NamePromptWindow : Window
{
    public string PlayerName { get; private set; } = "Игрок";

    public NamePromptWindow()
    {
        Title = "Новый рекорд!";
        Width = 300;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;

        var root = new StackPanel { Margin = new Thickness(15) };
        root.Children.Add(new TextBlock { Text = "Введите ваше имя:", Margin = new Thickness(0, 0, 0, 5) });

        var box = new TextBox { Text = "Игрок", PlaceholderText = "Введите имя игрока", Height = 26, Margin = new Thickness(0, 5, 0, 20) };
        root.Children.Add(box);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var ok = new Button { Content = "OK", Width = 80, Height = 28, Margin = new Thickness(0, 0, 10, 0), IsDefault = true };
        ok.Click += (s, e) =>
        {
            PlayerName = string.IsNullOrWhiteSpace(box.Text) ? "Аноним" : box.Text.Trim();
            DialogResult = true;
        };
        var cancel = new Button { Content = "Отмена", Width = 80, Height = 28, IsCancel = true };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        root.Children.Add(buttons);

        Content = root;
    }
}

file static class ImageExtensions
{
    /// <summary>Загружает PNG из встроенных ресурсов в Jalium Image (size=0 — исходный размер).</summary>
    public static void SetSourceFromPng(this Image image, string name, int size)
    {
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.StreamSource = new MemoryStream(Assets.GetPng(name));
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.EndInit();
        bmp.Freeze();

        if (size > 0 && (bmp.PixelWidth != size || bmp.PixelHeight != size))
        {
            double scale = size / (double)bmp.PixelWidth;
            var transformed = new TransformedBitmap(bmp, new ScaleTransform(scale, scale));
            transformed.Freeze();
            image.Source = transformed;
        }
        else
        {
            image.Source = bmp;
        }
    }
}
