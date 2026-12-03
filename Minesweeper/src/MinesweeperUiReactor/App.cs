using System.IO;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;   // ContentDialogElement, Element и др.
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls; // HorizontalAlignment, ContentDialogButton/Result
using Microsoft.UI.Input;
using Windows.System;
using Windows.UI.Core;
using static Microsoft.UI.Reactor.Factories;

// Иконка окна: .ico лежит рядом с exe (Content).
WindowIcon? icon = null;
try
{
    icon = WindowIcon.FromPath(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));
}
catch
{
    // иконка не критична для запуска
}

// Регистрируем весь встроенный каталог элементов (в т.ч. ContentDialogElement):
// прямое `new ContentDialogElement(...)` само по себе ничего не регистрирует,
// без этого reconciler не может смонтировать диалоги.
ReactorApp.RegisterAllBuiltIns();

// Точка входа Reactor: заголовок, размеры, иконка окна.
// Реальный размер окна подгоняется под содержимое (SizeToContent) в компоненте App.
ReactorApp.Run<App>("Сапёр", width: 320, height: 320, icon: icon);

/// <summary>
/// Корневой компонент: MenuBar пакета, TopPanel (LED-счётчики, смайлик), поле.
/// Клетки 24×24 вплотную (Grid c GridSize.Px(24)). Диалоги — ContentDialog пакета.
/// </summary>
class App : Component
{
    private readonly MinesweeperCore.Infrastructure.JsonRecordStore _recordStore = new();
    private readonly MinesweeperCore.Engine.GameEngine _engine;

    private int _version = 0;   // счётчик перерисовок
    private int _tick = 0;      // счётчик тиков таймера
    private bool _suppressNextRelease = false;
    private bool _leftDown = false;   // ЛКМ зажата над полем → smiley_oh
    private string? _dialog = null;      // null | "records" | "about" | "controls" | "name"
    private string _playerName = "Игрок";

    // Сеттеры состояния, заполняются в Render (хуки вызываются только там).
    private Action<int>? _setVersion;
    private Action<int>? _setTick;
    private Action<string?>? _setDialog;

    // Триггерная клетка поражения (cell_exploded).
    private int _triggerX = -1, _triggerY = -1;

    public App()
    {
        _engine = new MinesweeperCore.Engine.GameEngine(
            new MinesweeperCore.Infrastructure.SystemRandomProvider(), _recordStore);
        _engine.StartNewGame(MinesweeperCore.Domain.DifficultyPresets.Beginner);
        _engine.GameStateChanged += OnGameStateChanged;
    }

    private void Redraw()
    {
        if (_setVersion is not null)
        {
            _version++;
            _setVersion(_version);
        }
    }

    private void OnGameStateChanged(object? s, MinesweeperCore.Events.GameStateChangedEventArgs e)
    {
        if (e.NewState == MinesweeperCore.Domain.GameState.Lost && e.TriggerCell is not null)
        {
            _triggerX = e.TriggerCell.Position.X;
            _triggerY = e.TriggerCell.Position.Y;
        }

        Redraw();

        if (e.NewState == MinesweeperCore.Domain.GameState.Won
            && _engine.Difficulty != MinesweeperCore.Domain.DifficultyLevel.Custom)
        {
            _playerName = "Игрок";
            _dialog = "name";
            Redraw();
        }
    }

    public override Element Render()
    {
        var (version, setVersion) = UseState(_version);
        var (tick, setTick) = UseState(_tick);
        var (dialog, setDialog) = UseState(_dialog);
        var (playerName, setPlayerName) = UseState(_playerName);
        _setVersion = v => { _version = v; setVersion(v); };
        _setTick = v => { _tick = v; setTick(v); };
        _setDialog = d => { _dialog = d; setDialog(d); };

        // Окно подстраивается под поле; без ручного изменения размера.
        // UseWindow вызывается на верхнем уровне Render (безусловный порядок хуков).
        var win = UseWindow();
        UseEffect(() => win?.Update(new WindowSpec
        {
            Title = "Сапёр",
            SizeToContent = WindowSizeToContent.WidthAndHeight,
            ResizeMode = WindowResizeMode.NoResize,
        }), _engine.Settings.Width, _engine.Settings.Height);

        // Таймер: тик каждые 100 мс → перерисовка LED (Elapsed читается в Render).
        UseEffect(() =>
        {
            var cts = new CancellationTokenSource();
            _ = Task.Run(async () =>
            {
                while (!cts.IsCancellationRequested)
                {
                    try { await Task.Delay(100, cts.Token); }
                    catch (TaskCanceledException) { break; }
                    ReactorApp.UIDispatcher?.TryEnqueue(() =>
                    {
                        _tick++;
                        setTick(_tick);
                    });
                }
            });
            return () => cts.Cancel();
        }, Array.Empty<object>());

        return VStack(0,
            BuildMenuBar(),
            BuildTopPanel(),
            BuildBoard(),
            BuildDialogs(setDialog, setPlayerName)
        ).Backdrop(BackdropKind.Mica);
    }

    // --- Меню ---

    private Element BuildMenuBar() => MenuBar(
        Menu("Игра",
            MenuItem("Новая игра", () => Restart()),
            MenuSeparator(),
            MenuItem("Новичок", () => Restart(MinesweeperCore.Domain.DifficultyPresets.Beginner)),
            MenuItem("Любитель", () => Restart(MinesweeperCore.Domain.DifficultyPresets.Intermediate)),
            MenuItem("Профессионал", () => Restart(MinesweeperCore.Domain.DifficultyPresets.Expert)),
            MenuSeparator(),
            MenuItem("Выход", () => ReactorApp.PrimaryWindow?.Close())
        ),
        Menu("Справка",
            MenuItem("Лучшие результаты", () => _setDialog?.Invoke("records")),
            MenuSeparator(),
            MenuItem("Управление", () => _setDialog?.Invoke("controls")),
            MenuSeparator(),
            MenuItem("О программе", () => _setDialog?.Invoke("about"))
        )
    );

    private void Restart(MinesweeperCore.Domain.GameSettings? settings = null)
    {
        _triggerX = _triggerY = -1;
        _engine.StartNewGame(settings ?? _engine.Settings);
        Redraw();
    }

    // --- TopPanel ---

    private static string AssetPath(string name) =>
        Path.Combine(AppContext.BaseDirectory, "Assets", name + ".png");

    // Спрайты поля/LED — декоративные пиксели; состояние игры читаемо из цифр и контекстного меню.
    private Element AssetImage(string name, double w, double h) =>
        Image(AssetPath(name)).Size(w, h).AccessibilityHidden();

    private Element Led(int value, bool allowMinus)
    {
        var digits = new List<Element>();
        if (allowMinus && value < 0)
        {
            digits.Add(AssetImage("minus", 24, 32));
            var s = Math.Min(Math.Abs(value), 99).ToString("D2");
            foreach (var c in s)
                digits.Add(AssetImage($"timer_{c}", 24, 32));
        }
        else
        {
            var str = Math.Clamp(value, 0, 999).ToString("D3");
            foreach (var c in str)
                digits.Add(AssetImage($"timer_{c}", 24, 32));
        }
        return HStack(0, digits.ToArray());
    }

    private Element BuildTopPanel()
    {
        var smiley = _engine.State switch
        {
            MinesweeperCore.Domain.GameState.Won => "smiley_win",
            MinesweeperCore.Domain.GameState.Lost => "smiley_lose",
            _ when _leftDown => "smiley_oh", // зажатая ЛКМ над полем
            _ => "smiley"
        };

        return Grid(
            columns: new[] { GridSize.Auto, GridSize.Star(), GridSize.Auto },
            rows: new[] { GridSize.Px(48) },
            HStack(0, Led(_engine.RemainingMines, allowMinus: true))
                .Margin(10, 8, 0, 0).Grid(row: 0, column: 0),
            Button(Image(AssetPath(smiley)).Size(28, 28).AutomationName(smiley), () => Restart())
                .Size(32, 32).Padding(2)
                .AutomationName("Новая игра")
                .HAlign(HorizontalAlignment.Center).Grid(row: 0, column: 1),
            HStack(0, Led(Math.Min((int)_engine.Elapsed.TotalSeconds, 999), allowMinus: false))
                .Margin(0, 8, 10, 0).Grid(row: 0, column: 2)
        );
    }

    // --- Поле ---

    private Element BuildBoard()
    {
        int w = _engine.Width, h = _engine.Height;
        var rows = new GridSize[h];
        var cols = new GridSize[w];
        for (int i = 0; i < h; i++) rows[i] = GridSize.Px(24);
        for (int i = 0; i < w; i++) cols[i] = GridSize.Px(24);

        var children = new List<Element>();
        var won = _engine.State == MinesweeperCore.Domain.GameState.Won;

        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                var point = new MinesweeperCore.Domain.CellPoint(x, y);
                var info = _engine.GetCell(point);
                bool trigger = x == _triggerX && y == _triggerY;

                string bg, ov = "";
                if (won && info.State is MinesweeperCore.Domain.CellState.Closed
                    or MinesweeperCore.Domain.CellState.Flagged
                    or MinesweeperCore.Domain.CellState.Question)
                {
                    bg = "cell_closed"; ov = "cell_flag";
                }
                else if (trigger && info.State == MinesweeperCore.Domain.CellState.Opened
                    && info.Content == MinesweeperCore.Domain.CellContent.Mine)
                {
                    bg = "cell_exploded";
                }
                else
                {
                    (bg, ov) = CellImages(info);
                }

                children.Add(BuildCell(point, bg, ov).Grid(row: y, column: x));
            }
        }

        var board = Grid(cols, rows, children.ToArray());
        board.OnPointerExited((s, e) =>
        {
            _suppressNextRelease = false;
            Redraw();
        });
        return board;
    }

    private static (string bg, string ov) CellImages(MinesweeperCore.Domain.CellInfo info)
    {
        switch (info.State)
        {
            case MinesweeperCore.Domain.CellState.WrongFlag:
                return ("cell_wrong_flag", "");
            case MinesweeperCore.Domain.CellState.Opened
                when info.Content == MinesweeperCore.Domain.CellContent.Mine:
                return ("cell_empty", "bomb");
            case MinesweeperCore.Domain.CellState.Opened
                when info.Content == MinesweeperCore.Domain.CellContent.Number:
                return ("cell_empty", $"digit_{info.AdjacentMines}");
            case MinesweeperCore.Domain.CellState.Opened:
                return ("cell_empty", "");
            case MinesweeperCore.Domain.CellState.Flagged:
                return ("cell_closed", "cell_flag");
            case MinesweeperCore.Domain.CellState.Question:
                return ("cell_closed", "cell_question");
            default:
                return ("cell_closed", "");
        }
    }

    /// <summary>Клетка: фон + наложение в одной ячейке Grid, обработчики ввода.</summary>
    private Element BuildCell(MinesweeperCore.Domain.CellPoint point, string bg, string ov)
    {
        var visuals = new List<Element> { AssetImage(bg, 24, 24) };
        if (!string.IsNullOrEmpty(ov))
            visuals.Add(AssetImage(ov, 24, 24));

        bool clickable = _engine.State is MinesweeperCore.Domain.GameState.NotStarted
            or MinesweeperCore.Domain.GameState.InProgress;

        foreach (var v in visuals)
        {
            v.OnPointerPressed((s, e) =>
            {
                if (e.GetCurrentPoint(null).Properties?.IsLeftButtonPressed ?? false)
                {
                    _leftDown = true;
                    if (clickable) Redraw(); // → smiley_oh в BuildTopPanel
                }
            });
            v.OnPointerReleased((s, e) =>
            {
                _leftDown = false;
                if (_suppressNextRelease)
                {
                    _suppressNextRelease = false;
                    Redraw();
                    return;
                }
                if (!clickable) return;

                var kind = e.GetCurrentPoint(null).Properties?.PointerUpdateKind;
                if (kind == PointerUpdateKind.RightButtonReleased)
                {
                    _engine.CycleMark(point);
                }
                else if (kind == PointerUpdateKind.LeftButtonReleased)
                {
                    if (IsCtrlDown())
                        _engine.CycleMark(point);
                    else if (_engine.GetCell(point).State == MinesweeperCore.Domain.CellState.Opened)
                        _engine.Chord(point);
                    else
                        _engine.OpenCell(point);
                }
                Redraw();
            });
            v.OnRightTapped((s, e) =>
            {
                if (!clickable) return;
                _engine.CycleMark(point);
                Redraw();
            });
            v.OnLongPress(() =>
            {
                if (!clickable) return;
                _suppressNextRelease = true;
                _engine.CycleMark(point);
                Redraw();
            }, minimumDuration: TimeSpan.FromMilliseconds(500), enableMouseEmulation: true);
        }

        return Grid(new GridSize[] { GridSize.Px(24) }, new GridSize[] { GridSize.Px(24) },
            visuals.ToArray()).Padding(0).Margin(0);
    }

    private static bool IsCtrlDown()
    {
        try
        {
            return InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control)
                .HasFlag(CoreVirtualKeyStates.Down);
        }
        catch
        {
            return false;
        }
    }

    // --- Диалоги (ContentDialog пакета, IsOpen — состояние) ---

    private Element BuildDialogs(Action<string?> setDialog, Action<string> setPlayerName)
    {
        return VStack(0,
            BuildControlsDialog(setDialog),
            BuildAboutDialog(setDialog),
            BuildRecordsDialog(setDialog),
            BuildNameDialog(setDialog, setPlayerName)
        );
    }

    private Element BuildControlsDialog(Action<string?> setDialog) =>
        new ContentDialogElement("Управление",
            Body("ЛКМ — открыть клетку; повторный ЛКМ по открытой цифре — аккорд (открыть соседей).\n" +
                 "ПКМ — метка: флаг → вопрос → пусто.\n" +
                 "Ctrl+ЛКМ или долгое нажатие (~0,5 с) — то же, что ПКМ."),
            "OK")
        {
            IsOpen = _dialog == "controls",
            OnClosed = _ => setDialog(null)
        };

    private Element BuildAboutDialog(Action<string?> setDialog)
    {
        var content = VStack(8,
            HStack(15,
                Image(AssetPath("bomb")).Size(64, 64).AccessibilityHidden(), // оригинал 64×64, без ресемплинга
                VStack(3,
                    TextBlock("Сапёр").FontSize(20).FontWeight(Microsoft.UI.Text.FontWeights.Bold),
                    Body("Классическая игра «Сапёр»."),
                    Body("Автор: miptleha.")
                )
            ),
            HyperlinkButton("Скачать последнюю версию с GitHub",
                new Uri("https://github.com/miptleha/cs-minesweeper"))
        ).Margin(10);

        return new ContentDialogElement("О программе", content, "OK")
        {
            IsOpen = _dialog == "about",
            OnClosed = _ => setDialog(null)
        };
    }

    private Element BuildRecordsDialog(Action<string?> setDialog)
    {
        Element RecordRows(MinesweeperCore.Domain.DifficultyLevel level)
        {
            var rows = new List<Element>();
            var records = _recordStore.LoadRecords(level).ToList();
            for (int i = 0; i < records.Count; i++)
            {
                var name = string.IsNullOrWhiteSpace(records[i].PlayerName) ? "Аноним" : records[i].PlayerName;
                rows.Add(HStack(8,
                    TextBlock((i + 1).ToString()).Width(40),
                    TextBlock(name),
                    TextBlock($"{records[i].TimeSeconds:F1} сек").Width(80)
                ));
            }
            if (rows.Count == 0)
                rows.Add(TextBlock("Пока нет результатов").Opacity(0.6));
            return ListView(rows.ToArray());
        }

        var tabs = TabView(
            Tab("Новичок", RecordRows(MinesweeperCore.Domain.DifficultyLevel.Beginner)),
            Tab("Любитель", RecordRows(MinesweeperCore.Domain.DifficultyLevel.Intermediate)),
            Tab("Профессионал", RecordRows(MinesweeperCore.Domain.DifficultyLevel.Expert))
        );

        return new ContentDialogElement("Лучшие результаты", tabs, "Закрыть")
        {
            IsOpen = _dialog == "records",
            OnClosed = _ => setDialog(null)
        };
    }

    private Element BuildNameDialog(Action<string?> setDialog, Action<string> setPlayerName)
    {
        var content = VStack(8,
            Body("Введите ваше имя:"),
            TextBox(_playerName, v => { _playerName = v; setPlayerName(v); },
                placeholderText: "Введите имя игрока")
                .AutomationName("Имя игрока")
        );

        return new ContentDialogElement("Новый рекорд!", content, "OK")
        {
            IsOpen = _dialog == "name",
            SecondaryButtonText = "Отмена",
            DefaultButton = ContentDialogButton.Primary,
            OnClosed = result =>
            {
                if (result == ContentDialogResult.Primary)
                {
                    var playerName = string.IsNullOrWhiteSpace(_playerName) ? "Аноним" : _playerName.Trim();
                    _recordStore.RenameRecord(_engine.Difficulty, _engine.Elapsed.TotalSeconds, playerName);
                }
                setDialog("records");
            }
        };
    }
}
