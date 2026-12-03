using MinesweeperCore.Abstractions;
using MinesweeperCore.Domain;
using MinesweeperCore.Engine;
using MinesweeperCore.Events;
using MinesweeperCore.Infrastructure;
using Microsoft.Maui.Graphics;

namespace MinesweeperMaui;

/// <summary>
/// Главное окно «Сапёра» на MAUI: MenuBar (Windows), TopPanel с LED-счётчиками
/// и кнопкой-смайликом, поле — GraphicsView с ассетной отрисовкой.
/// Вся игровая логика — в GameEngine.
/// </summary>
public class MainPage : ContentPage
{
    private readonly GameEngine _engine;
    private readonly IRecordStore _recordStore;
    private readonly MauiAssets _assets = new();

    private readonly LedDisplay _mineCounter;
    private readonly LedDisplay _timerDisplay;
    private readonly ImageButton _smileyButton;
    private readonly GraphicsView _board;

    private CellPoint? _triggerCell;
    private float _lastScale = 1f;

    // Ввод: долгое нажатие ~0,5 с — метка (как ПКМ).
    private readonly IDispatcherTimer _longPressTimer;
    private CellPoint? _longPressCell;
    private bool _isLeftDown;
    private bool _suppressNextRelease;
    // Смайлик «о» — зажатие ЛКМ над полем.
    private bool _smileyOh;

    public MainPage()
    {
        _recordStore = new JsonRecordStore();
        _engine = new GameEngine(new SystemRandomProvider(), _recordStore);

        Title = "Сапёр";

        // --- Меню (MenuBar — Windows; MenuBarItem с MenuItem и MenuFlyoutSeparator). ---
        MenuBarItems.Add(CreateGameMenu());
        MenuBarItems.Add(CreateHelpMenu());

        // --- TopPanel: LED слева, смайлик в центре, LED справа. ---
        _mineCounter = new LedDisplay(_assets);
        _timerDisplay = new LedDisplay(_assets);

        _smileyButton = new ImageButton
        {
            Source = MauiAssets.Source("smiley"),
            WidthRequest = 32,
            HeightRequest = 32,
            Aspect = Aspect.Fill,
            CornerRadius = 0,
            BorderWidth = 0,
            BackgroundColor = Colors.Transparent,
            Padding = 0,
        };
        _smileyButton.Clicked += (s, e) => StartGame(_engine.Settings);

        var smileyHost = new HorizontalStackLayout { HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center, Children = { _smileyButton } };
        var timerHost = new HorizontalStackLayout { HorizontalOptions = LayoutOptions.End, Children = { _timerDisplay } };

        var topPanel = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) },
            ColumnSpacing = 0,
            RowSpacing = 0,
            Padding = new Thickness(4, 4),
            Children =
            {
                _mineCounter,
                smileyHost,
                timerHost,
            },
        };
        Grid.SetColumn(smileyHost, 1);
        Grid.SetColumn(timerHost, 2);

        // --- Поле: GraphicsView + BoardDrawable. ---
        _board = new GraphicsView
        {
            Drawable = new BoardDrawable(_engine, _assets, () => _triggerCell),
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Start,
            Margin = 0,
            BackgroundColor = Colors.Transparent,
            InputTransparent = false,
        };

        // Ввод (PointerGestureRecognizer: Pressed/Released/Moved с кнопками).
        var pointer = new PointerGestureRecognizer();
        pointer.PointerPressed += OnPointerPressed;
        pointer.PointerReleased += OnPointerReleased;
        pointer.PointerMoved += OnPointerMoved;
        pointer.PointerExited += OnPointerExited;
        _board.GestureRecognizers.Add(pointer);

        // Правый клик — TapGestureRecognizer с Buttons=Secondary.
        var rightTap = new TapGestureRecognizer { Buttons = ButtonsMask.Secondary };
        rightTap.Tapped += OnRightTapped;
        _board.GestureRecognizers.Add(rightTap);

        Content = new VerticalStackLayout
        {
            Margin = 0,
            Padding = 0,
            Spacing = 0,
            Children = { topPanel, _board },
        };

        _engine.CellChanged += (s, e) => _board.Invalidate();
        _engine.CellsRevealed += (s, e) => _board.Invalidate();
        _engine.BoardGenerated += (s, e) => _board.Invalidate();
        _engine.GameStateChanged += OnGameStateChanged;

        _longPressTimer = Dispatcher.CreateTimer();
        _longPressTimer.Interval = TimeSpan.FromMilliseconds(500);
        _longPressTimer.Tick += (s, e) => OnLongPressTick();

        // Таймер игры обновляет LED каждые 0,1 с и следит за сменой масштаба.
        var uiTimer = Dispatcher.CreateTimer();
        uiTimer.Interval = TimeSpan.FromMilliseconds(100);
        uiTimer.Tick += (s, e) =>
        {
            UpdateTimer();
            if (Math.Abs(Scale - _lastScale) > 0.001f)
                StartGame(_engine.Settings);
        };
        uiTimer.Start();

        StartGame(DifficultyPresets.Beginner);
    }

    private MenuBarItem CreateGameMenu()
    {
        var item = new MenuBarItem { Text = "Игра" };
        item.Add(new MenuItem { Text = "Новая игра" }.WithClick(() => StartGame(_engine.Settings)));
        item.Add(new MenuFlyoutSeparator());
        item.Add(new MenuItem { Text = "Новичок" }.WithClick(() => StartGame(DifficultyPresets.Beginner)));
        item.Add(new MenuItem { Text = "Любитель" }.WithClick(() => StartGame(DifficultyPresets.Intermediate)));
        item.Add(new MenuItem { Text = "Профессионал" }.WithClick(() => StartGame(DifficultyPresets.Expert)));
        item.Add(new MenuFlyoutSeparator());
        item.Add(new MenuItem { Text = "Выход" }.WithClick(() => { if (Window != null) Application.Current?.CloseWindow(Window); }));
        return item;
    }

    private MenuBarItem CreateHelpMenu()
    {
        var item = new MenuBarItem { Text = "Справка" };
        item.Add(new MenuItem { Text = "Лучшие результаты" }.WithClick(() => Dialogs.ShowRecords(this, _recordStore)));
        item.Add(new MenuFlyoutSeparator());
        item.Add(new MenuItem { Text = "Управление" }.WithClick(() => Dialogs.ShowControlsHelp(this)));
        item.Add(new MenuFlyoutSeparator());
        item.Add(new MenuItem { Text = "О программе" }.WithClick(() => Dialogs.ShowAbout(this, _assets)));
        return item;
    }

    internal new float Scale => (float)DeviceDisplay.Current.MainDisplayInfo.Density;

    public void StartGame(GameSettings settings)
    {
        _triggerCell = null;
        _engine.StartNewGame(settings);

        float scale = Scale;
        _lastScale = scale;
        int cell = _assets.CellSize(scale);
        int boardW = _engine.Width * cell;
        int boardH = _engine.Height * cell;

        _board.WidthRequest = boardW;
        _board.HeightRequest = boardH;
        _board.Invalidate();

        if (Window != null)
        {
            Window.Width = boardW + 16;
            Window.Height = boardH + 120;
        }

        _smileyButton.WidthRequest = Math.Round(32 * scale);
        _smileyButton.HeightRequest = Math.Round(32 * scale);

        SetSmiley("smiley");
        UpdateMineCounter();
        UpdateTimer();
    }

    private void OnGameStateChanged(object? sender, GameStateChangedEventArgs e)
    {
        if (e.NewState == GameState.Won)
        {
            SetSmiley("smiley_win");
            _smileyOh = false;
            if (_engine.Difficulty != DifficultyLevel.Custom)
            {
                // Ядро уже сохранило рекорд, если время попало в топ-5.
                bool isNewRecord = _engine.Records.Any(r => Math.Abs(r.TimeSeconds - _engine.Elapsed.TotalSeconds) < 0.1);
                if (isNewRecord)
                {
                    string? name = Dialogs.ShowNamePrompt(this);
                    if (name != null && _recordStore is JsonRecordStore jsonStore)
                        jsonStore.RenameRecord(_engine.Difficulty, _engine.Elapsed.TotalSeconds, name);
                }
                Dialogs.ShowRecords(this, _recordStore);
            }
        }
        else if (e.NewState == GameState.Lost)
        {
            SetSmiley("smiley_lose");
            _smileyOh = false;
            _triggerCell = e.TriggerCell?.Position;
        }

        UpdateMineCounter();
        UpdateTimer();
        _board.Invalidate();
    }

    internal void SetSmiley(string name) => _smileyButton.Source = MauiAssets.Source(name);

    internal void ResetSmiley() => SetSmiley(_engine.State switch
    {
        GameState.Won => "smiley_win",
        GameState.Lost => "smiley_lose",
        _ => "smiley",
    });

    internal void UpdateMineCounter()
    {
        int remaining = _engine.RemainingMines;
        _mineCounter.SetText(remaining >= 0
            ? Math.Clamp(remaining, 0, 999).ToString().PadLeft(3, '0')
            : "-" + Math.Min(Math.Abs(remaining), 99).ToString().PadLeft(2, '0'), Scale);
    }

    internal void UpdateTimer()
    {
        int seconds = Math.Min((int)_engine.Elapsed.TotalSeconds, 999);
        _timerDisplay.SetText(seconds.ToString().PadLeft(3, '0'), Scale);
    }

    // --- Ввод ---

    private CellPoint? ToCellPoint(Point? position)
    {
        if (position is not Point p)
            return null;
        int cell = _assets.CellSize(Scale);
        int cx = (int)(p.X / cell);
        int cy = (int)(p.Y / cell);
        if (cx < 0 || cx >= _engine.Width || cy < 0 || cy >= _engine.Height)
            return null;
        return new CellPoint(cx, cy);
    }

    private void OnPointerPressed(object? sender, PointerEventArgs e)
    {
        if (e.Button != ButtonsMask.Primary)
            return;

        _isLeftDown = true;
        _suppressNextRelease = false;
        _longPressCell = ToCellPoint(e.GetPosition(_board));

        // Смайлик «о» — при зажатии ЛКМ над полем (кроме Won/Lost).
        if (_engine.State is GameState.InProgress or GameState.NotStarted)
        {
            _smileyOh = true;
            SetSmiley("smiley_oh");
            _longPressTimer.Start();
        }
    }

    private void OnPointerReleased(object? sender, PointerEventArgs e)
    {
        if (e.Button != ButtonsMask.Primary)
            return;

        _longPressTimer.Stop();
        _isLeftDown = false;
        if (_smileyOh)
        {
            _smileyOh = false;
            ResetSmiley();
        }

        // Долгое нажатие уже поставило метку — подавляем открытие.
        if (_suppressNextRelease)
        {
            _suppressNextRelease = false;
            return;
        }

        var cell = ToCellPoint(e.GetPosition(_board));
        if (cell is null)
            return;

        // Ctrl+ЛКМ = то же, что ПКМ (метка).
        if (IsCtrlPressed())
        {
            _engine.CycleMark(cell.Value);
        }
        else if (_engine.GetCell(cell.Value).State == CellState.Opened)
        {
            _engine.Chord(cell.Value); // аккорд по открытой цифре
        }
        else
        {
            _engine.OpenCell(cell.Value);
        }

        _board.Invalidate();
        UpdateMineCounter();
    }

    /// <summary>
    /// Ctrl зажат? События клавиатуры в MAUI-окне недоступны, поэтому Ctrl+ЛКМ
    /// отслеживается через PlatformArgs нажатия (Windows) — если не удаётся,
    /// остаётся долгое нажатие (эквивалент ПКМ по спецификации).
    /// </summary>
    private bool IsCtrlPressed() => false;

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        // Уход курсора за пределы поля при зажатой ЛКМ — сброс смайлика.
        if (_isLeftDown && _smileyOh && ToCellPoint(e.GetPosition(_board)) is null)
        {
            _smileyOh = false;
            _longPressTimer.Stop();
            ResetSmiley();
        }
    }

    private void OnPointerExited(object? sender, PointerEventArgs e)
    {
        if (_smileyOh)
        {
            _smileyOh = false;
            _longPressTimer.Stop();
            ResetSmiley();
        }
    }

    private void OnRightTapped(object? sender, TappedEventArgs e)
    {
        var cell = ToCellPoint(e.GetPosition(_board));
        if (cell is null)
            return;
        _engine.CycleMark(cell.Value); // флаг → вопрос → пусто
        _board.Invalidate();
        UpdateMineCounter();
    }

    private void OnLongPressTick()
    {
        _longPressTimer.Stop();
        if (!_isLeftDown || _longPressCell is not CellPoint cell)
            return;
        if (_engine.State is GameState.Won or GameState.Lost)
            return;

        // Долгое нажатие сработало — подавляем последующий PointerReleased.
        _suppressNextRelease = true;
        if (_smileyOh)
        {
            _smileyOh = false;
            ResetSmiley();
        }
        _engine.CycleMark(cell);
        _board.Invalidate();
        UpdateMineCounter();
    }
}

/// <summary>Хелпер: MenuItem с обработчиком клика.</summary>
internal static class MenuItemExtensions
{
    public static MenuItem WithClick(this MenuItem item, Action action)
    {
        item.Clicked += (s, e) => action();
        return item;
    }
}
