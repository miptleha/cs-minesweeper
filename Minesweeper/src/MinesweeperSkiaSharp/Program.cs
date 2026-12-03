// «Сапёр» на SkiaSharp: окно и ввод — Silk.NET, рендер — SkiaSharp (GRContext/GL).
// GUI-компонентов в SkiaSharp нет (это графический движок, а не UI-фреймворк),
// поэтому меню, панель и диалоги рисуются Skia по спецификации (§ «Окна и роли»:
// во фреймворках без модальных окон допустимо рисовать окно поверх главного).
using System.Diagnostics;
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
using SkiaSharp;

public class Program
{
    private readonly IWindow _window;
    private GL _gl = null!;
    private GRContext _grContext = null!;
    private GRBackendRenderTarget _renderTarget = null!;
    private SKSurface _surface = null!;
    private SKCanvas _canvas = null!;

    private GameEngine _engine = null!;
    private JsonRecordStore _recordStore = null!;
    private TextureCache _textures = null!;
    private Overlay _overlay = null!;

    // Игровое состояние UI.
    private string _smiley = "smiley";
    private CellPoint? _triggerCell;
    private int _lastMines;
    private int _lastSeconds;

    // Активный оверлей-диалог.
    private OverlayKind _dialog = OverlayKind.None;

    // Ввод: клики засчитываются по отпусканию (MouseUp-семантика).
    private CellPoint? _longPressCell;
    private long _longPressStartMs;
    private bool _suppressNextClick;
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    // Открытое подменю (-1 — закрыто; 0 — «Игра»; 1 — «Справка»).
    private int _openMenu = -1;
    private SKRect[] _menuHeaderBounds = Array.Empty<SKRect>();
    private SKRect[] _menuItemBounds = Array.Empty<SKRect>();
    private string[] _menuItems = Array.Empty<string>();

    // Базовые размеры (96 DPI): Silk.NET/SkiaSharp не дают события смены DPI —
    // масштаб фиксируется при запуске (допустимо по спецификации для game-loop фреймворков).
    private const int CellSize = 24;
    private const int LedW = 24;
    private const int LedH = 32;
    private const int MenuH = 22;
    private const int TopPanelH = 48;

    private static readonly SKFont MenuFont = new(SKTypeface.FromFamilyName(null), 13);
    private static readonly SKPaint MenuText = new() { Color = SKColors.Black };

    // Качественный ресемплинг для DrawBitmap (nearest запрещён).
    private static readonly SKSamplingOptions Sampling = new(new SKCubicResampler(1f / 3f, 1f / 3f));

    private SKPoint _mousePos;
    private IKeyboard? _keyboard;

    public Program()
    {
        var options = WindowOptions.Default with
        {
            Size = new Vector2D<int>(800, 600),
            Title = "Сапёр",
            // Окно не растягивается: размер подстраивается под поле программно.
            WindowBorder = WindowBorder.Fixed,
        };

        _window = Window.Create(options);

        _window.Load += OnLoad;
        _window.Update += OnUpdate;
        _window.Render += OnRender;
        _window.Closing += OnClosing;
        _window.Resize += _ => CreateSurface();
    }

    public static void Main() => new Program().Run();

    private void Run() => _window.Run();

    private void OnLoad()
    {
        _gl = _window.CreateOpenGL();

        // SkiaSharp поверх OpenGL: интерфейс GL из текущего контекста Silk.NET.
        // Адреса GL-функций берём из контекста GL (INativeContext).
        var glInterface = GRGlInterface.Create(
            name => _gl.Context.GetProcAddress(name));
        _grContext = GRContext.CreateGl(glInterface);

        CreateSurface();

        IInputContext input = _window.CreateInput();
        for (int i = 0; i < input.Mice.Count; i++)
        {
            input.Mice[i].MouseDown += OnMouseDown;
            input.Mice[i].MouseUp += OnMouseUp;
            input.Mice[i].MouseMove += (_, mouse) => _mousePos = new SKPoint(mouse.X, mouse.Y);
        }
        for (int i = 0; i < input.Keyboards.Count; i++)
        {
            input.Keyboards[i].KeyDown += KeyDown;
            // Символьный ввод для поля имени (NamePrompt); клавиатура — для Ctrl.
            if (i == 0)
            {
                input.Keyboards[i].KeyChar += (_, c) => OnKeyChar(c);
                _keyboard = input.Keyboards[i];
            }
        }

        SetWindowIcon();

        _recordStore = new JsonRecordStore();
        _engine = new GameEngine(new SystemRandomProvider(), _recordStore);
        _engine.CellChanged += (s, e) => _lastMines = _engine.RemainingMines;
        _engine.BoardGenerated += (s, e) => _lastMines = _engine.RemainingMines;
        _engine.GameStateChanged += OnGameStateChanged;

        _textures = new TextureCache();
        _overlay = new Overlay(_recordStore);

        StartGame(DifficultyPresets.Beginner);
    }

    /// <summary>Пересоздаёт render target + surface под текущий размер окна.</summary>
    private void CreateSurface()
    {
        _canvas = null!;
        _surface?.Dispose();
        _renderTarget?.Dispose();

        int w = Math.Max(1, _window.FramebufferSize.X);
        int h = Math.Max(1, _window.FramebufferSize.Y);

        _gl.Viewport(0, 0, (uint)w, (uint)h);

        var fbInfo = new GRGlFramebufferInfo(0);
        _renderTarget = new GRBackendRenderTarget(w, h, 0, 8, fbInfo);
        _surface = SKSurface.Create(_grContext, _renderTarget, GRSurfaceOrigin.BottomLeft, SKColorType.Rgba8888);
        _canvas = _surface.Canvas;
    }

    private void SetWindowIcon()
    {
        using SKBitmap source = Assets.GetPng("bomb");
        using SKBitmap rgba = source.Copy(SKColorType.Rgba8888);
        var rawImage = new RawImage(rgba.Width, rgba.Height, new Memory<byte>(rgba.Bytes));
        _window.SetWindowIcon(ref rawImage);
    }

    private void StartGame(GameSettings settings)
    {
        _triggerCell = null;
        _dialog = OverlayKind.None;
        _openMenu = -1;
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
        int w = _engine.Width * CellSize;
        int h = _engine.Height * CellSize + TopPanelH + MenuH;
        _window.Size = new Vector2D<int>(w, h);
        CreateSurface();
    }

    private void OnGameStateChanged(object? sender, GameStateChangedEventArgs e)
    {
        switch (e.NewState)
        {
            case GameState.Won:
                _smiley = "smiley_win";
                if (_engine.Difficulty != DifficultyLevel.Custom)
                {
                    // Ядро уже сохранило рекорд, если время попало в топ-5.
                    bool isNewRecord = _engine.Records.Any(r =>
                        Math.Abs(r.TimeSeconds - _engine.Elapsed.TotalSeconds) < 0.1);
                    if (isNewRecord)
                    {
                        _overlay.NameBuffer = "Игрок";
                        _dialog = OverlayKind.NamePrompt;
                    }
                    else
                    {
                        OpenRecords();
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
        // Esc: закрыть оверлей (NamePrompt ведёт на Records, как в эталоне).
        if (key == Key.Escape && _dialog != OverlayKind.None)
        {
            if (_dialog == OverlayKind.NamePrompt)
                OpenRecords();
            else
                _dialog = OverlayKind.None;
        }

        // Backspace в поле имени.
        if (_dialog == OverlayKind.NamePrompt && key == Key.Backspace && _overlay.NameBuffer.Length > 0)
            _overlay.NameBuffer = _overlay.NameBuffer[..^1];

        // Enter в NamePrompt = OK.
        if (_dialog == OverlayKind.NamePrompt && key == Key.Enter)
            SubmitName();
    }

    private void OnKeyChar(char c)
    {
        if (_dialog == OverlayKind.NamePrompt && !char.IsControl(c) && _overlay.NameBuffer.Length < 30)
            _overlay.NameBuffer += c;
    }

    // --- Ввод мышью: клик по отпусканию ---

    private void OnMouseDown(IMouse mouse, MouseButton button)
    {
        if (button != MouseButton.Left)
            return;

        // Пока открыт оверлей — поле не трогаем.
        if (_dialog != OverlayKind.None)
            return;

        // Открытие подменю — по нажатию (как в нативных меню).
        if (_openMenu == -1)
        {
            for (int i = 0; i < _menuHeaderBounds.Length; i++)
                if (_menuHeaderBounds[i].Contains(_mousePos))
                    _openMenu = i;
            if (_openMenu != -1)
                return;
        }

        var p = BoardPoint(_mousePos);
        if (p.HasValue && _openMenu == -1)
        {
            _longPressCell = p;
            _longPressStartMs = _clock.ElapsedMilliseconds;

            // Смайлик «о» при зажатии ЛКМ в любой точке поля (не Won/Lost).
            if (_engine.State is GameState.InProgress or GameState.NotStarted)
                _smiley = "smiley_oh";
        }
    }

    private void OnMouseUp(IMouse mouse, MouseButton button)
    {
        if (button == MouseButton.Left)
        {
            bool wasSuppress = _suppressNextClick;
            _suppressNextClick = false;

            // Смайлик «о» сбрасывается при отпускании ЛКМ.
            ResetSmiley();

            // Сначала UI: открытое меню или оверлей поглощают клик.
            if (HandleLeftUpUi(wasSuppress))
            {
                _longPressCell = null;
                return;
            }

            var p = BoardPoint(_mousePos);
            if (p.HasValue)
            {
                // Долгое нажатие сработало — метка уже поставлена, клик подавлен.
                if (!wasSuppress)
                {
                    bool ctrl = _keyboard is not null
                        && (_keyboard.IsKeyPressed(Key.ControlLeft) || _keyboard.IsKeyPressed(Key.ControlRight));
                    if (ctrl)
                    {
                        // Ctrl+ЛКМ = метка (как ПКМ). Ядро игнорирует открытые клетки.
                        _engine.CycleMark(p.Value);
                    }
                    else if (_engine.GetCell(p.Value).State == CellState.Opened)
                    {
                        // ЛКМ по открытой цифре — аккорд.
                        _engine.Chord(p.Value);
                    }
                    else
                    {
                        _engine.OpenCell(p.Value);
                    }
                    _lastMines = _engine.RemainingMines;
                }
            }
            _longPressCell = null;
        }
        else if (button == MouseButton.Right)
        {
            if (_dialog != OverlayKind.None || _openMenu != -1)
                return;

            var p = BoardPoint(_mousePos);
            if (p.HasValue)
            {
                // ПКМ — метка: флаг → вопрос → пусто.
                _engine.CycleMark(p.Value);
                _lastMines = _engine.RemainingMines;
            }
        }
    }

    /// <summary>Отпускание ЛКМ в элементах UI (меню, оверлей). true — событие поглощено.</summary>
    private bool HandleLeftUpUi(bool wasSuppress)
    {
        // Открытое меню: клик по пункту — выполнить; мимо — закрыть.
        if (_openMenu != -1)
        {
            int item = -1;
            for (int i = 0; i < _menuItemBounds.Length; i++)
                if (_menuItemBounds[i].Contains(_mousePos))
                    item = i;

            if (item >= 0)
                InvokeMenuItem(_menuItems[item]);

            _openMenu = -1;
            return true;
        }

        if (_dialog == OverlayKind.None)
            return false;

        // Кнопки оверлея.
        if (_overlay.OkButton.Contains(_mousePos))
        {
            if (_dialog == OverlayKind.NamePrompt)
                SubmitName();
            else
                _dialog = OverlayKind.None;
            return true;
        }
        if (_overlay.CancelButton.Contains(_mousePos))
        {
            if (_dialog == OverlayKind.NamePrompt)
                OpenRecords();
            else
                _dialog = OverlayKind.None;
            return true;
        }
        // Вкладки Records.
        for (int i = 0; i < _overlay.TabBounds.Length; i++)
            if (_overlay.TabBounds[i].Contains(_mousePos))
            {
                _overlay.RecordsTab = i;
                return true;
            }
        // Ссылка GitHub в About.
        if (_dialog == OverlayKind.About && _overlay.IsLink(_mousePos))
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "https://github.com/miptleha/cs-minesweeper",
                UseShellExecute = true,
            });
            return true;
        }
        // Клик по телу оверлея — поглощаем.
        return true;
    }

    private void InvokeMenuItem(string item)
    {
        switch (item)
        {
            case "Новая игра": StartGame(_engine.Settings); break;
            case "Новичок": StartGame(DifficultyPresets.Beginner); break;
            case "Любитель": StartGame(DifficultyPresets.Intermediate); break;
            case "Профессионал": StartGame(DifficultyPresets.Expert); break;
            case "Выход": _window.Close(); break;
            case "Лучшие результаты": OpenRecords(); break;
            case "Управление": _dialog = OverlayKind.Controls; break;
            case "О программе": _dialog = OverlayKind.About; break;
        }
    }

    private void OpenRecords()
    {
        _overlay.RecordsTab = 0;
        _dialog = OverlayKind.Records;
    }

    private void SubmitName()
    {
        string finalName = string.IsNullOrWhiteSpace(_overlay.NameBuffer) ? "Аноним" : _overlay.NameBuffer;
        _engine.PlayerName = finalName;
        _recordStore.RenameRecord(_engine.Difficulty, _engine.Elapsed.TotalSeconds, finalName);
        OpenRecords();
    }

    /// <summary>Переводит координаты мыши в клетку поля.</summary>
    private CellPoint? BoardPoint(SKPoint mouse)
    {
        var board = BoardBounds;
        int x = (int)((mouse.X - board.Left) / CellSize);
        int y = (int)((mouse.Y - board.Top) / CellSize);
        if (x < 0 || y < 0 || x >= _engine.Width || y >= _engine.Height)
            return null;
        return new CellPoint(x, y);
    }

    private SKRect BoardBounds => new(
        (_window.Size.X - _engine.Width * CellSize) / 2f,
        MenuH + TopPanelH,
        (_window.Size.X + _engine.Width * CellSize) / 2f,
        MenuH + TopPanelH + _engine.Height * CellSize);

    private void OnUpdate(double deltaTime)
    {
        _lastSeconds = Math.Min((int)_engine.Elapsed.TotalSeconds, 999);

        // Долгое нажатие (~0,5 с) — метка, как по ПКМ.
        if (_dialog == OverlayKind.None && _openMenu == -1
            && _longPressCell is CellPoint lpCell
            && _clock.ElapsedMilliseconds - _longPressStartMs >= 500
            && _engine.State is GameState.InProgress or GameState.NotStarted)
        {
            _longPressCell = null;
            _suppressNextClick = true;
            ResetSmiley();
            _engine.CycleMark(lpCell);
            _lastMines = _engine.RemainingMines;
        }
    }

    private void ResetSmiley()
    {
        _smiley = _engine.State switch
        {
            GameState.Won => "smiley_win",
            GameState.Lost => "smiley_lose",
            _ => "smiley",
        };
    }

    private void OnRender(double deltaTime)
    {
        // Skia очищает и рисует прямо в GL framebuffer.
        _canvas.Clear(new SKColor(240, 240, 240));

        DrawMenu();
        DrawTopPanel();
        DrawBoard();

        if (_dialog != OverlayKind.None)
            _overlay.Draw(_canvas, _dialog, _window.Size.X, _window.Size.Y);

        _grContext.Flush();
        _surface.Flush();
    }

    private void OnClosing()
    {
        _canvas?.Dispose();
        _surface?.Dispose();
        _renderTarget?.Dispose();
        _grContext?.Dispose();
        _textures?.Dispose();
    }

    // --- Отрисовка ---

    private void DrawMenu()
    {
        string[] headers = { "Игра", "Справка" };
        _menuHeaderBounds = new SKRect[headers.Length];

        _canvas.DrawRect(0, 0, _window.Size.X, MenuH, new SKPaint { Color = new SKColor(240, 240, 240) });

        float x = 6;
        for (int i = 0; i < headers.Length; i++)
        {
            var w = MenuFont.MeasureText(headers[i]) + 20;
            var rect = new SKRect(x, 2, x + w, MenuH - 2);
            _menuHeaderBounds[i] = rect;
            if (_openMenu == i)
                _canvas.DrawRect(rect, new SKPaint { Color = new SKColor(210, 228, 255) });
            _canvas.DrawText(headers[i], rect.Left + 10, MenuH / 2f + 5, SKTextAlign.Left, MenuFont, MenuText);
            x += w;
        }

        if (_openMenu != -1)
            DrawMenuDropdown(_openMenu);
    }

    private void DrawMenuDropdown(int index)
    {
        _menuItems = index == 0
            ? new[] { "Новая игра", "-", "Новичок", "Любитель", "Профессионал", "-", "Выход" }
            : new[] { "Лучшие результаты", "-", "Управление", "-", "О программе" };

        const float itemH = 24;
        var x = _menuHeaderBounds[index].Left;
        var y = MenuH;
        const float w = 190;
        _menuItemBounds = new SKRect[_menuItems.Length];

        _canvas.DrawRect(x, y, x + w, y + _menuItems.Length * itemH, new SKPaint { Color = SKColors.White });
        _canvas.DrawRect(x, y, x + w, y + _menuItems.Length * itemH,
            new SKPaint { Color = SKColors.Gray, Style = SKPaintStyle.Stroke, StrokeWidth = 1 });

        for (int i = 0; i < _menuItems.Length; i++)
        {
            var rect = new SKRect(x, y + i * itemH, x + w, y + (i + 1) * itemH);
            _menuItemBounds[i] = rect;

            if (_menuItems[i] == "-")
            {
                // Разделитель.
                _canvas.DrawLine(x + 2, rect.MidY, x + w - 2, rect.MidY,
                    new SKPaint { Color = SKColors.LightGray, StrokeWidth = 1 });
            }
            else
            {
                if (rect.Contains(_mousePos))
                    _canvas.DrawRect(rect, new SKPaint { Color = new SKColor(210, 228, 255) });
                _canvas.DrawText(_menuItems[i], rect.Left + 12, rect.Top + 17, SKTextAlign.Left, MenuFont, MenuText);
            }
        }
    }

    private void DrawTopPanel()
    {
        int w = _window.Size.X;
        _canvas.DrawRect(0, MenuH, w, MenuH + TopPanelH, new SKPaint { Color = new SKColor(240, 240, 240) });

        // Счётчик мин (слева) и таймер (справа) — LED из timer_N/minus.
        DrawLed(_lastMines, 10, MenuH + 8, allowMinus: true);
        DrawLed(_lastSeconds, w - 10 - 3 * LedW, MenuH + 8, allowMinus: false);

        // Смайлик (центр) — кнопка новой игры (клик обрабатывается в OnMouseUp).
        var smileyRect = new SKRect(w / 2f - 16, MenuH + 8, w / 2f + 16, MenuH + 8 + 32);
        _smileyRect = smileyRect;
        _canvas.DrawBitmap(_textures.Get(_smiley, 32), smileyRect.Left, smileyRect.Top, Sampling);
    }

    private SKRect _smileyRect;

    private void DrawLed(int value, float x, float y, bool allowMinus)
    {
        if (allowMinus && value < 0)
        {
            _canvas.DrawBitmap(_textures.Get("minus", LedW), x, y, Sampling);
            var s = Math.Min(Math.Abs(value), 99).ToString("D2");
            for (int i = 0; i < 2; i++)
                _canvas.DrawBitmap(_textures.Get($"timer_{s[i]}", LedW), x + LedW + i * LedW, y, Sampling);
        }
        else
        {
            var s = Math.Clamp(value, 0, 999).ToString("D3");
            for (int i = 0; i < 3; i++)
                _canvas.DrawBitmap(_textures.Get($"timer_{s[i]}", LedW), x + i * LedW, y, Sampling);
        }
    }

    private void DrawBoard()
    {
        var board = BoardBounds;

        for (int y = 0; y < _engine.Height; y++)
            for (int x = 0; x < _engine.Width; x++)
            {
                var info = _engine.GetCell(new CellPoint(x, y));
                var px = board.Left + x * CellSize;
                var py = board.Top + y * CellSize;
                DrawCell(info, px, py);
            }

        // Победа: на все Closed/Flagged/Question дорисовываем флаг (§17.1).
        if (_engine.State == GameState.Won)
        {
            for (int y = 0; y < _engine.Height; y++)
                for (int x = 0; x < _engine.Width; x++)
                {
                    var info = _engine.GetCell(new CellPoint(x, y));
                    if (info.State is CellState.Closed or CellState.Flagged or CellState.Question)
                        _canvas.DrawBitmap(_textures.Get("cell_flag", CellSize),
                            board.Left + x * CellSize, board.Top + y * CellSize, Sampling);
                }
        }
    }

    private void DrawCell(CellInfo info, float px, float py)
    {
        switch (info.State)
        {
            case CellState.Closed:
                _canvas.DrawBitmap(_textures.Get("cell_closed", CellSize), px, py, Sampling);
                break;
            case CellState.Flagged:
                _canvas.DrawBitmap(_textures.Get("cell_closed", CellSize), px, py, Sampling);
                _canvas.DrawBitmap(_textures.Get("cell_flag", CellSize), px, py, Sampling);
                break;
            case CellState.Question:
                _canvas.DrawBitmap(_textures.Get("cell_closed", CellSize), px, py, Sampling);
                _canvas.DrawBitmap(_textures.Get("cell_question", CellSize), px, py, Sampling);
                break;
            case CellState.WrongFlag:
                _canvas.DrawBitmap(_textures.Get("cell_wrong_flag", CellSize), px, py, Sampling);
                break;
            case CellState.Opened:
                if (info.Position == _triggerCell)
                {
                    _canvas.DrawBitmap(_textures.Get("cell_exploded", CellSize), px, py, Sampling);
                }
                else
                {
                    _canvas.DrawBitmap(_textures.Get("cell_empty", CellSize), px, py, Sampling);
                    if (info.Content == CellContent.Number && info.AdjacentMines is >= 1 and <= 8)
                        _canvas.DrawBitmap(_textures.Get($"digit_{info.AdjacentMines}", CellSize), px, py, Sampling);
                    else if (info.Content == CellContent.Mine)
                        _canvas.DrawBitmap(_textures.Get("bomb", CellSize), px, py, Sampling);
                }
                break;
        }
    }
}
