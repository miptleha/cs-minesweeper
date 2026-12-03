// Главное окно «Сапёра» на чистом Win32 через TerraFX.Interop.Windows.
// TerraFX — это типизированные биндинги, а не UI-фреймворк: «компоненты пакета» —
// системные Win32-контролы. Меню — Win32-меню (CreateMenu/AppendMenuW), поле,
// LED-экраны и смайлик — отрисовка в WM_PAINT через SetDIBitsToDevice
// с бикубическим ресемплингом 64→24 (кэш). Диалоги — в Dialogs.cs.
using System.Runtime.InteropServices;
using MinesweeperCore.Abstractions;
using MinesweeperCore.Domain;
using MinesweeperCore.Engine;
using MinesweeperCore.Events;
using MinesweeperCore.Infrastructure;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;

internal static unsafe class GameWindow
{
    // Идентификаторы пунктов меню (WM_COMMAND, LOWORD(wParam)).
    private const int IdNewGame = 1001;
    private const int IdBeginner = 1002;
    private const int IdIntermediate = 1003;
    private const int IdExpert = 1004;
    private const int IdExit = 1005;
    private const int IdRecords = 2001;
    private const int IdControls = 2002;
    private const int IdAbout = 2003;

    // Таймеры: 1 — часы (обновление LED-таймера), 2 — долгое нажатие (метка).
    private const uint TimerClock = 1;
    private const uint TimerLongPress = 2;

    private const string ClassName = "MinesweeperTerraFxWindow";

    private static HWND _hwnd;
    private static HINSTANCE _hInstance;

    private static GameEngine _engine = null!;
    private static JsonRecordStore _recordStore = null!;

    private static CellPoint? _triggerCell;
    private static CellPoint? _longPressCell;
    private static bool _isLeftDown;
    private static bool _suppressNextMouseUp;
    private static string _smiley = "smiley";

    // Кэш ресемплинга: (имя, ширина, высота) → BGRA-пиксели.
    private static readonly Dictionary<(string Name, int W, int H), byte[]> _imageCache = new();
    private static readonly Dictionary<string, PngImage> _originals = new();

    // Системный масштаб фиксируется при запуске: событие смены DPI у чистого
    // цикла сообщений нет (допустимо по спецификации для низкоуровневых фреймворков).
    private static readonly float _scale;
    private static readonly int _cellSize;
    private static readonly int _topHeight;
    private static readonly int _digitW;
    private static readonly int _digitH;
    private static readonly int _smileyPos;

    private const string ControlsHelpText =
        "ЛКМ — открыть клетку; повторный ЛКМ по открытой цифре — аккорд (открыть соседей)." + "\n" +
        "ПКМ — метка: флаг → вопрос → пусто." + "\n" +
        "Ctrl+ЛКМ или долгое нажатие (~0,5 с) — то же, что ПКМ.";

    static GameWindow()
    {
        uint dpi = GetDpiForSystem();
        if (dpi == 0) dpi = 96;
        _scale = dpi / 96f;
        _cellSize = (int)Math.Round(24 * _scale);
        _topHeight = (int)Math.Round(48 * _scale);
        _digitW = (int)Math.Round(24 * _scale);
        _digitH = (int)Math.Round(32 * _scale);
        _smileyPos = (int)Math.Round(8 * _scale);
    }

    /// <summary>Создаёт окно, запускает игру и возвращает HWND.</summary>
    public static HWND Create(HINSTANCE hInstance)
    {
        _hInstance = hInstance;

        _recordStore = new JsonRecordStore();
        _engine = new GameEngine(new SystemRandomProvider(), _recordStore);
        _engine.CellChanged += (_, _) => Invalidate();
        _engine.CellsRevealed += (_, _) => Invalidate();
        _engine.BoardGenerated += (_, _) => Invalidate();
        _engine.GameStateChanged += OnGameStateChanged;

        _ = Win32.RegisterClass(ClassName, &WndProc, hInstance);

        // Фиксированное окно: без max/min и рамки-ресайза, только закрытие.
        uint style = (uint)WS.WS_OVERLAPPEDWINDOW
            & ~(uint)(WS.WS_THICKFRAME | WS.WS_MAXIMIZEBOX | WS.WS_MINIMIZEBOX);

        // Окно сразу создаётся по размеру поля «Новичок» (клиентская область =
        // TopPanel + Board); StartGame ниже подтвердит размеры после генерации поля.
        RECT rect = default;
        _ = SetRect(&rect, 0, 0, 9 * _cellSize, _topHeight + 9 * _cellSize);
        _ = AdjustWindowRect(&rect, style, BOOL.TRUE); // место под меню

        fixed (char* pClass = ClassName)
        fixed (char* pTitle = "Сапёр")
        {
            _hwnd = CreateWindowExW(
                0,
                pClass,
                pTitle,
                style,
                CW_USEDEFAULT, CW_USEDEFAULT,
                rect.right - rect.left, rect.bottom - rect.top,
                HWND.NULL, HMENU.NULL, hInstance, null);
        }

        BuildMenu();
        SetWindowIcon(_hwnd);

        // Таймер часов: раз в 100 мс перерисовка (LED-таймер обновится в WM_PAINT).
        _ = SetTimer(_hwnd, TimerClock, 100, null);

        StartGame(DifficultyPresets.Beginner);
        return _hwnd;
    }

    private static void BuildMenu()
    {
        HMENU bar = CreateMenu();

        HMENU game = CreatePopupMenu();
        Append(game, IdNewGame, "Новая игра");
        AppendSeparator(game);
        Append(game, IdBeginner, "Новичок");
        Append(game, IdIntermediate, "Любитель");
        Append(game, IdExpert, "Профессионал");
        AppendSeparator(game);
        Append(game, IdExit, "Выход");

        HMENU help = CreatePopupMenu();
        Append(help, IdRecords, "Лучшие результаты");
        AppendSeparator(help);
        Append(help, IdControls, "Управление");
        AppendSeparator(help);
        Append(help, IdAbout, "О программе");

        fixed (char* pGame = "Игра")
        fixed (char* pHelp = "Справка")
        {
            _ = AppendMenuW(bar, (uint)MF.MF_POPUP, new UIntPtr((nuint)game.Value), pGame);
            _ = AppendMenuW(bar, (uint)MF.MF_POPUP, new UIntPtr((nuint)help.Value), pHelp);
        }

        _ = SetMenu(_hwnd, bar);
    }

    private static void Append(HMENU menu, int id, string text)
    {
        fixed (char* pText = text)
            _ = AppendMenuW(menu, (uint)MF.MF_STRING, (UIntPtr)(nuint)id, pText);
    }

    private static void AppendSeparator(HMENU menu) =>
        _ = AppendMenuW(menu, (uint)MF.MF_SEPARATOR, UIntPtr.Zero, null);

    private static void Invalidate() =>
        _ = InvalidateRect(_hwnd, null, BOOL.FALSE);

    // --- Геометрия ---

    private static int BoardWidth => _engine.Width * _cellSize;
    private static int BoardHeight => _engine.Height * _cellSize;

    private static (int X, int Y, int W, int H) SmileyRect => (
        BoardWidth / 2 - (int)Math.Round(16 * _scale),
        _topHeight / 2 - (int)Math.Round(16 * _scale),
        (int)Math.Round(32 * _scale),
        (int)Math.Round(32 * _scale));

    private static CellPoint? ToCellPoint(int x, int y)
    {
        int cy = (y - _topHeight) / _cellSize;
        int cx = x / _cellSize;
        if (cx < 0 || cx >= _engine.Width || cy < 0 || cy >= _engine.Height)
            return null;
        return new CellPoint(cx, cy);
    }

    private static void StartGame(GameSettings settings)
    {
        _triggerCell = null;
        StopLongPress();
        _engine.StartNewGame(settings);

        // Окно подстраивается под поле: клиентская область = поле + TopPanel.
        uint style = (uint)WS.WS_OVERLAPPEDWINDOW
            & ~(uint)(WS.WS_THICKFRAME | WS.WS_MAXIMIZEBOX | WS.WS_MINIMIZEBOX);

        RECT rect = default;
        _ = SetRect(&rect, 0, 0, BoardWidth, _topHeight + BoardHeight);
        _ = AdjustWindowRect(&rect, style, BOOL.TRUE);

        RECT windowRect = default;
        _ = GetWindowRect(_hwnd, &windowRect);
        _ = MoveWindow(_hwnd, windowRect.left, windowRect.top,
            rect.right - rect.left, rect.bottom - rect.top, BOOL.TRUE);

        _smiley = "smiley";
        Invalidate();
    }

    // --- Обработчик сообщений ---

    [UnmanagedCallersOnly]
    private static LRESULT WndProc(HWND hWnd, uint message, WPARAM wParam, LPARAM lParam)
    {
        // Исключение, вылетевшее через [UnmanagedCallersOnly], гарантированно роняет
        // процесс (в том числе из WM_TIMER/WM_PAINT): «падает через время» — это
        // необработанная ошибка в обработчике сообщений. Гасим и логируем её.
        try
        {
            return HandleMessage(hWnd, message, wParam, lParam);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Ошибка в WndProc ({message}): {ex}");
            return DefWindowProcW(hWnd, message, wParam, lParam);
        }
    }

    private static LRESULT HandleMessage(HWND hWnd, uint message, WPARAM wParam, LPARAM lParam)
    {
        switch (message)
        {
            case (uint)WM.WM_DESTROY:
                KillTimer(hWnd, TimerClock);
                KillTimer(hWnd, TimerLongPress);
                PostQuitMessage(0);
                return 0;

            case (uint)WM.WM_KEYDOWN:
                // Esc закрывает приложение.
                if (wParam.Value == (nuint)VK.VK_ESCAPE)
                    _ = DestroyWindow(hWnd);
                return 0;

            case (uint)WM.WM_COMMAND:
                OnCommand(Win32.LowWord(wParam));
                return 0;

            case (uint)WM.WM_TIMER:
                OnTimer((uint)wParam.Value);
                return 0;

            case (uint)WM.WM_LBUTTONDOWN:
                OnLeftDown(Lo(lParam), Hi(lParam));
                return 0;

            case (uint)WM.WM_LBUTTONUP:
                OnLeftUp(Lo(lParam), Hi(lParam));
                return 0;

            case (uint)WM.WM_RBUTTONUP:
                OnRightUp(Lo(lParam), Hi(lParam));
                return 0;

            case (uint)WM.WM_MOUSEMOVE:
                // Уход курсора с поля: сброс смайлика «о» при зажатой ЛКМ.
                if (_isLeftDown && _engine.State is GameState.InProgress or GameState.NotStarted)
                {
                    var cell = ToCellPoint(Lo(lParam), Hi(lParam));
                    if (cell is null)
                    {
                        _smiley = "smiley";
                        Invalidate();
                    }
                }
                return 0;

            case (uint)WM.WM_PAINT:
                OnPaint(hWnd);
                return 0;

            default:
                return DefWindowProcW(hWnd, message, wParam, lParam);
        }
    }

    private static int Lo(LPARAM lParam) => (int)(lParam.Value & 0xFFFF);
    private static int Hi(LPARAM lParam) => (int)((lParam.Value >> 16) & 0xFFFF);

    private static void OnCommand(int id)
    {
        switch (id)
        {
            case IdNewGame: StartGame(_engine.Settings); break;
            case IdBeginner: StartGame(DifficultyPresets.Beginner); break;
            case IdIntermediate: StartGame(DifficultyPresets.Intermediate); break;
            case IdExpert: StartGame(DifficultyPresets.Expert); break;
            case IdExit: DestroyWindow(_hwnd); break;
            case IdRecords: RecordsWindow.Show(_hwnd, _recordStore); break;
            case IdControls: ShowControlsHelp(); break;
            case IdAbout: AboutWindow.Show(_hwnd); break;
        }
    }

    private static void ShowControlsHelp()
    {
        fixed (char* pText = ControlsHelpText)
        fixed (char* pTitle = "Управление")
        {
            _ = MessageBoxW(_hwnd, pText, pTitle, (uint)MB.MB_OK | (uint)MB.MB_ICONINFORMATION);
        }
    }

    private static void OnTimer(uint id)
    {
        if (id == TimerClock)
        {
            Invalidate(); // обновит LED-таймер в WM_PAINT
        }
        else if (id == TimerLongPress)
        {
            // Долгое нажатие (~0,5 с) — метка, как по ПКМ.
            KillTimer(_hwnd, TimerLongPress);
            if (!_isLeftDown || _longPressCell is not CellPoint cell)
                return;
            if (_engine.State is GameState.Won or GameState.Lost)
                return;

            _suppressNextMouseUp = true;
            ResetSmiley();
            _engine.CycleMark(cell);
        }
    }

    // --- Ввод: действия по отпусканию кнопки мыши ---

    private static void OnLeftDown(int x, int y)
    {
        _isLeftDown = true;
        _suppressNextMouseUp = false;

        var cell = ToCellPoint(x, y);
        if (cell is null)
            return;

        _longPressCell = cell;
        _ = SetTimer(_hwnd, TimerLongPress, 500, null);

        // Смайлик «о» — при зажатии ЛКМ в любой точке поля (не Won/Lost).
        if (_engine.State is GameState.InProgress or GameState.NotStarted)
        {
            _smiley = "smiley_oh";
            Invalidate();
        }
    }

    private static void OnLeftUp(int x, int y)
    {
        KillTimer(_hwnd, TimerLongPress);
        _isLeftDown = false;

        // Долгое нажатие уже поставило метку — подавляем открытие.
        if (_suppressNextMouseUp)
        {
            _suppressNextMouseUp = false;
            ResetSmiley();
            Invalidate();
            return;
        }

        ResetSmiley();

        // Клик по смайлику — новая игра.
        var (sx, sy, sw, sh) = SmileyRect;
        if (x >= sx && x < sx + sw && y >= sy && y < sy + sh)
        {
            StartGame(_engine.Settings);
            return;
        }

        var cell = ToCellPoint(x, y);
        if (cell is null)
            return;

        if (Win32.IsKeyPressed((int)VK.VK_CONTROL))
        {
            // Ctrl+ЛКМ = метка (как ПКМ). Ядро игнорирует открытые клетки.
            _engine.CycleMark(cell.Value);
        }
        else if (_engine.GetCell(cell.Value).State == CellState.Opened)
        {
            // ЛКМ по открытой цифре — аккорд.
            _engine.Chord(cell.Value);
        }
        else
        {
            _engine.OpenCell(cell.Value);
        }
    }

    private static void OnRightUp(int x, int y)
    {
        // ПКМ — метка: флаг → вопрос → пусто.
        var cell = ToCellPoint(x, y);
        if (cell is null)
            return;
        _engine.CycleMark(cell.Value);
    }

    private static void StopLongPress()
    {
        KillTimer(_hwnd, TimerLongPress);
        _longPressCell = null;
    }

    private static void ResetSmiley() =>
        _smiley = _engine.State switch
        {
            GameState.Won => "smiley_win",
            GameState.Lost => "smiley_lose",
            _ => "smiley",
        };

    private static void OnGameStateChanged(object? sender, GameStateChangedEventArgs e)
    {
        if (e.NewState == GameState.Won)
        {
            ResetSmiley();
            if (_engine.Difficulty != DifficultyLevel.Custom)
            {
                // Ядро уже сохранило рекорд, если время попало в топ-5.
                bool isNewRecord = _engine.Records.Any(r =>
                    Math.Abs(r.TimeSeconds - _engine.Elapsed.TotalSeconds) < 0.1);

                if (isNewRecord)
                {
                    string? name = NamePromptWindow.Show(_hwnd);
                    if (name is not null)
                    {
                        _engine.PlayerName = name;
                        _recordStore.RenameRecord(
                            _engine.Difficulty, _engine.Elapsed.TotalSeconds, name);
                    }
                }
                RecordsWindow.Show(_hwnd, _recordStore);
            }
        }
        else if (e.NewState == GameState.Lost)
        {
            _smiley = "smiley_lose";
            _triggerCell = e.TriggerCell?.Position;
        }

        Invalidate();
    }

    // --- Отрисовка ---

    private static void OnPaint(HWND hWnd)
    {
        PAINTSTRUCT ps;
        HDC hdc = BeginPaint(hWnd, &ps);

        // Фон клиентской области — цвет окна по умолчанию (brBackground класса).
        RECT client = default;
        _ = GetClientRect(hWnd, &client);

        // LED-счётчик мин.
        int remaining = _engine.RemainingMines;
        string counter = remaining >= 0
            ? Math.Clamp(remaining, 0, 999).ToString().PadLeft(3, '0')
            : "-" + Math.Min(Math.Abs(remaining), 99).ToString().PadLeft(2, '0');
        DrawLed(hdc, (int)Math.Round(10 * _scale), counter);

        // LED-таймер.
        int seconds = Math.Min((int)_engine.Elapsed.TotalSeconds, 999);
        DrawLed(hdc, client.right - 3 * _digitW - (int)Math.Round(10 * _scale),
            seconds.ToString().PadLeft(3, '0'));

        // Смайлик.
        var (sx, sy, sw, sh) = SmileyRect;
        int smileySize = (int)Math.Round(28 * _scale);
        Win32.Blit(hdc, sx + (sw - smileySize) / 2, sy + (sh - smileySize) / 2,
            smileySize, smileySize, GetImage(_smiley, smileySize, smileySize));

        // Поле.
        for (int x = 0; x < _engine.Width; x++)
            for (int y = 0; y < _engine.Height; y++)
            {
                var info = _engine.GetCell(new CellPoint(x, y));
                DrawCell(hdc, x * _cellSize, _topHeight + y * _cellSize, info);
            }

        _ = EndPaint(hWnd, &ps);
    }

    private static void DrawLed(HDC hdc, int x, string text)
    {
        for (int i = 0; i < text.Length && i < 3; i++)
        {
            string name = text[i] == '-' ? "minus" : $"timer_{text[i]}";
            Win32.Blit(hdc, x + i * _digitW, _smileyPos, _digitW, _digitH,
                GetImage(name, _digitW, _digitH));
        }
    }

    private static void DrawCell(HDC hdc, int x, int y, CellInfo info)
    {
        void Draw(string name) =>
            Win32.Blit(hdc, x, y, _cellSize, _cellSize, GetImage(name, _cellSize, _cellSize));

        switch (info.State)
        {
            case CellState.Closed:
                Draw("cell_closed");
                break;
            case CellState.Flagged:
                Draw("cell_closed");
                Draw("cell_flag");
                break;
            case CellState.Question:
                Draw("cell_closed");
                Draw("cell_question");
                break;
            case CellState.WrongFlag:
                Draw("cell_wrong_flag");
                break;
            case CellState.Opened:
                if (info.Position == _triggerCell)
                {
                    Draw("cell_exploded");
                }
                else
                {
                    Draw("cell_empty");
                    if (info.Content == CellContent.Number && info.AdjacentMines is >= 1 and <= 8)
                        Draw($"digit_{info.AdjacentMines}");
                    else if (info.Content == CellContent.Mine)
                        Draw("bomb");
                }
                break;
        }

        // При Won ядро клетки не меняет: на Closed/Flagged/Question дорисовываем флаг.
        if (_engine.State == GameState.Won
            && info.State is CellState.Closed or CellState.Flagged or CellState.Question)
        {
            Draw("cell_flag");
        }
    }

    /// <summary>Кэшированный ресемплинг ассета до заданного размера (бикубический, premultiplied alpha).</summary>
    private static byte[] GetImage(string name, int width, int height)
    {
        var key = (name, width, height);
        if (_imageCache.TryGetValue(key, out var cached))
            return cached;

        if (!_originals.TryGetValue(name, out var original))
        {
            original = PngImage.Decode(Assets.GetPng(name));
            _originals[name] = original;
        }

        var resized = original.Resize(width, height);
        var bgra = resized.ToBgraRows();
        _imageCache[key] = bgra;
        return bgra;
    }

    // --- Иконка окна (разбор .ico вручную: LoadImage не умеет «из памяти») ---

    private static void SetWindowIcon(HWND hwnd)
    {
        byte[] iconBytes = Assets.GetIco("icon");

        HICON hIconSmall = TryCreateIconFromIco(iconBytes, desiredSize: 16);
        HICON hIconBig = TryCreateIconFromIco(iconBytes, desiredSize: 32);

        if (hIconSmall.Value == null || hIconBig.Value == null)
        {
            // Запасной вариант: системная иконка класса окна.
            hIconSmall = LoadIconW(HINSTANCE.NULL, IDI.IDI_APPLICATION);
            hIconBig = hIconSmall;
        }

        _ = SendMessageW(hwnd, (uint)WM.WM_SETICON, new WPARAM(ICON_SMALL), new LPARAM((nint)hIconSmall.Value));
        _ = SendMessageW(hwnd, (uint)WM.WM_SETICON, new WPARAM(ICON_BIG), new LPARAM((nint)hIconBig.Value));
    }

    private static HICON TryCreateIconFromIco(byte[] iconBytes, int desiredSize)
    {
        ReadOnlySpan<byte> span = iconBytes;
        if (iconBytes.Length < 6 + 16)
            return default;

        ushort reserved = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(span);
        ushort type = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(2));
        ushort count = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(4));
        if (reserved != 0 || type != 1 || count == 0)
            return default;

        // Выбираем запись, наиболее близкую по размеру к desiredSize.
        int bestIndex = -1;
        uint bestDiff = uint.MaxValue;
        for (int i = 0; 6 + 16 * (i + 1) <= iconBytes.Length && i < count; i++)
        {
            ReadOnlySpan<byte> entry = span.Slice(6 + 16 * i, 16);
            int width = entry[0] == 0 ? 256 : entry[0];
            int height = entry[1] == 0 ? 256 : entry[1];
            uint diff = (uint)(Math.Abs(width - desiredSize) + Math.Abs(height - desiredSize));
            if (diff < bestDiff)
            {
                bestDiff = diff;
                bestIndex = i;
            }
        }
        if (bestIndex < 0)
            return default;

        ReadOnlySpan<byte> best = span.Slice(6 + 16 * bestIndex, 16);
        uint bytesInRes = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(best.Slice(8));
        uint imageOffset = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(best.Slice(12));
        if (bytesInRes == 0 || imageOffset >= (uint)iconBytes.Length
            || bytesInRes > (uint)iconBytes.Length - imageOffset)
            return default;

        fixed (byte* pData = iconBytes)
        {
            return CreateIconFromResourceEx(
                pData + imageOffset, bytesInRes, BOOL.TRUE, 0x00030000,
                desiredSize, desiredSize, (uint)LR.LR_DEFAULTCOLOR);
        }
    }
}
