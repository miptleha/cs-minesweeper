using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using MinesweeperCore.Abstractions;
using MinesweeperCore.Domain;
using MinesweeperCore.Engine;
using MinesweeperCore.Events;
using MinesweeperCore.Infrastructure;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace MinesweeperWinUi3;

/// <summary>
/// Представление одной клетки поля. Логика отображения — по таблице §18 docs/02-GAME-RULES.md.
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
            BackgroundImage = WinUi3Assets.Get("cell_closed", 24);
            OverlayImage = WinUi3Assets.Get("cell_flag", 24);
            return;
        }

        switch (info.State)
        {
            case CellState.WrongFlag:
                BackgroundImage = WinUi3Assets.Get("cell_wrong_flag", 24);
                OverlayImage = null;
                break;

            case CellState.Opened when Position == triggerCell:
                BackgroundImage = WinUi3Assets.Get("cell_exploded", 24);
                OverlayImage = null;
                break;

            case CellState.Opened when info.Content == CellContent.Mine:
                BackgroundImage = WinUi3Assets.Get("cell_empty", 24);
                OverlayImage = WinUi3Assets.Get("bomb", 24);
                break;

            case CellState.Opened when info.Content == CellContent.Number:
                BackgroundImage = WinUi3Assets.Get("cell_empty", 24);
                OverlayImage = WinUi3Assets.Get($"digit_{info.AdjacentMines}", 24);
                break;

            case CellState.Opened when info.Content == CellContent.Empty:
                BackgroundImage = WinUi3Assets.Get("cell_empty", 24);
                OverlayImage = null;
                break;

            case CellState.Flagged:
                BackgroundImage = WinUi3Assets.Get("cell_closed", 24);
                OverlayImage = WinUi3Assets.Get("cell_flag", 24);
                break;

            case CellState.Question:
                BackgroundImage = WinUi3Assets.Get("cell_closed", 24);
                OverlayImage = WinUi3Assets.Get("cell_question", 24);
                break;

            case CellState.Closed:
            default:
                BackgroundImage = WinUi3Assets.Get("cell_closed", 24);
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
/// LED-дисплей: минус (при отрицательном) + цифры timer_N.
/// </summary>
public sealed class LedDisplayViewModel
{
    public ObservableCollection<ImageSource> Digits { get; } = new();

    public void SetValue(int value, bool allowMinus)
    {
        Digits.Clear();
        if (allowMinus && value < 0)
        {
            Digits.Add(WinUi3Assets.Get("minus", 24));
            var s = Math.Min(Math.Abs(value), 99).ToString("D2");
            foreach (var c in s)
                Digits.Add(WinUi3Assets.Get($"timer_{c}", 24));
            return;
        }
        var str = Math.Clamp(value, 0, 999).ToString("D3");
        foreach (var c in str)
            Digits.Add(WinUi3Assets.Get($"timer_{c}", 24));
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

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler? DisplayInvalidated;

    /// <summary>Триггерная клетка поражения (для cell_exploded), сбрасывается на новой игре.</summary>
    public CellPoint? TriggerCell { get; private set; }

    /// <summary>Срабатывает при победе (для диалога NamePrompt).</summary>
    public event EventHandler? GameWon;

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

        StartGame(DifficultyPresets.Beginner);
    }

    public void StartGame(GameSettings settings)
    {
        _triggerCell = null;
        TriggerCell = null;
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

        // Смена уровня меняет размер поля — окно подстраивается под него.
        DisplayInvalidated?.Invoke(this, EventArgs.Empty);
    }

    public void SetSmiley(string name) => SmileyImage = WinUi3Assets.Get(name, 28);

    public void RefreshMineCounter() => UpdateMineCounter();
    public void RefreshTimer() => UpdateTimer();

    private ImageSource? _smileyImage;
    public ImageSource SmileyImage { get => _smileyImage!; private set => SetField(ref _smileyImage, value); }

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
                if (_engine.Difficulty != DifficultyLevel.Custom)
                    GameWon?.Invoke(this, EventArgs.Empty);
                break;

            case GameState.Lost:
                SetSmiley("smiley_lose");
                _triggerCell = e.TriggerCell?.Position;
                TriggerCell = _triggerCell;
                foreach (var c in Cells)
                    c.Update(_engine.GetCell(c.Position), _triggerCell, false);
                break;
        }

        UpdateMineCounter();
        UpdateTimer();
    }

    public void Dispose()
    {
        _engine.CellChanged -= OnCellChanged;
        _engine.CellsRevealed -= OnCellsRevealed;
        _engine.BoardGenerated -= OnBoardGenerated;
        _engine.GameStateChanged -= OnGameStateChanged;
        _engine.Dispose();
    }
}
