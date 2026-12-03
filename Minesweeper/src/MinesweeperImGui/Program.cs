using System.Numerics;
using ImGuiNET;
using MinesweeperCore.Abstractions;
using MinesweeperCore.Domain;
using MinesweeperCore.Engine;
using MinesweeperCore.Events;
using MinesweeperCore.Infrastructure;
using Silk.NET.Core;
using Silk.NET.Input;
using Silk.NET.Maths;
using Silk.NET.OpenGL;
using Silk.NET.Windowing;
using StbImageSharp;

public class Program
{
    private readonly IWindow _window;
    private GL _gl = null!;
    private ImGuiController _controller = null!;
    private TextureCache _textures = null!;
    private IInputContext _input = null!;

    // Фиксированный размер окна: при попытке растянуть возвращаем обратно.
    private Vector2D<int> _desiredSize;

    // Состояние кнопок мыши (трекается через события MouseDown/MouseUp).
    private bool _mouseLeftDown, _mouseRightDown, _mouseMiddleDown;

    private GameEngine _engine = null!;
    private IRecordStore _recordStore = null!;

    private bool _frameBegun;

    // Игровое состояние UI
    private string _smiley = "smiley";
    private CellPoint? _triggerCell;
    private int _lastMines;
    private int _lastSeconds;

    // Диалоги (immediate-mode: попапы поверх главного окна)
    private enum Dialog
    {
        None,
        Records,
        Controls,
        About,
        NamePrompt
    }

    private Dialog _dialog = Dialog.None;
    private int _recordsTab;
    private string _nameBuffer = "Игрок";
    private bool _isNewRecord;

    // Ввод по полю: клик засчитывается по отпусканию (MouseUp-семантика).
    private bool _leftWasDown;
    private bool _rightWasDown;
    private bool _boardHoveredLastFrame;
    private CellPoint? _longPressCell;
    private long _longPressStartMs;
    private bool _suppressNextClick;
    private System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();

    private const string ControlsHelpText =
        "ЛКМ — открыть клетку; повторный ЛКМ по открытой цифре — аккорд (открыть соседей).\n" +
        "ПКМ — метка: флаг → вопрос → пусто.\n" +
        "Ctrl+ЛКМ или долгое нажатие — то же, что ПКМ.";

    private int CellSize = 24;
    private int LedW = 24;
    private int LedH = 32;

    public Program()
    {
        var options = WindowOptions.Default with
        {
            Size = new Vector2D<int>(800, 600),
            Title = "Сапёр"
        };

        _window = Window.Create(options);

        _window.Load += OnLoad;
        _window.Update += OnUpdate;
        _window.Render += OnRender;
        _window.Resize += OnResize;
        _window.Closing += () => _controller.Dispose();
    }

    public static void Main()
    {
        new Program().Run();
    }

    private void Run()
    {
        _window.Run();
    }

    private void OnLoad()
    {
        _gl = _window.CreateOpenGL();
        _controller = new ImGuiController(_gl, _window);
        _textures = new TextureCache(_controller);

        IInputContext input = _window.CreateInput();
        _input = input;
        for (int i = 0; i < input.Keyboards.Count; i++)
        {
            input.Keyboards[i].KeyDown += KeyDown;
        }
        foreach (var mouse in input.Mice)
        {
            mouse.MouseDown += (_, btn) =>
            {
                if (btn == MouseButton.Left) _mouseLeftDown = true;
                else if (btn == MouseButton.Right) _mouseRightDown = true;
                else if (btn == MouseButton.Middle) _mouseMiddleDown = true;
            };
            mouse.MouseUp += (_, btn) =>
            {
                if (btn == MouseButton.Left) _mouseLeftDown = false;
                else if (btn == MouseButton.Right) _mouseRightDown = false;
                else if (btn == MouseButton.Middle) _mouseMiddleDown = false;
            };
        }

        SetWindowIcon();

        _recordStore = new JsonRecordStore();
        _engine = new GameEngine(new SystemRandomProvider(), _recordStore);
        _engine.CellChanged += (s, e) => _lastMines = _engine.RemainingMines;
        _engine.BoardGenerated += (s, e) => _lastMines = _engine.RemainingMines;
        _engine.GameStateChanged += OnGameStateChanged;

        StartGame(DifficultyPresets.Beginner);
    }

    private void SetWindowIcon()
    {
        ImageResult image = ImageResult.FromMemory(
            Assets.GetPng("bomb"), ColorComponents.RedGreenBlueAlpha);

        var rawImage = new RawImage(image.Width, image.Height, new Memory<byte>(image.Data));
        _window.SetWindowIcon(ref rawImage);
    }

    private void StartGame(GameSettings settings)
    {
        _triggerCell = null;
        _dialog = Dialog.None;
        _suppressNextClick = false;
        _longPressCell = null;

        _engine.StartNewGame(settings);
        _smiley = "smiley";
        _lastMines = _engine.RemainingMines;
        _lastSeconds = 0;

        ApplyWindowSize();
    }

    private void ApplyWindowSize()
    {
        // Меню (~19) + TopPanel (48) + поле + рамка ImGui (~8)
        int w = _engine.Width * CellSize + 16;
        int h = _engine.Height * CellSize + 48 + 19 + 16;
        _desiredSize = new Vector2D<int>(w, h);
        _window.Size = _desiredSize;
    }

    /// <summary>Окно фиксированного размера: при ресайзе возвращаем заданный.</summary>
    private void OnResize(Vector2D<int> size)
    {
        if (_desiredSize != default && (size.X != _desiredSize.X || size.Y != _desiredSize.Y))
            _window.Size = _desiredSize;
    }

    private void OnGameStateChanged(object? sender, GameStateChangedEventArgs e)
    {
        switch (e.NewState)
        {
            case GameState.Won:
                _smiley = "smiley_win";
                if (_engine.Difficulty != DifficultyLevel.Custom)
                {
                    _isNewRecord = _engine.Records.Any(r => Math.Abs(r.TimeSeconds - _engine.Elapsed.TotalSeconds) < 0.1);
                    if (_isNewRecord)
                    {
                        _nameBuffer = "Игрок";
                        _dialog = Dialog.NamePrompt;
                    }
                    else
                    {
                        _dialog = Dialog.Records;
                        _recordsTab = 0;
                    }
                }
                break;
            case GameState.Lost:
                _smiley = "smiley_lose";
                _triggerCell = e.TriggerCell?.Position;
                break;
        }
        _lastMines = _engine.RemainingMines;
        _lastSeconds = Math.Min((int)_engine.Elapsed.TotalSeconds, 999);
    }

    private void KeyDown(IKeyboard keyboard, Key key, int keyCode)
    {
        // Esc закрывает текущий диалог, меню ImGui закрывает сам.
        if (key == Key.Escape && _dialog != Dialog.None)
        {
            _dialog = _dialog == Dialog.NamePrompt ? Dialog.Records : Dialog.None;
        }

        // Символьный ввод для InputText: маппинг клавиш в символы (латиница/цифры).
        var io = ImGui.GetIO();
        if (_dialog == Dialog.NamePrompt)
        {
            if (key >= Key.A && key <= Key.Z)
            {
                char c = (char)('a' + (key - Key.A));
                if (keyboard.IsKeyPressed(Key.ShiftLeft) || keyboard.IsKeyPressed(Key.ShiftRight))
                    c = char.ToUpper(c);
                io.AddInputCharacter(c);
            }
            else if (key >= Key.Number0 && key <= Key.Number9)
            {
                io.AddInputCharacter((char)('0' + (key - Key.Number0)));
            }
            else if (key == Key.Space)
            {
                io.AddInputCharacter(' ');
            }
        }
    }


    private void OnUpdate(double deltaTime)
    {
        _lastSeconds = Math.Min((int)_engine.Elapsed.TotalSeconds, 999);
    }

    private void OnRender(double deltaTime)
    {
        _gl.ClearColor(0.94f, 0.94f, 0.94f, 1f);
        _gl.Clear((uint)GLEnum.ColorBufferBit);

        if (!_frameBegun)
        {
            UpdateMouseState();
            _controller.Update((float)deltaTime);
            _frameBegun = true;
        }

        DrawUi();

        _controller.Render();
        _frameBegun = false;
    }

    /// <summary>
    /// Прокидывает состояние мыши в ImGui-контроллер. Координаты мыши — в точках окна,
    /// io.DisplaySize — в пикселях фреймбуфера, поэтому приводим к масштабу фреймбуфера.
    /// </summary>
    private void UpdateMouseState()
    {
        if (_input.Mice.Count == 0) return;
        var m = _input.Mice[0];
        var fb = _window.FramebufferSize;
        var sz = _window.Size;
        float sx = sz.X == 0 ? 1f : (float)fb.X / sz.X;
        float sy = sz.Y == 0 ? 1f : (float)fb.Y / sz.Y;
        ImGuiController.MouseState = ((float)m.Position.X * sx, (float)m.Position.Y * sy,
            _mouseLeftDown, _mouseRightDown, _mouseMiddleDown);
    }

    private void DrawUi()
    {
        var io = ImGui.GetIO();

        DrawMenuBar();

        ImGui.SetNextWindowPos(Vector2.Zero);
        ImGui.SetNextWindowSize(io.DisplaySize);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 0);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(8, 4));
        if (ImGui.Begin("##main", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoBringToFrontOnFocus))
        {
            DrawTopPanel();
            DrawBoard();
        }
        ImGui.End();
        ImGui.PopStyleVar(2);

        if (_dialog != Dialog.None)
            DrawDialog();
    }

    private void DrawMenuBar()
    {
        if (!ImGui.BeginMainMenuBar()) return;

        if (ImGui.BeginMenu("Игра"))
        {
            if (ImGui.MenuItem("Новая игра")) StartGame(_engine.Settings);
            ImGui.Separator();
            if (ImGui.MenuItem("Новичок")) StartGame(DifficultyPresets.Beginner);
            if (ImGui.MenuItem("Любитель")) StartGame(DifficultyPresets.Intermediate);
            if (ImGui.MenuItem("Профессионал")) StartGame(DifficultyPresets.Expert);
            ImGui.Separator();
            if (ImGui.MenuItem("Выход")) _window.Close();
            ImGui.EndMenu();
        }

        if (ImGui.BeginMenu("Справка"))
        {
            if (ImGui.MenuItem("Лучшие результаты")) { _dialog = Dialog.Records; _recordsTab = 0; }
            ImGui.Separator();
            if (ImGui.MenuItem("Управление")) _dialog = Dialog.Controls;
            ImGui.Separator();
            if (ImGui.MenuItem("О программе")) _dialog = Dialog.About;
            ImGui.EndMenu();
        }

        ImGui.EndMainMenuBar();
    }

    private void DrawTopPanel()
    {
        var avail = ImGui.GetContentRegionAvail();
        float panelH = 48;
        var cursor = ImGui.GetCursorScreenPos();

        // Фон панели
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(cursor, cursor + new Vector2(avail.X, panelH), ImGui.ColorConvertFloat4ToU32(new Vector4(0.94f, 0.94f, 0.94f, 1f)));

        // Счётчик мин (слева)
        DrawLed(_lastMines, cursor + new Vector2(10, 8), true);

        // Таймер (справа)
        DrawLed(_lastSeconds, cursor + new Vector2(avail.X - 10 - 3 * LedW, 8), false);

        // Смайлик (в центре) — кнопка-картинка
        var smileySize = new Vector2(28, 28);
        var smileyPos = cursor + new Vector2(avail.X / 2 - smileySize.X / 2, 8);
        ImGui.SetCursorScreenPos(smileyPos - new Vector2(2, 2));
        if (ImGui.ImageButton("smiley", _textures.Get(_smiley, 28, 28), smileySize))
            StartGame(_engine.Settings);

        ImGui.Dummy(new Vector2(avail.X, panelH));
    }

    private void DrawLed(int value, Vector2 pos, bool allowMinus)
    {
        var dl = ImGui.GetWindowDrawList();

        if (allowMinus && value < 0)
        {
            dl.AddImage(_textures.Get("minus", LedW, LedH), pos, pos + new Vector2(LedW, LedH));
            var s = Math.Min(Math.Abs(value), 99).ToString("D2");
            for (int i = 0; i < 2; i++)
                dl.AddImage(_textures.Get($"timer_{s[i]}", LedW, LedH), pos + new Vector2(LedW + i * LedW, 0), pos + new Vector2(LedW + (i + 1) * LedW, LedH));
        }
        else
        {
            var s = Math.Clamp(value, 0, 999).ToString("D3");
            for (int i = 0; i < 3; i++)
                dl.AddImage(_textures.Get($"timer_{s[i]}", LedW, LedH), pos + new Vector2(i * LedW, 0), pos + new Vector2((i + 1) * LedW, LedH));
        }
    }

    private void DrawBoard()
    {
        var avail = ImGui.GetContentRegionAvail();
        var boardW = _engine.Width * CellSize;
        var boardH = _engine.Height * CellSize;

        ImGui.SetCursorPosX(Math.Max(0, (avail.X - boardW) / 2));
        var boardPos = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();

        bool hovered = ImGui.IsWindowHovered();
        var mouse = ImGui.GetMousePos();
        bool insideBoard = mouse.X >= boardPos.X && mouse.X < boardPos.X + boardW
                        && mouse.Y >= boardPos.Y && mouse.Y < boardPos.Y + boardH;

        // Отрисовка клеток
        for (int y = 0; y < _engine.Height; y++)
        for (int x = 0; x < _engine.Width; x++)
        {
            DrawCellAt(dl, _engine.GetCell(new CellPoint(x, y)), boardPos + new Vector2(x * CellSize, y * CellSize));
        }

        // Победа: на все закрытые/флаг/вопрос — флаг (§17.1)
        if (_engine.State == GameState.Won)
        {
            for (int y = 0; y < _engine.Height; y++)
            for (int x = 0; x < _engine.Width; x++)
            {
                var info = _engine.GetCell(new CellPoint(x, y));
                if (info.State is CellState.Closed or CellState.Flagged or CellState.Question)
                    dl.AddImage(_textures.Get("cell_flag", CellSize, CellSize),
                        boardPos + new Vector2(x * CellSize, y * CellSize),
                        boardPos + new Vector2((x + 1) * CellSize, (y + 1) * CellSize));
            }
        }

        // --- Ввод по полю: клик по отпусканию ---
        bool leftDown = ImGui.IsMouseDown(ImGuiMouseButton.Left);
        bool rightDown = ImGui.IsMouseDown(ImGuiMouseButton.Right);

        // Долгое нажатие (~0,5 с) — метка, как по ПКМ.
        if (leftDown && insideBoard && _longPressCell is CellPoint lpCell
            && _clock.ElapsedMilliseconds - _longPressStartMs >= 500
            && (_engine.State == GameState.InProgress || _engine.State == GameState.NotStarted))
        {
            _longPressCell = null;
            _suppressNextClick = true;
            ResetSmiley();
            _engine.CycleMark(lpCell);
            _lastMines = _engine.RemainingMines;
        }

        // Смайлик «о» при зажатой ЛКМ над полем (и не Won/Lost)
        if (leftDown && insideBoard
            && (_engine.State == GameState.InProgress || _engine.State == GameState.NotStarted)
            && _dialog == Dialog.None)
        {
            var p = ToCellPoint(mouse - boardPos);
            if (p.HasValue && _engine.GetCell(p.Value).State != CellState.Opened)
                _smiley = "smiley_oh";
        }
        if (!leftDown || !insideBoard)
        {
            if (_engine.State is GameState.InProgress or GameState.NotStarted)
                _smiley = "smiley";
        }

        if (!leftDown && _leftWasDown)
        {
            // Отпускание ЛКМ
            ResetSmiley();
            if (!_suppressNextClick && insideBoard && _dialog == Dialog.None)
            {
                var point = ToCellPoint(mouse - boardPos);
                if (point.HasValue)
                {
                    if (ImGui.GetIO().KeyCtrl)
                    {
                        _engine.CycleMark(point.Value);
                    }
                    else if (_engine.GetCell(point.Value).State == CellState.Opened)
                    {
                        _engine.Chord(point.Value);
                    }
                    else
                    {
                        _engine.OpenCell(point.Value);
                    }
                    _lastMines = _engine.RemainingMines;
                }
            }
            _suppressNextClick = false;
            _longPressCell = null;
        }

        if (!rightDown && _rightWasDown)
        {
            if (insideBoard && _dialog == Dialog.None && !_suppressNextClick)
            {
                var point = ToCellPoint(mouse - boardPos);
                if (point.HasValue)
                {
                    _engine.CycleMark(point.Value);
                    _lastMines = _engine.RemainingMines;
                }
            }
            _suppressNextClick = false;
        }

        // Начало зажатия ЛКМ по полю — запоминаем клетку для long-press
        if (leftDown && !_leftWasDown && insideBoard)
        {
            _longPressCell = ToCellPoint(mouse - boardPos);
            _longPressStartMs = _clock.ElapsedMilliseconds;
        }

        _leftWasDown = leftDown;
        _rightWasDown = rightDown;
        _boardHoveredLastFrame = hovered;

        // Резервируем место под поле
        ImGui.Dummy(new Vector2(boardW, boardH));
    }

    private void DrawCellAt(ImDrawListPtr dl, CellInfo info, Vector2 pos)
    {
        var size = new Vector2(CellSize, CellSize);
        switch (info.State)
        {
            case CellState.Closed:
                dl.AddImage(_textures.Get("cell_closed", CellSize, CellSize), pos, pos + size);
                break;
            case CellState.Flagged:
                dl.AddImage(_textures.Get("cell_closed", CellSize, CellSize), pos, pos + size);
                dl.AddImage(_textures.Get("cell_flag", CellSize, CellSize), pos, pos + size);
                break;
            case CellState.Question:
                dl.AddImage(_textures.Get("cell_closed", CellSize, CellSize), pos, pos + size);
                dl.AddImage(_textures.Get("cell_question", CellSize, CellSize), pos, pos + size);
                break;
            case CellState.WrongFlag:
                dl.AddImage(_textures.Get("cell_wrong_flag", CellSize, CellSize), pos, pos + size);
                break;
            case CellState.Opened:
                if (info.Position == _triggerCell)
                {
                    dl.AddImage(_textures.Get("cell_exploded", CellSize, CellSize), pos, pos + size);
                }
                else
                {
                    dl.AddImage(_textures.Get("cell_empty", CellSize, CellSize), pos, pos + size);
                    if (info.Content == CellContent.Number && info.AdjacentMines >= 1 && info.AdjacentMines <= 8)
                        dl.AddImage(_textures.Get($"digit_{info.AdjacentMines}", CellSize, CellSize), pos, pos + size);
                    else if (info.Content == CellContent.Mine)
                        dl.AddImage(_textures.Get("bomb", CellSize, CellSize), pos, pos + size);
                }
                break;
        }
    }

    private CellPoint? ToCellPoint(Vector2 local)
    {
        int x = (int)(local.X / CellSize);
        int y = (int)(local.Y / CellSize);
        if (x < 0 || y < 0 || x >= _engine.Width || y >= _engine.Height) return null;
        return new CellPoint(x, y);
    }

    private void ResetSmiley()
    {
        _smiley = _engine.State switch
        {
            GameState.Won => "smiley_win",
            GameState.Lost => "smiley_lose",
            _ => "smiley"
        };
    }

    // --- Диалоги: модальные попапы ImGui поверх главного окна ---

    private void DrawDialog()
    {
        Vector2 size = _dialog switch
        {
            Dialog.Records => new Vector2(360, 280),
            Dialog.Controls => new Vector2(430, 190),
            Dialog.About => new Vector2(380, 240),
            Dialog.NamePrompt => new Vector2(300, 150),
            _ => new Vector2(300, 200)
        };

        ImGui.OpenPopup("dialog");
        ImGui.SetNextWindowPos(ImGui.GetIO().DisplaySize / 2, ImGuiCond.Appearing, new Vector2(0.5f, 0.5f));
        ImGui.SetNextWindowSize(size);
        var flags = ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoMove;

        switch (_dialog)
        {
            case Dialog.Records:
                if (ImGui.BeginPopupModal("Лучшие результаты", ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoCollapse))
                {
                    DrawRecordsContent();
                    ImGui.EndPopup();
                }
                break;
            case Dialog.Controls:
                if (ImGui.BeginPopupModal("Управление", flags))
                {
                    ImGui.TextWrapped(ControlsHelpText);
                    ImGui.Spacing();
                    if (ImGui.Button("OK", new Vector2(80, 0)) || ImGui.IsKeyPressed(ImGuiKey.Escape))
                    {
                        ImGui.CloseCurrentPopup();
                        _dialog = Dialog.None;
                    }
                    ImGui.EndPopup();
                }
                break;
            case Dialog.About:
                if (ImGui.BeginPopupModal("О программе", flags))
                {
                    ImGui.Image(_textures.Get("bomb", 64, 64), new Vector2(64, 64));
                    ImGui.SameLine();
                    ImGui.BeginGroup();
                    ImGui.Text("Сапёр");
                    ImGui.Text("Классическая игра «Сапёр».");
                    ImGui.Text("Автор: miptleha.");
                    ImGui.EndGroup();
                    ImGui.Spacing();
                    ImGui.TextLinkOpenURL("Скачать последнюю версию с GitHub", "https://github.com/miptleha/cs-minesweeper");
                    ImGui.Spacing();
                    if (ImGui.Button("OK", new Vector2(80, 0)) || ImGui.IsKeyPressed(ImGuiKey.Escape))
                    {
                        ImGui.CloseCurrentPopup();
                        _dialog = Dialog.None;
                    }
                    ImGui.EndPopup();
                }
                break;
            case Dialog.NamePrompt:
                if (ImGui.BeginPopupModal("Новый рекорд!", flags))
                {
                    ImGui.Text("Введите ваше имя:");
                    ImGui.SetNextItemWidth(-1);
                    ImGui.SetKeyboardFocusHere();
                    ImGui.InputText("##name", ref _nameBuffer, 30);
                    ImGui.Spacing();
                    if (ImGui.Button("OK", new Vector2(80, 0)) || ImGui.IsKeyPressed(ImGuiKey.Enter))
                    {
                        SubmitName();
                        ImGui.CloseCurrentPopup();
                    }
                    ImGui.SameLine();
                    if (ImGui.Button("Отмена", new Vector2(80, 0)))
                    {
                        _dialog = Dialog.Records;
                        _recordsTab = 0;
                        ImGui.CloseCurrentPopup();
                    }
                    ImGui.EndPopup();
                }
                break;
        }
    }

    private void DrawRecordsContent()
    {
        string[] levelNames = { "Новичок", "Любитель", "Профессионал" };
        if (ImGui.BeginTabBar("levels"))
        {
            for (int i = 0; i < 3; i++)
            {
                if (ImGui.BeginTabItem(levelNames[i]))
                {
                    _recordsTab = i;
                    var records = _recordStore.LoadRecords((DifficultyLevel)i).ToList();
                    if (ImGui.BeginTable("records", 3, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg))
                    {
                        ImGui.TableSetupColumn("#", ImGuiTableColumnFlags.WidthFixed, 40);
                        ImGui.TableSetupColumn("Имя", ImGuiTableColumnFlags.WidthFixed, 160);
                        ImGui.TableSetupColumn("Время", ImGuiTableColumnFlags.WidthFixed, 90);
                        ImGui.TableHeadersRow();

                        for (int r = 0; r < records.Count; r++)
                        {
                            ImGui.TableNextRow();
                            ImGui.TableNextColumn(); ImGui.Text((r + 1).ToString());
                            ImGui.TableNextColumn(); ImGui.Text(string.IsNullOrWhiteSpace(records[r].PlayerName) ? "Аноним" : records[r].PlayerName);
                            ImGui.TableNextColumn(); ImGui.Text($"{records[r].TimeSeconds:F1} сек");
                        }
                        ImGui.EndTable();
                    }
                    ImGui.EndTabItem();
                }
            }
            ImGui.EndTabBar();
        }

        ImGui.Spacing();
        if (ImGui.Button("OK", new Vector2(80, 0)) || ImGui.IsKeyPressed(ImGuiKey.Escape))
        {
            ImGui.CloseCurrentPopup();
            _dialog = Dialog.None;
        }
    }

    private void SubmitName()
    {
        string finalName = string.IsNullOrWhiteSpace(_nameBuffer) ? "Аноним" : _nameBuffer;
        _engine.PlayerName = finalName;
        if (_recordStore is JsonRecordStore json)
            json.RenameRecord(_engine.Difficulty, _engine.Elapsed.TotalSeconds, finalName);

        _dialog = Dialog.Records;
        _recordsTab = 0;
    }
}
