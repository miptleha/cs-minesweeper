using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using MinesweeperCore.Abstractions;
using MinesweeperCore.Domain;
using MinesweeperCore.Infrastructure;
using Windows.System;
using Windows.UI.Core;

namespace MinesweeperWinUi3;

/// <summary>
/// Главное окно-страница: MenuBar пакета Uno, TopPanel (LED, смайлик), поле.
/// Клетки 24×24 вплотную. Все диалоги — ContentDialog (модальные).
/// </summary>
public sealed partial class MainPage : Page
{
    public MainViewModel Vm { get; } = new MainViewModel();

    // Поле: два Image (фон + наложение) на клетку.
    private Image[,]? _backgroundImages;
    private Image[,]? _overlayImages;

    private bool _leftDown = false;
    private bool _suppressNextRelease = false;

    // Долгое нажатие (~0,5 с) — метка, как по ПКМ (тачпад/тачскрин).
    private readonly DispatcherTimer _longPressTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private CellPoint? _longPressCell = null;

    // Таймер игры: обновление LED каждые 100 мс.
    private readonly DispatcherTimer _clockTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };

    private const string ControlsHelpText =
        "ЛКМ — открыть клетку; повторный ЛКМ по открытой цифре — аккорд (открыть соседей)." + "\n" +
        "ПКМ — метка: флаг → вопрос → пусто." + "\n" +
        "Ctrl+ЛКМ или долгое нажатие (~0,5 с) — то же, что ПКМ.";

    public MainPage()
    {
        this.InitializeComponent();

        Vm.DisplayInvalidated += (_, _) => RebuildBoard();
        Vm.GameWon += (_, _) => _ = ShowNamePromptThenRecordsAsync();
        RebuildBoard();

        // При старте App.MainWindow ещё не назначен (OnLaunched выполнится позже),
        // поэтому первый Resize из RebuildBoard не срабатывает и окно остаётся
        // большого размера. Подгоняем окно после фактической загрузки страницы.
        this.Loaded += (s, e) => UpdateWindowSize();

        _longPressTimer.Tick += OnLongPressTick;
        _clockTimer.Tick += (_, _) => Vm.RefreshTimer();
        _clockTimer.Start();

        try
        {
            // Иконка окна приложения (AppWindow) — bomb.png (Content-ассет).
            var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "bomb.png");
            var app = (App)Application.Current;
            if (File.Exists(iconPath) && app.MainWindow is not null)
            {
                app.MainWindow.AppWindow.SetIcon(iconPath);
            }
        }
        catch
        {
            // Иконка не критична для запуска.
        }
    }

    /// <summary>Пересборка поля под текущий уровень (клетки 24×24 вплотную).</summary>
    private void RebuildBoard()
    {
        var board = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0),
            Padding = new Thickness(0)
        };
        for (int y = 0; y < Vm.Height; y++)
            board.RowDefinitions.Add(new RowDefinition { Height = new GridLength(24) });
        for (int x = 0; x < Vm.Width; x++)
            board.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });

        _backgroundImages = new Image[Vm.Height, Vm.Width];
        _overlayImages = new Image[Vm.Height, Vm.Width];

        for (int y = 0; y < Vm.Height; y++)
        {
            for (int x = 0; x < Vm.Width; x++)
            {
                var bg = new Image { Width = 24, Height = 24, Stretch = Stretch.Fill };
                var ov = new Image { Width = 24, Height = 24, Stretch = Stretch.Fill };
                Grid.SetRow(bg, y);
                Grid.SetColumn(bg, x);
                Grid.SetRow(ov, y);
                Grid.SetColumn(ov, x);
                board.Children.Add(bg);
                board.Children.Add(ov);
                _backgroundImages[y, x] = bg;
                _overlayImages[y, x] = ov;
            }
        }

        BoardHost.Child = board;
        RefreshAllCells();
        UpdateWindowSize();
    }

    private void RefreshAllCells()
    {
        for (int y = 0; y < Vm.Height; y++)
            for (int x = 0; x < Vm.Width; x++)
                UpdateCellVisual(new CellPoint(x, y));
    }

    private void UpdateCellVisual(CellPoint p)
    {
        if (_backgroundImages is null || _overlayImages is null) return;
        var info = Vm.Engine.GetCell(p);
        var trigger = Vm.TriggerCell;
        bool showFlags = Vm.State == GameState.Won;

        var bg = _backgroundImages[p.Y, p.X];
        var ov = _overlayImages[p.Y, p.X];

        // Победа: все закрытые клетки гарантированно мины — рисуем флаг (§17.1)
        if (showFlags && info.State is CellState.Closed or CellState.Flagged or CellState.Question)
        {
            bg.Source = WinUi3Assets.Get("cell_closed", 24);
            ov.Source = WinUi3Assets.Get("cell_flag", 24);
            return;
        }

        switch (info.State)
        {
            case CellState.WrongFlag:
                bg.Source = WinUi3Assets.Get("cell_wrong_flag", 24);
                ov.Source = null;
                break;
            case CellState.Opened when p == trigger:
                bg.Source = WinUi3Assets.Get("cell_exploded", 24);
                ov.Source = null;
                break;
            case CellState.Opened when info.Content == CellContent.Mine:
                bg.Source = WinUi3Assets.Get("cell_empty", 24);
                ov.Source = WinUi3Assets.Get("bomb", 24);
                break;
            case CellState.Opened when info.Content == CellContent.Number:
                bg.Source = WinUi3Assets.Get("cell_empty", 24);
                ov.Source = WinUi3Assets.Get($"digit_{info.AdjacentMines}", 24);
                break;
            case CellState.Opened when info.Content == CellContent.Empty:
                bg.Source = WinUi3Assets.Get("cell_empty", 24);
                ov.Source = null;
                break;
            case CellState.Flagged:
                bg.Source = WinUi3Assets.Get("cell_closed", 24);
                ov.Source = WinUi3Assets.Get("cell_flag", 24);
                break;
            case CellState.Question:
                bg.Source = WinUi3Assets.Get("cell_closed", 24);
                ov.Source = WinUi3Assets.Get("cell_question", 24);
                break;
            default:
                bg.Source = WinUi3Assets.Get("cell_closed", 24);
                ov.Source = null;
                break;
        }
    }

    // --- Ввод ---

    private CellPoint? ToCellPoint(Windows.Foundation.Point p)
    {
        int x = (int)(p.X / 24.0);
        int y = (int)(p.Y / 24.0);
        if (x < 0 || x >= Vm.Width || y < 0 || y >= Vm.Height) return null;
        return new CellPoint(x, y);
    }

    private static bool IsCtrlDown()
    {
        try
        {
            var state = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control);
            return state.HasFlag(CoreVirtualKeyStates.Down);
        }
        catch
        {
            return false;
        }
    }

    private void ResetSmileyForCurrentState()
    {
        Vm.SetSmiley(Vm.State switch
        {
            GameState.Won => "smiley_win",
            GameState.Lost => "smiley_lose",
            _ => "smiley"
        });
    }

    private void OnBoardPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(BoardHost);
        var cell = ToCellPoint(point.Position);

        if (point.Properties.IsLeftButtonPressed)
        {
            _leftDown = true;
            _longPressCell = cell;
            _longPressTimer.Start();
        }

        // Смайлик «о» — при зажатии ЛКМ над полем (любой клеткой).
        if (point.Properties.IsLeftButtonPressed
            && (Vm.State == GameState.InProgress || Vm.State == GameState.NotStarted))
        {
            Vm.SetSmiley("smiley_oh");
        }

        BoardHost.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void OnBoardPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(BoardHost);
        BoardHost.ReleasePointerCapture(e.Pointer);

        if (!point.Properties.IsLeftButtonPressed)
        {
            _leftDown = false;
            _longPressTimer.Stop();
        }

        if (_suppressNextRelease)
        {
            _suppressNextRelease = false;
            ResetSmileyForCurrentState();
            e.Handled = true;
            return;
        }

        ResetSmileyForCurrentState();

        var cell = ToCellPoint(point.Position);
        if (!cell.HasValue)
        {
            e.Handled = true;
            return;
        }

        // Действия выполняются по отпусканию кнопки (семантика Click).
        if (point.Properties.PointerUpdateKind == PointerUpdateKind.RightButtonReleased)
        {
            Vm.Engine.CycleMark(cell.Value);
            RefreshCellAndCounter(cell.Value);
            e.Handled = true;
            return;
        }

        if (point.Properties.PointerUpdateKind == PointerUpdateKind.LeftButtonReleased)
        {
            if (IsCtrlDown())
            {
                Vm.Engine.CycleMark(cell.Value);
            }
            else if (Vm.Engine.GetCell(cell.Value).State == CellState.Opened)
            {
                Vm.Engine.Chord(cell.Value);
            }
            else
            {
                Vm.Engine.OpenCell(cell.Value);
            }
            RefreshCellAndCounter(cell.Value);
        }

        e.Handled = true;
    }

    private void OnBoardPointerExited(object sender, PointerRoutedEventArgs e)
    {
        _longPressTimer.Stop();
        ResetSmileyForCurrentState();
    }

    private void RefreshCellAndCounter(CellPoint cell)
    {
        UpdateCellVisual(cell);
        Vm.RefreshMineCounter();
    }

    private void OnLongPressTick(object? sender, object e)
    {
        _longPressTimer.Stop();

        if (_longPressCell is not CellPoint cell) return;
        if (!_leftDown) return;
        if (Vm.State != GameState.InProgress && Vm.State != GameState.NotStarted) return;

        _suppressNextRelease = true;
        ResetSmileyForCurrentState();
        Vm.Engine.CycleMark(cell);
        RefreshCellAndCounter(cell);
    }

    private void OnBoardRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        // Дублирование ПКМ (семантика отпускания правой кнопки).
        var cell = ToCellPoint(e.GetPosition(BoardHost));
        if (cell.HasValue)
        {
            Vm.Engine.CycleMark(cell.Value);
            RefreshCellAndCounter(cell.Value);
        }
        e.Handled = true;
    }

    // --- Меню ---

    private void OnSmileyClick(object sender, RoutedEventArgs e) => Vm.StartGame(Vm.Settings);

    private void OnNewGameClick(object sender, RoutedEventArgs e) => Vm.StartGame(Vm.Settings);

    private void OnBeginnerClick(object sender, RoutedEventArgs e) => Vm.StartGame(DifficultyPresets.Beginner);

    private void OnIntermediateClick(object sender, RoutedEventArgs e) => Vm.StartGame(DifficultyPresets.Intermediate);

    private void OnExpertClick(object sender, RoutedEventArgs e) => Vm.StartGame(DifficultyPresets.Expert);

    private void OnExitClick(object sender, RoutedEventArgs e) => Application.Current.Exit();

    private void OnRecordsClick(object sender, RoutedEventArgs e) => _ = ShowRecordsDialogAsync();

    private void OnControlsClick(object sender, RoutedEventArgs e) => _ = ShowControlsDialogAsync();

    private void OnAboutClick(object sender, RoutedEventArgs e) => _ = ShowAboutDialogAsync();

    // --- Диалоги (ContentDialog — модальные) ---

    private async System.Threading.Tasks.Task ShowControlsDialogAsync()
    {
        var dialog = new ContentDialog
        {
            Title = "Управление",
            Content = new TextBlock { Text = ControlsHelpText, TextWrapping = TextWrapping.Wrap, MaxWidth = DialogMaxWidth() },
            CloseButtonText = "OK",
            XamlRoot = this.XamlRoot
        };
        await dialog.ShowAsync();
    }

    /// <summary>Максимальная ширина содержимого диалога — по размерам окна (диалог модальный, влезает целиком).</summary>
    private double DialogMaxWidth()
    {
        try
        {
            return this.XamlRoot.Size.Width * 0.9;
        }
        catch
        {
            return 320;
        }
    }

    private async System.Threading.Tasks.Task ShowAboutDialogAsync()
    {
        var bombImage = new Image
        {
            Source = WinUi3Assets.GetOriginal("bomb"),
            Width = 64,
            Height = 64,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 0, 15, 0)
        };

        var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
        textStack.Children.Add(new TextBlock { Text = "Сапёр", FontSize = 20, FontWeight = Microsoft.UI.Text.FontWeights.Bold, Margin = new Thickness(0, 0, 0, 5) });
        textStack.Children.Add(new TextBlock { Text = "Классическая игра «Сапёр».", Margin = new Thickness(0, 0, 0, 3) });
        textStack.Children.Add(new TextBlock { Text = "Автор: miptleha." });

        var top = new StackPanel { Orientation = Orientation.Horizontal };
        top.Children.Add(bombImage);
        top.Children.Add(textStack);

        var link = new HyperlinkButton
        {
            Content = "Скачать последнюю версию с GitHub",
            NavigateUri = new Uri("https://github.com/miptleha/cs-minesweeper")
        };

        var ok = new Button { Content = "OK", Width = 80, Margin = new Thickness(0, 20, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
        var content = new StackPanel { Margin = new Thickness(10) };
        content.Children.Add(top);
        content.Children.Add(link);
        content.Children.Add(ok);

        var dialog = new ContentDialog
        {
            Title = "О программе",
            Content = content,
            CloseButtonText = " ",
            XamlRoot = this.XamlRoot
        };
        ok.Click += (_, _) => dialog.Hide();
        await dialog.ShowAsync();
    }

    /// <summary>Окно «Лучшие результаты»: вкладки уровней (TabView пакета), таблица топ-5.</summary>
    private async System.Threading.Tasks.Task ShowRecordsDialogAsync()
    {
        var tabs = new TabView { MinHeight = 150, MaxWidth = DialogMaxWidth() };
        AddRecordTab(tabs, "Новичок", DifficultyLevel.Beginner);
        AddRecordTab(tabs, "Любитель", DifficultyLevel.Intermediate);
        AddRecordTab(tabs, "Профессионал", DifficultyLevel.Expert);

        var dialog = new ContentDialog
        {
            Title = "Лучшие результаты",
            Content = tabs,
            CloseButtonText = "Закрыть",
            XamlRoot = this.XamlRoot
        };
        await dialog.ShowAsync();
    }

    private void AddRecordTab(TabView tabs, string header, DifficultyLevel level)
    {
        var records = Vm.RecordStore.LoadRecords(level).ToList();

        var list = new ListView { SelectionMode = ListViewSelectionMode.None };
        for (int i = 0; i < records.Count; i++)
        {
            var name = string.IsNullOrWhiteSpace(records[i].PlayerName) ? "Аноним" : records[i].PlayerName;
            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });

            var rank = new TextBlock { Text = (i + 1).ToString(), VerticalAlignment = VerticalAlignment.Center };
            var player = new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(player, 1);
            var time = new TextBlock { Text = $"{records[i].TimeSeconds:F1} сек", VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(time, 2);
            row.Children.Add(rank);
            row.Children.Add(player);
            row.Children.Add(time);

            list.Items.Add(row);
        }
        if (records.Count == 0)
        {
            list.Items.Add(new TextBlock { Text = "Пока нет результатов", Margin = new Thickness(0, 8, 0, 0), Opacity = 0.6 });
        }

        tabs.TabItems.Add(new TabViewItem { Header = header, Content = list, IsClosable = false });
    }

    // --- Победа: NamePrompt + таблица рекордов ---

    /// <summary>
    /// Победа: диалог ввода имени при попадании в топ-5, затем таблица рекордов.
    /// </summary>
    private async System.Threading.Tasks.Task ShowNamePromptThenRecordsAsync()
    {
        if (Vm.Difficulty == DifficultyLevel.Custom) return;

        bool isNewRecord = Vm.Engine.Records.Any(r => Math.Abs(r.TimeSeconds - Vm.ElapsedSeconds) < 0.1);

        if (isNewRecord)
        {
            var nameBox = new TextBox { Text = "Игрок", PlaceholderText = "Введите имя игрока", Margin = new Thickness(0, 8, 0, 0) };
            var content = new StackPanel();
            content.Children.Add(new TextBlock { Text = "Введите ваше имя:" });
            content.Children.Add(nameBox);

            var dialog = new ContentDialog
            {
                Title = "Новый рекорд!",
                Content = content,
                PrimaryButtonText = "OK",
                SecondaryButtonText = "Отмена",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = this.XamlRoot
            };
            var result = await dialog.ShowAsync();

            if (result == ContentDialogResult.Primary)
            {
                var playerName = string.IsNullOrWhiteSpace(nameBox.Text) ? "Аноним" : nameBox.Text.Trim();
                if (Vm.RecordStore is JsonRecordStore jsonStore)
                    jsonStore.RenameRecord(Vm.Difficulty, Vm.ElapsedSeconds, playerName);
            }
        }

        await ShowRecordsDialogAsync();
    }

    // --- Размер окна под поле ---

    /// <summary>
    /// Окно подстраивается под поле: меню + TopPanel + Board.
    /// WinUI не умеет SizeToContent, поэтому размер считается по контенту.
    /// </summary>
    private void UpdateWindowSize()
    {
        try
        {
            int boardWidth = Vm.Width * 24;
            int topPanelWidth = 10 + 3 * 24 + 12 + 32 + 12 + 3 * 24 + 10;
            int width = Math.Max(boardWidth, topPanelWidth) + 16;

            // Высота: строка заголовка (~48) + меню (~40) + TopPanel (48) + поле.
            int height = 48 + 40 + 48 + Vm.Height * 24 + 8;

            var scale = this.XamlRoot?.RasterizationScale ?? 1.0;
            var app = (App)Application.Current;
            if (app.MainWindow is null) return;
            app.MainWindow.AppWindow.Resize(new Windows.Graphics.SizeInt32(
                (int)Math.Round(width * scale), (int)Math.Round(height * scale)));
        }
        catch
        {
            // Ресайз не критичен для запуска.
        }
    }
}
