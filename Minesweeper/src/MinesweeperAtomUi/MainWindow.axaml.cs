using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Input;
using Avalonia.VisualTree;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.Interactivity;
using AtomUI.Desktop.Controls;
using MinesweeperCore.Abstractions;
using MinesweeperCore.Domain;
using MinesweeperCore.Engine;
using MinesweeperCore.Events;
using MinesweeperCore.Infrastructure;
using Menu = AtomUI.Desktop.Controls.Menu;
using MenuItem = AtomUI.Desktop.Controls.MenuItem;
using Window = AtomUI.Desktop.Controls.Window;

namespace MinesweeperAtomUi;

/// <summary>
/// Главное окно «Сапёра» на AtomUI (Avalonia): окно пакета Window,
/// меню Menu/MenuItem, кнопка-смайлик Button с картинкой-контентом,
/// LED-экраны и поле — ассетная отрисовка. Вся логика — в GameEngine.
/// </summary>
public partial class MainWindow : Window
{
    private readonly GameEngine _engine;
    private readonly IRecordStore _recordStore;

    private readonly AssetImages _images = new();
    private readonly LedDisplay _mineCounter;
    private readonly LedDisplay _timerDisplay;
    private readonly AtomUI.Desktop.Controls.Button _smileyButton;
    private readonly BoardControl _board;
    private readonly Grid _topPanel;

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private double _lastScale = 1.0;

    public CellPoint? TriggerCell { get; private set; }
    internal AssetImages Images => _images;

    public MainWindow()
    {
        InitializeComponent();

        _recordStore = new JsonRecordStore();
        _engine = new GameEngine(new SystemRandomProvider(), _recordStore);

        Title = "Сапёр";
        CanResize = false;                 // окно не растягивается мышью
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        // Хром окна пакета: только кнопка закрытия, без минимизации/максимизации.
        IsMinimizeCaptionButtonVisible = false;
        IsMaximizeCaptionButtonVisible = false;
        IsFullScreenCaptionButtonVisible = false;
        try
        {
            Logo = new Image { Source = _images.Get("bomb", 24, 24), Width = 24, Height = 24 };
        }
        catch
        {
            // логотип в шапке не критичен
        }

        // Меню из пакета AtomUI (наследование от Avalonia.Menu).
        var menu = new Menu();
        var gameMenu = new MenuItem { Header = "Игра" };
        AddItem(gameMenu, new MenuItem { Header = "Новая игра", Tag = "new" });
        AddItem(gameMenu, new AtomUI.Desktop.Controls.MenuSeparator());
        AddItem(gameMenu, new MenuItem { Header = "Новичок", Tag = "beginner" });
        AddItem(gameMenu, new MenuItem { Header = "Любитель", Tag = "intermediate" });
        AddItem(gameMenu, new MenuItem { Header = "Профессионал", Tag = "expert" });
        AddItem(gameMenu, new AtomUI.Desktop.Controls.MenuSeparator());
        AddItem(gameMenu, new MenuItem { Header = "Выход", Tag = "exit" });
        var helpMenu = new MenuItem { Header = "Справка" };
        AddItem(helpMenu, new MenuItem { Header = "Лучшие результаты", Tag = "records" });
        AddItem(helpMenu, new AtomUI.Desktop.Controls.MenuSeparator());
        AddItem(helpMenu, new MenuItem { Header = "Управление", Tag = "controls" });
        AddItem(helpMenu, new AtomUI.Desktop.Controls.MenuSeparator());
        AddItem(helpMenu, new MenuItem { Header = "О программе", Tag = "about" });
        menu.Items.Add(gameMenu);
        menu.Items.Add(helpMenu);
        AddMenuHandler(gameMenu);
        AddMenuHandler(helpMenu);

        // TopPanel: LED слева, смайлик в центре, LED справа.
        _topPanel = new Grid { Height = 48, Background = Brushes.White };
        _topPanel.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Parse("*")));
        _topPanel.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        _topPanel.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Parse("*")));

        _mineCounter = new LedDisplay(_images, () => RenderScaling);
        _timerDisplay = new LedDisplay(_images, () => RenderScaling);

        _smileyButton = new AtomUI.Desktop.Controls.Button
        {
            Content = new Image { Source = _images.Get("smiley", 28, 28), Width = 28, Height = 28 },
            Width = 32,
            Height = 32,
            Padding = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center
        };
        _smileyButton.Click += (_, _) => StartGame(_engine.Settings);

        Grid.SetColumn(_mineCounter, 0);
        Grid.SetColumn(_smileyButton, 1);
        Grid.SetColumn(_timerDisplay, 2);
        _mineCounter.VerticalAlignment = VerticalAlignment.Center;
        _mineCounter.HorizontalAlignment = HorizontalAlignment.Left;
        _timerDisplay.VerticalAlignment = VerticalAlignment.Center;
        _timerDisplay.HorizontalAlignment = HorizontalAlignment.Right;
        _topPanel.Children.Add(_mineCounter);
        _topPanel.Children.Add(_smileyButton);
        _topPanel.Children.Add(_timerDisplay);
        _topPanel.Margin = new Thickness(10, 8, 10, 8);

        _board = new BoardControl(_engine, this);

        var root = new DockPanel();
        root.Children.Add(menu);
        DockPanel.SetDock(menu, Dock.Top);
        root.Children.Add(_topPanel);
        DockPanel.SetDock(_topPanel, Dock.Top);
        root.Children.Add(_board);
        Content = root;

        _engine.CellChanged += (_, _) => { _board.InvalidateVisual(); UpdateMineCounter(); };
        _engine.CellsRevealed += (_, _) => _board.InvalidateVisual();
        _engine.GameStateChanged += OnGameStateChanged;
        _engine.BoardGenerated += (_, _) => UpdateMineCounter();

        _timer.Tick += (_, _) => OnTimerTick();
        _timer.Start();

        Opened += (_, _) => StartGame(DifficultyPresets.Beginner);

        // ESC закрывает открытый модальный диалог.
        AddHandler(InputElement.KeyDownEvent, OnEscKeyDown, RoutingStrategies.Tunnel);
    }

    private void OnEscKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        if (TopLevel.GetTopLevel(this) is { } topLevel)
        {
            bool closed = false;
            CloseOpenDialogs(topLevel, ref closed);
            if (closed) e.Handled = true;
        }
    }

    private static void CloseOpenDialogs(Visual visual, ref bool closed)
    {
        foreach (var child in visual.GetVisualChildren())
        {
            if (child is AtomUI.Desktop.Controls.Dialog { IsOpen: true } dialog)
            {
                dialog.Reject();
                closed = true;
            }
            CloseOpenDialogs(child, ref closed);
        }
    }

    private static void AddItem(MenuItem menu, object item) => menu.Items.Add(item);

    private void AddMenuHandler(MenuItem menu)
    {
        foreach (var child in menu.Items)
        {
            if (child is MenuItem item)
                item.Click += OnMenuItemClick;
        }
    }

    private void OnMenuItemClick(object? sender, RoutedEventArgs e)
    {
        switch ((sender as MenuItem)?.Tag as string)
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

    private void OnTimerTick()
    {
        UpdateTimer();

        // Системный масштаб (DPI): реагируем на лету — окно и кэш ресемплинга пересчитываются.
        var scale = RenderScaling;
        if (Math.Abs(scale - _lastScale) > 0.001)
        {
            _lastScale = scale;
            _images.Clear();
            StartGame(_engine.Settings);
        }
    }

    private void StartGame(GameSettings settings)
    {
        TriggerCell = null;
        _board.CancelLongPress();

        _engine.StartNewGame(settings);
        _board.ResizeToBoard();

        // Окно строго по размеру контента (AtomUI.Window не всегда учитывает
        // SizeToContent с собственной рамкой): пересчитываем после раскладки.
        Dispatcher.UIThread.Post(() =>
        {
            if (Content is DockPanel root)
            {
                root.Measure(Size.Infinity);
                var desired = root.DesiredSize;
                SizeToContent = SizeToContent.Manual;
                ClientSize = desired;

                // Рамка AtomUI занимает часть клиентской области: измеряем её
                // фактические вставки и добавляем к размеру окна.
                Dispatcher.UIThread.Post(() =>
                {
                    double dx = desired.Width - root.Bounds.Width;
                    double dy = desired.Height - root.Bounds.Height;
                    if (dx > 0.5 || dy > 0.5)
                        ClientSize = new Size(desired.Width + dx, desired.Height + dy);
                }, DispatcherPriority.Background);
            }
        }, DispatcherPriority.Loaded);

        SetSmiley("smiley");
        UpdateMineCounter();
        UpdateTimer();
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
                    Dialogs.ShowNamePrompt(this, _recordStore, _engine);
                else
                    Dialogs.ShowRecords(this, _recordStore);
            }
        }
        else if (e.NewState == GameState.Lost)
        {
            SetSmiley("smiley_lose");
            TriggerCell = e.TriggerCell?.Position;
        }

        UpdateMineCounter();
        UpdateTimer();
        _board.InvalidateVisual();
    }

    internal void SetSmiley(string name) =>
        ((Image)_smileyButton.Content!).Source = _images.Get(name, 28, 28);

    internal void SetSmileyOh() => SetSmiley("smiley_oh");

    internal void ResetSmiley() => SetSmiley(_engine.State switch
    {
        GameState.Won => "smiley_win",
        GameState.Lost => "smiley_lose",
        _ => "smiley"
    });

    /// <summary>LED-текст счётчика мин: 3 цифры или минус и 2 цифры.</summary>
    internal void UpdateMineCounter()
    {
        int remaining = _engine.RemainingMines;
        if (remaining >= 0)
            _mineCounter.SetText(Math.Clamp(remaining, 0, 999).ToString().PadLeft(3, '0'));
        else
            _mineCounter.SetText("-" + Math.Min(Math.Abs(remaining), 99).ToString().PadLeft(2, '0'));
    }

    internal void UpdateTimer()
    {
        var seconds = Math.Min((int)_engine.Elapsed.TotalSeconds, 999);
        _timerDisplay.SetText(seconds.ToString().PadLeft(3, '0'));
    }
}
