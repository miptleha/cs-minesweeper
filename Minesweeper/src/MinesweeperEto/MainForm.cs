using Eto.Drawing;
using Eto.Forms;
using MinesweeperCore.Abstractions;
using MinesweeperCore.Domain;
using MinesweeperCore.Engine;
using MinesweeperCore.Events;
using MinesweeperCore.Infrastructure;

namespace MinesweeperEto
{
    /// <summary>
    /// Главное окно «Сапёра» на Eto.Forms: MenuBar, панель с LED-счётчиками
    /// и кнопкой-смайликом, поле — Drawable с ассетной отрисовкой.
    /// Вся игровая логика — в GameEngine.
    /// </summary>
    internal class MainForm : Form
    {
        private readonly GameEngine _engine;
        private readonly IRecordStore _recordStore;
        private readonly EtoAssets _assets;
        private readonly UITimer _timer;

        private readonly LedDisplay _mineCounter;
        private readonly LedDisplay _timerDisplay;
        private readonly Button _smileyButton;
        private readonly BoardControl _board;

        private CellPoint? _triggerCell;
        private float _lastScale = 1f;

        public MainForm(EtoAssets assets, IRecordStore recordStore, GameEngine engine)
        {
            _assets = assets;
            _recordStore = recordStore;
            _engine = engine;

            Title = "Сапёр";
            Resizable = false;
            Maximizable = false;
            Minimizable = false;

            var iconStream = typeof(Program).Assembly.GetManifestResourceStream("Resources.icon.ico");
            if (iconStream != null)
                Icon = new Icon(iconStream);

            // Меню Eto.
            var newGame = new Command((s, e) => StartGame(_engine.Settings)) { MenuText = "Новая игра" };
            var beginner = new Command((s, e) => StartGame(DifficultyPresets.Beginner)) { MenuText = "Новичок" };
            var intermediate = new Command((s, e) => StartGame(DifficultyPresets.Intermediate)) { MenuText = "Любитель" };
            var expert = new Command((s, e) => StartGame(DifficultyPresets.Expert)) { MenuText = "Профессионал" };
            var exit = new Command((s, e) => Application.Instance.Quit()) { MenuText = "Выход" };
            var records = new Command((s, e) => Dialogs.ShowRecords(this, _recordStore)) { MenuText = "Лучшие результаты" };
            var controls = new Command((s, e) => Dialogs.ShowControlsHelp(this)) { MenuText = "Управление" };
            var about = new Command((s, e) => Dialogs.ShowAbout(this, _assets)) { MenuText = "О программе" };

            var gameMenu = new ButtonMenuItem { Text = "Игра" };
            gameMenu.Items.Add(newGame);
            gameMenu.Items.Add(new SeparatorMenuItem());
            gameMenu.Items.Add(beginner);
            gameMenu.Items.Add(intermediate);
            gameMenu.Items.Add(expert);
            gameMenu.Items.Add(new SeparatorMenuItem());
            gameMenu.Items.Add(exit);

            var helpMenu = new ButtonMenuItem { Text = "Справка" };
            helpMenu.Items.Add(records);
            helpMenu.Items.Add(new SeparatorMenuItem());
            helpMenu.Items.Add(controls);
            helpMenu.Items.Add(new SeparatorMenuItem());
            helpMenu.Items.Add(about);

            Menu = new MenuBar { Items = { gameMenu, helpMenu } };

            // TopPanel: LED слева, смайлик в центре, LED справа.
            // Отступ снизу от поля убран: Content — StackLayout без лишних строк.
            _mineCounter = new LedDisplay(_assets, () => Scale);
            _timerDisplay = new LedDisplay(_assets, () => Scale);

            _smileyButton = new Button
            {
                Text = "",
                Image = _assets.Get("smiley", 28, Scale),
                Size = new Size(32, 32)
            };
            _smileyButton.Click += (s, e) => StartGame(_engine.Settings);

            var smileyHost = new StackLayout
            {
                Orientation = Orientation.Horizontal,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Items = { _smileyButton }
            };

            var topPanel = new StackLayout
            {
                Orientation = Orientation.Horizontal,
                VerticalContentAlignment = VerticalAlignment.Center,
                Items =
                {
                    _mineCounter,
                    new StackLayoutItem { Expand = true }, // растяжка — LED прижат к левому краю
                    new StackLayoutItem(smileyHost, HorizontalAlignment.Center),
                    new StackLayoutItem { Expand = true }, // растяжка — LED прижат к правому краю
                    _timerDisplay
                }
            };

            _board = new BoardControl(_engine, this);
            _board.Input += input => OnBoardInput(input);
            _board.SmileyOhChanged += oh =>
            {
                if (!oh)
                    ResetSmiley();
                else if (_engine.State is GameState.InProgress or GameState.NotStarted)
                    SetSmiley("smiley_oh");
            };

            // Стек без растяжения по вертикали — нет пустого отступа снизу от поля.
            Content = new StackLayout { Orientation = Orientation.Vertical, HorizontalContentAlignment = HorizontalAlignment.Stretch, Items = { topPanel, _board } };

            _engine.CellChanged += (s, e) => _board.Invalidate();
            _engine.CellsRevealed += (s, e) => _board.Invalidate();
            _engine.GameStateChanged += OnGameStateChanged;
            _engine.BoardGenerated += (s, e) => _board.Invalidate();

            _timer = new UITimer { Interval = 0.1 };
            _timer.Elapsed += OnTimerTick;
            _timer.Start();

            // Известная особенность WinForms-платформы: иконка в таскбаре может
            // появиться только после клика по окну. Переустанавливаем иконку
            // после показа окна — таскбар обновляется сразу.
            Shown += (s, e) =>
            {
                using var stream = typeof(Program).Assembly.GetManifestResourceStream("Resources.icon.ico");
                if (stream != null)
                    Icon = new Icon(stream);
            };
        }

        public EtoAssets Assets => _assets;

        /// <summary>Системный масштаб (DPI/96).</summary>
        public float Scale => Screen is { Scale: > 0 } screen ? screen.Scale : 1f;

        private void OnTimerTick(object? sender, EventArgs e)
        {
            UpdateTimer();
            _board.Invalidate();

            // Смена DPI (перенос на другой монитор) — на лету: окно пересобирается.
            if (Math.Abs(Scale - _lastScale) > 0.001f)
                StartGame(_engine.Settings);
        }

        public void StartGame(GameSettings settings)
        {
            _triggerCell = null;
            _engine.StartNewGame(settings);

            _lastScale = Scale;
            // Логические пиксели: поле 24×24 на клетку, шапка 40 (LED 32 + отступы 8).
            int cellSize = _assets.CellSize(Scale);
            int boardW = _engine.Width * cellSize;
            int boardH = _engine.Height * cellSize;

            _board.Size = new Size(boardW, boardH);
            ClientSize = new Size(boardW, boardH + 40);

            _mineCounter.Size = new Size(72, 32);
            _timerDisplay.Size = new Size(72, 32);
            _smileyButton.Image = _assets.Get("smiley", 28, Scale);

            SetSmiley("smiley");
            UpdateMineCounter();
            UpdateTimer();
            _board.Invalidate();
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
                    {
                        string? name = Dialogs.ShowNamePrompt(this);
                        if (name != null)
                        {
                            _engine.PlayerName = name;
                            if (_recordStore is JsonRecordStore jsonStore)
                                jsonStore.RenameRecord(_engine.Difficulty, _engine.Elapsed.TotalSeconds, name);
                        }
                    }
                    Dialogs.ShowRecords(this, _recordStore);
                }
            }
            else if (e.NewState == GameState.Lost)
            {
                SetSmiley("smiley_lose");
                _triggerCell = e.TriggerCell?.Position;
            }

            UpdateMineCounter();
            UpdateTimer();
            _board.Invalidate();
        }

        internal CellPoint? TriggerCell => _triggerCell;

        internal void SetSmiley(string name) => _smileyButton.Image = _assets.Get(name, 28, Scale);

        internal void ResetSmiley() => SetSmiley(_engine.State switch
        {
            GameState.Won => "smiley_win",
            GameState.Lost => "smiley_lose",
            _ => "smiley"
        });

        internal void UpdateMineCounter()
        {
            int remaining = _engine.RemainingMines;
            _mineCounter.SetText(remaining >= 0
                ? Math.Clamp(remaining, 0, 999).ToString().PadLeft(3, '0')
                : "-" + Math.Min(Math.Abs(remaining), 99).ToString().PadLeft(2, '0'));
        }

        internal void UpdateTimer()
        {
            int seconds = Math.Min((int)_engine.Elapsed.TotalSeconds, 999);
            _timerDisplay.SetText(seconds.ToString().PadLeft(3, '0'));
        }

        /// <summary>Ввод с поля: действия по отпусканию кнопки мыши; долгое нажатие обрабатывает BoardControl.</summary>
        private void OnBoardInput(BoardInput input)
        {
            switch (input)
            {
                case BoardLeftClick click:
                    if (_engine.GetCell(click.Point).State == CellState.Opened)
                        _engine.Chord(click.Point); // аккорд по открытой цифре
                    else
                        _engine.OpenCell(click.Point);
                    break;
                case BoardRightClick click:
                    _engine.CycleMark(click.Point);
                    break;
                case BoardCtrlLeftClick click:
                    _engine.CycleMark(click.Point);
                    break;
            }

            _board.Invalidate();
            UpdateMineCounter();
        }
    }

    /// <summary>Действие ввода на поле (по отпусканию кнопки мыши).</summary>
    internal abstract record BoardInput(CellPoint Point);

    internal sealed record BoardLeftClick(CellPoint Point) : BoardInput(Point);

    internal sealed record BoardRightClick(CellPoint Point) : BoardInput(Point);

    internal sealed record BoardCtrlLeftClick(CellPoint Point) : BoardInput(Point);
}
