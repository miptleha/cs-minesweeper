using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using MinesweeperCore.Abstractions;
using MinesweeperCore.Domain;
using MinesweeperCore.Engine;
using MinesweeperCore.Events;
using MinesweeperCore.Infrastructure;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace MinesweeperMaterialDesign;

/// <summary>
/// Кэш ассетов: PNG загружается один раз и уменьшается до целевого размера
/// качественным ресемплингом (TransformedBitmap — бикубический алгоритм WPF).
/// Ключ кэша — (имя, размер): пересчёт только при смене масштаба.
/// </summary>
internal static class ImageCache
{
    private static readonly Dictionary<(string Name, int Size), BitmapSource> _cache = new();

    public static BitmapSource Get(string name, int size)
    {
        var key = (name, size);
        if (_cache.TryGetValue(key, out var cached)) return cached;

        // Оригинал 64×64 — тоже кэшируем (для About).
        var source = WpfAssets.GetPng(name);
        if (source.PixelWidth == size && source.PixelHeight == size)
        {
            _cache[key] = source;
            return source;
        }

        // Качественный ресемплинг: TransformedBitmap с ScaleTransform
        // использует HighQuality (бикубический) интерполятор.
        double scale = size / (double)source.PixelWidth;
        var transformed = new TransformedBitmap(source, new ScaleTransform(scale, scale));
        transformed.Freeze();
        _cache[key] = transformed;
        return transformed;
    }
}

/// <summary>
/// Представление одной клетки поля (привязка через DataContext).
/// Логика отображения — по таблице §18 docs/02-GAME-RULES.md.
/// </summary>
public sealed class CellViewModel : INotifyPropertyChanged
{
    public CellPoint Position { get; }

    private ImageSource? _backgroundImage;
    public ImageSource? BackgroundImage { get => _backgroundImage; private set => SetField(ref _backgroundImage, value); }

    private ImageSource? _overlayImage;
    public ImageSource? OverlayImage { get => _overlayImage; private set => SetField(ref _overlayImage, value); }

    public CellViewModel(CellPoint position) => Position = position;

    public void Update(CellInfo info, CellPoint? triggerCell, bool showFlagsOnClosed)
    {
        // Победа: все закрытые клетки гарантированно мины — рисуем флаг (§17.1)
        if (showFlagsOnClosed && info.State is CellState.Closed or CellState.Flagged or CellState.Question)
        {
            BackgroundImage = ImageCache.Get("cell_closed", 24);
            OverlayImage = ImageCache.Get("cell_flag", 24);
            return;
        }

        switch (info.State)
        {
            case CellState.WrongFlag:
                BackgroundImage = ImageCache.Get("cell_wrong_flag", 24);
                OverlayImage = null;
                break;

            case CellState.Opened when Position == triggerCell:
                BackgroundImage = ImageCache.Get("cell_exploded", 24);
                OverlayImage = null;
                break;

            case CellState.Opened when info.Content == CellContent.Mine:
                BackgroundImage = ImageCache.Get("cell_empty", 24);
                OverlayImage = ImageCache.Get("bomb", 24);
                break;

            case CellState.Opened when info.Content == CellContent.Number:
                BackgroundImage = ImageCache.Get("cell_empty", 24);
                OverlayImage = ImageCache.Get($"digit_{info.AdjacentMines}", 24);
                break;

            case CellState.Opened when info.Content == CellContent.Empty:
                BackgroundImage = ImageCache.Get("cell_empty", 24);
                OverlayImage = null;
                break;

            case CellState.Flagged:
                BackgroundImage = ImageCache.Get("cell_closed", 24);
                OverlayImage = ImageCache.Get("cell_flag", 24);
                break;

            case CellState.Question:
                BackgroundImage = ImageCache.Get("cell_closed", 24);
                OverlayImage = ImageCache.Get("cell_question", 24);
                break;

            case CellState.Closed:
            default:
                BackgroundImage = ImageCache.Get("cell_closed", 24);
                OverlayImage = null;
                break;
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

/// <summary>
/// LED-дисплей: минус (при отрицательном) + цифры timer_N, кэшированные ресемплингом.
/// </summary>
public sealed class LedDisplayViewModel
{
    public ObservableCollection<ImageSource> Digits { get; } = new();

    public void SetValue(int value, bool allowMinus)
    {
        Digits.Clear();
        if (allowMinus && value < 0)
        {
            Digits.Add(ImageCache.Get("minus", 24));
            var s = Math.Min(Math.Abs(value), 99).ToString("D2");
            foreach (var c in s)
                Digits.Add(ImageCache.Get($"timer_{c}", 24));
            return;
        }
        var str = Math.Clamp(value, 0, 999).ToString("D3");
        foreach (var c in str)
            Digits.Add(ImageCache.Get($"timer_{c}", 24));
    }
}

/// <summary>
/// Главная ViewModel: обёртка над GameEngine, подписки на события ядра.
/// </summary>
public sealed class MainViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly GameEngine _engine;
    private readonly IRecordStore _recordStore;
    private CellPoint? _triggerCell;
    private readonly DispatcherTimer _timer;

    public ObservableCollection<CellViewModel> Cells { get; } = new();
    public LedDisplayViewModel MineCounter { get; } = new();
    public LedDisplayViewModel TimerDisplay { get; } = new();

    public int Width => _engine.Width;
    public int Height => _engine.Height;
    public GameState State => _engine.State;
    public DifficultyLevel Difficulty => _engine.Difficulty;
    public double ElapsedSeconds => _engine.Elapsed.TotalSeconds;
    public IRecordStore RecordStore => _recordStore;
    public GameEngine Engine => _engine;
    public GameSettings Settings => _engine.Settings;

    private ImageSource? _smileyImage;
    public ImageSource SmileyImage { get => _smileyImage!; private set => SetField(ref _smileyImage, value); }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    public MainViewModel()
    {
        _recordStore = new JsonRecordStore();
        _engine = new GameEngine(new SystemRandomProvider(), _recordStore);

        _engine.CellChanged += OnCellChanged;
        _engine.CellsRevealed += OnCellsRevealed;
        _engine.BoardGenerated += OnBoardGenerated;
        _engine.GameStateChanged += OnGameStateChanged;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _timer.Tick += (s, e) => UpdateTimer();
        _timer.Start();

        StartGame(DifficultyPresets.Beginner);
    }

    public void StartGame(GameSettings settings)
    {
        _triggerCell = null;
        _engine.StartNewGame(settings);

        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Width)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Height)));

        Cells.Clear();
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                var point = new CellPoint(x, y);
                var vm = new CellViewModel(point);
                vm.Update(_engine.GetCell(point), null, false);
                Cells.Add(vm);
            }
        SetSmiley("smiley");
        UpdateMineCounter();
        UpdateTimer();
    }

    public void SetSmiley(string name) => SmileyImage = ImageCache.Get(name, 28);

    private void UpdateMineCounter() => MineCounter.SetValue(_engine.RemainingMines, allowMinus: true);
    private void UpdateTimer() => TimerDisplay.SetValue(Math.Min((int)_engine.Elapsed.TotalSeconds, 999), allowMinus: false);

    private void OnCellChanged(object? s, CellChangedEventArgs e)
    {
        var vm = Cells.FirstOrDefault(c => c.Position == e.Change.Position);
        vm?.Update(e.CellInfo, _triggerCell, _engine.State == GameState.Won);
        UpdateMineCounter();
    }

    private void OnCellsRevealed(object? s, CellsRevealedEventArgs e)
    {
        foreach (var info in e.CellInfos)
        {
            var vm = Cells.FirstOrDefault(c => c.Position == info.Position);
            vm?.Update(info, _triggerCell, _engine.State == GameState.Won);
        }
        UpdateMineCounter();
    }

    private void OnBoardGenerated(object? s, BoardGeneratedEventArgs e) => UpdateMineCounter();

    private void OnGameStateChanged(object? s, GameStateChangedEventArgs e)
    {
        switch (e.NewState)
        {
            case GameState.Won:
                SetSmiley("smiley_win");
                foreach (var c in Cells)
                    c.Update(_engine.GetCell(c.Position), null, true);
                break;

            case GameState.Lost:
                SetSmiley("smiley_lose");
                _triggerCell = e.TriggerCell?.Position;
                foreach (var c in Cells)
                    c.Update(_engine.GetCell(c.Position), _triggerCell, false);
                break;
        }

        UpdateMineCounter();
        UpdateTimer();
    }

    public void Dispose()
    {
        _timer.Stop();
        _engine.CellChanged -= OnCellChanged;
        _engine.CellsRevealed -= OnCellsRevealed;
        _engine.BoardGenerated -= OnBoardGenerated;
        _engine.GameStateChanged -= OnGameStateChanged;
        _engine.Dispose();
    }
}

/// <summary>
/// Главное окно: меню, TopPanel (LED, смайлик), поле; клетки 24×24 вплотную.
/// Модальные диалоги — DialogHost пакета (Identifier RootDialog).
/// </summary>
public partial class MainWindow : Window
{
    private const string RootDialogIdentifier = "RootDialog";

    private readonly MainViewModel _vm;

    private bool _isLeftDown = false;
    private bool _suppressNextMouseUp = false;

    // Долгое нажатие (~0,5 с) — метка, как по ПКМ (тачпад/тачскрин).
    private readonly DispatcherTimer _longPressTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private CellPoint? _longPressCell = null;

    public MainWindow()
    {
        InitializeComponent();
        _vm = new MainViewModel();
        DataContext = _vm;

        try
        {
            Icon = WpfAssets.GetPng("bomb");
        }
        catch (Exception)
        {
            // PNG недоступен — окно остаётся с иконкой exe-файла (ApplicationIcon).
        }

        _vm.Engine.GameStateChanged += OnGameStateChangedDialog;
        _longPressTimer.Tick += OnLongPressTick;
        Closed += (s, e) => _vm.Dispose();
    }

    private void OnSmileyClick(object sender, RoutedEventArgs e) => _vm.StartGame(_vm.Settings);

    private void OnNewGameClick(object sender, RoutedEventArgs e) => _vm.StartGame(_vm.Settings);

    private void OnBeginnerClick(object sender, RoutedEventArgs e) => _vm.StartGame(DifficultyPresets.Beginner);

    private void OnIntermediateClick(object sender, RoutedEventArgs e) => _vm.StartGame(DifficultyPresets.Intermediate);

    private void OnExpertClick(object sender, RoutedEventArgs e) => _vm.StartGame(DifficultyPresets.Expert);

    private void OnExitClick(object sender, RoutedEventArgs e) => Close();

    private void OnRecordsClick(object sender, RoutedEventArgs e)
        => new RecordsWindow(_vm.RecordStore) { Owner = this }.ShowDialog();

    private void OnAboutClick(object sender, RoutedEventArgs e)
        => new AboutWindow { Owner = this }.ShowDialog();

    /// <summary>Диалог «Управление» — DialogHost пакета.</summary>
    private async void OnControlsClick(object sender, RoutedEventArgs e)
    {
        var content = new TextBlock
        {
            Text = ControlsHelpText,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(16),
            FontSize = 14
        };
        await MaterialDesignThemes.Wpf.DialogHost.Show(content, RootDialogIdentifier);
    }

    private const string ControlsHelpText =
        "ЛКМ — открыть клетку; повторный ЛКМ по открытой цифре — аккорд (открыть соседей)." + "\n" +
        "ПКМ — метка: флаг → вопрос → пусто." + "\n" +
        "Ctrl+ЛКМ или долгое нажатие (~0,5 с) — то же, что ПКМ.";

    private CellPoint? ToCellPoint(System.Windows.Point p)
    {
        int x = (int)(p.X / 24.0);
        int y = (int)(p.Y / 24.0);
        if (x < 0 || x >= _vm.Width || y < 0 || y >= _vm.Height) return null;
        return new CellPoint(x, y);
    }

    private void ResetSmileyForCurrentState()
    {
        _vm.SetSmiley(_vm.State switch
        {
            GameState.Won => "smiley_win",
            GameState.Lost => "smiley_lose",
            _ => "smiley"
        });
    }

    private void OnBoardMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
        {
            _isLeftDown = true;
            _longPressCell = ToCellPoint(e.GetPosition(Board));
            StartLongPressTimer();
        }

        // Смайлик «о» — при зажатии ЛКМ над полем (по закрытой клетке).
        if (e.ChangedButton == MouseButton.Left
            && (_vm.State == GameState.InProgress || _vm.State == GameState.NotStarted))
        {
            var p = ToCellPoint(e.GetPosition(Board));
            if (p.HasValue && _vm.Engine.GetCell(p.Value).State != CellState.Opened)
                _vm.SetSmiley("smiley_oh");
        }
    }

    private void OnBoardMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
        {
            _isLeftDown = false;
            StopLongPressTimer();
        }

        if (_suppressNextMouseUp)
        {
            _suppressNextMouseUp = false;
            ResetSmileyForCurrentState();
            return;
        }

        ResetSmileyForCurrentState();

        var point = ToCellPoint(e.GetPosition(Board));
        if (!point.HasValue) return;

        if (e.ChangedButton == MouseButton.Right)
        {
            _vm.Engine.CycleMark(point.Value);
            return;
        }

        if (e.ChangedButton == MouseButton.Left)
        {
            if (Keyboard.IsKeyDown(Key.LeftCtrl) || Keyboard.IsKeyDown(Key.RightCtrl))
            {
                _vm.Engine.CycleMark(point.Value);
                return;
            }

            if (_vm.Engine.GetCell(point.Value).State == CellState.Opened)
                _vm.Engine.Chord(point.Value);
            else
                _vm.Engine.OpenCell(point.Value);
        }
    }

    private void StartLongPressTimer()
    {
        if (!_longPressTimer.IsEnabled)
            _longPressTimer.Start();
    }

    private void StopLongPressTimer() => _longPressTimer.Stop();

    private void OnLongPressTick(object? sender, EventArgs e)
    {
        StopLongPressTimer();

        if (_longPressCell is not CellPoint cell)
            return;

        if (_isLeftDown
            && (_vm.State == GameState.InProgress || _vm.State == GameState.NotStarted))
        {
            _suppressNextMouseUp = true;
            ResetSmileyForCurrentState();
            _vm.Engine.CycleMark(cell);
        }
    }

    /// <summary>
    /// Победа: NamePrompt при попадании в топ-5, затем таблица рекордов.
    /// NamePrompt — модальный DialogHost пакета.
    /// </summary>
    private async void OnGameStateChangedDialog(object? s, GameStateChangedEventArgs e)
    {
        if (e.NewState != GameState.Won) return;
        if (_vm.Difficulty == DifficultyLevel.Custom) return;

        bool isNewRecord = _vm.Engine.Records.Any(r => Math.Abs(r.TimeSeconds - _vm.ElapsedSeconds) < 0.1);

        if (isNewRecord)
        {
            var name = await ShowNamePromptAsync();
            if (!string.IsNullOrWhiteSpace(name))
            {
                _vm.Engine.PlayerName = name;
                if (_vm.RecordStore is JsonRecordStore jsonStore)
                    jsonStore.RenameRecord(_vm.Difficulty, _vm.ElapsedSeconds, name);
            }
        }

        new RecordsWindow(_vm.RecordStore) { Owner = this }.ShowDialog();
    }

    /// <summary>
    /// Диалог ввода имени: DialogHost с TextBox и кнопками OK/Отмена
    /// (DialogHost.CloseDialogCommand с CommandParameter — результат).
    /// </summary>
    private async Task<string?> ShowNamePromptAsync()
    {
        var input = new TextBox
        {
            Text = "Игрок",
            Margin = new Thickness(0, 8, 0, 16),
            Padding = new Thickness(4, 8, 4, 8)
        };

        var okButton = new Button
        {
            Content = "OK",
            Width = 88,
            Margin = new Thickness(0, 0, 8, 0),
            Command = MaterialDesignThemes.Wpf.DialogHost.CloseDialogCommand,
            CommandParameter = "ok",
            IsDefault = true
        };

        var cancelButton = new Button
        {
            Content = "Отмена",
            Width = 88,
            Command = MaterialDesignThemes.Wpf.DialogHost.CloseDialogCommand,
            CommandParameter = "cancel",
            IsCancel = true
        };

        var panel = new StackPanel { Margin = new Thickness(16), MinWidth = 260 };
        panel.Children.Add(new TextBlock { Text = "Новый рекорд!", FontSize = 18, FontWeight = FontWeights.Bold });
        panel.Children.Add(new TextBlock { Text = "Введите ваше имя:", Margin = new Thickness(0, 12, 0, 0) });
        panel.Children.Add(input);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(okButton);
        buttons.Children.Add(cancelButton);
        panel.Children.Add(buttons);

        var result = await MaterialDesignThemes.Wpf.DialogHost.Show(panel, RootDialogIdentifier);
        if (result is string s && s == "ok")
            return string.IsNullOrWhiteSpace(input.Text) ? "Игрок" : input.Text.Trim();

        return null;
    }
}
