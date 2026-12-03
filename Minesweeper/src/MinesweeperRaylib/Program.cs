using System.Numerics;
using MinesweeperCore.Abstractions;
using MinesweeperCore.Domain;
using MinesweeperCore.Engine;
using MinesweeperCore.Events;
using MinesweeperCore.Infrastructure;
using MinesweeperCore.Records;
using Raylib_cs;
using static Raylib_cs.Raylib;

namespace MinesweeperRaylib;

/// <summary>
/// «Сапёр» на raylib (immediate-mode). Вся игровая логика — в GameEngine,
/// здесь только отрисовка поля текстурами и ввод.
///
/// Ассеты: PNG 64×64 загружаются один раз (кэш — словарь текстур) и рисуются
/// уменьшенными через DrawTexturePro с фильтрацией Bilinear (качественный
/// ресемплинг на GPU; nearest запрещён спецификацией; CPU-ресемплинг
/// ImageResize требует unsafe, который в csproj не разрешён — см. TASK.md).
///
/// Меню и диалоги (Records/About/NamePrompt/Управление) — модальные оверлеи,
/// нарисованные средствами фреймворка: модальных окон в raylib нет,
/// это допускается docs/04-UI-SPECIFICATION.md («Окна и роли»).
///
/// DPI: масштаб фиксируется при старте (GetWindowScaleDPI) — события смены DPI
/// в raylib нет, это разрешено спецификацией для фреймворков без события.
/// </summary>
public static class Program
{
    private static readonly Dictionary<string, Texture2D> _textures = new();

    private static GameEngine _engine = null!;
    private static IRecordStore _recordStore = null!;
    private static CellPoint? _triggerCell;

    // --- Масштаб (фиксируется при старте) ---
    private static float _scale = 1f;
    private static int CellSize => (int)(24 * _scale);
    private static int LedW => (int)(24 * _scale);
    private static int LedH => (int)(32 * _scale);
    private static int SmileySize => (int)(32 * _scale);
    private static int MenuH => (int)(28 * _scale);
    private static int TitleH => (int)(32 * _scale); // собственный заголовок (кнопок мин/макс нет)
    private static int TopH => (int)(52 * _scale);
    private static int BoardX => (int)(8 * _scale);
    private static int BoardY => TitleH + MenuH + TopH;
    private static float FontSize => 18 * _scale;

    // --- Меню ---
    private static int _openMenu = -1; // -1 — закрыто; 0 — Игра, 1 — Справка

    // --- Ввод ---
    private static bool _leftDownOnBoard;
    private static CellPoint? _longPressCell;
    private static double _leftDownTime;
    private static bool _suppressNextMouseUp;

    // --- Диалоги ---
    private enum Dialog { None, Records, About, NamePrompt, Controls }
    private static Dialog _dialog = Dialog.None;
    private static int _recordsTab;               // 0/1/2
    private static List<RecordEntry> _records = new();
    private static string _nameBuffer = "Игрок";
    private static bool _nameRenameOnOk;          // после OK переименовать рекорд

    private static Font _font;

    // --- Геометрия меню (пересчёт каждый кадр) ---
    private static Rectangle MenuGameRect => new(0, TitleH, 64 * _scale, MenuH);
    private static Rectangle MenuHelpRect => new(64 * _scale, TitleH, 84 * _scale, MenuH);
    private static Rectangle BoardRect => new(BoardX, BoardY,
        _engine.Width * CellSize, _engine.Height * CellSize);
    private static Rectangle SmileyRect => new(0, 0, 0, 0); // вычисляется в DrawTopPanel

    private static Rectangle _smileyRect;

    public static void Main()
    {
        _recordStore = new JsonRecordStore();
        _engine = new GameEngine(new SystemRandomProvider(), _recordStore);
        _engine.CellChanged += (_, _) => { };
        _engine.CellsRevealed += (_, _) => { };
        _engine.GameStateChanged += OnGameStateChanged;
        _engine.StartNewGame(DifficultyPresets.Beginner);

        InitWindow(300, 300, "Сапёр");
        SetTargetFPS(60);
        SetExitKey(KeyboardKey.Null); // Esc обрабатываем сами (закрытие диалогов)
        // Кнопки минимизации/максимизации ОС убираются вместе с рамкой:
        // окно без декораций + собственный заголовок с кнопкой закрытия.
        SetWindowState(ConfigFlags.UndecoratedWindow);

        _scale = Math.Max(1f, GetWindowScaleDPI().X);

        SetWindowIcon();
        LoadFontWithCyrillic();
        LoadTextures();

        ResizeWindow();

        while (!WindowShouldClose() && !_exitRequested)
        {
            HandleInput();
            EnsureWindowForDialog();
            BeginDrawing();
            ClearBackground(Color.LightGray);
            DrawTitleBar();
            DrawMenu();
            DrawTopPanel();
            DrawBoard();
            DrawMenuDropdown(); // поверх поля
            DrawDialogs();
            EndDrawing();
        }

        foreach (var t in _textures.Values) UnloadTexture(t);
        UnloadFont(_font);
        CloseWindow();
        _engine.Dispose();
    }

    private static void SetWindowIcon()
    {
        // raylib не декодирует .ico — иконкой окна служит встроенный PNG.
        Image icon = LoadImageFromMemory(".png", Assets.GetPng("bomb"));
        if (icon.Width != 0)
        {
            Raylib.SetWindowIcon(icon);
            UnloadImage(icon);
        }
    }

    // ------------------------------------------------------------------
    // Шрифт с кириллицей
    // ------------------------------------------------------------------

    /// <summary>
    /// raylib не декодирует .ico/ttf из ресурсов проекта (добавить .ttf в csproj
    /// нельзя — пакеты заморожены), поэтому грузим системный ttf Windows.
    /// Если шрифта нет — встроенный шрифт raylib (только латиница), см. TASK.md.
    /// </summary>
    private static void LoadFontWithCyrillic()
    {
        var candidates = new[]
        {
            @"C:\Windows\Fonts\segoeui.ttf",
            @"C:\Windows\Fonts\tahoma.ttf",
            @"C:\Windows\Fonts\micross.ttf",
            @"C:\Windows\Fonts\arial.ttf"
        };
        foreach (var path in candidates)
        {
            if (!File.Exists(path)) continue;
            try
            {
                var codepoints = BuildCodepoints();
                _font = LoadFontFromMemory(".ttf", File.ReadAllBytes(path), (int)(32 * _scale), codepoints, codepoints.Length);
                if (IsFontValid(_font)) return;
            }
            catch
            {
                // Плохой файл шрифта — пробуем следующий.
            }
        }
        _font = GetFontDefault();
    }

    /// <summary>Латиница + кириллица + типографские символы интерфейса.</summary>
    private static int[] BuildCodepoints()
    {
        var list = new List<int>();
        for (int c = 32; c <= 126; c++) list.Add(c);          // латиница
        for (int c = 0x400; c <= 0x44F; c++) list.Add(c);      // А-я, Ё-ё (0x400-0x44F)
        list.AddRange(new[] { 0x401, 0x451 });                 // Ё, ё (дубликаты не страшны)
        list.AddRange(new[] { 0x2190, 0x2192 });               // стрелки ← →
        list.AddRange(new[] { 0xAB, 0xBB, 0x2014, 0x2026 });   // « » — …
        return list.ToArray();
    }

    // ------------------------------------------------------------------
    // Текстуры (кэш)
    // ------------------------------------------------------------------

    private static readonly string[] AssetNames =
    {
        "cell_closed", "cell_empty", "cell_flag", "cell_question", "cell_wrong_flag",
        "cell_exploded", "bomb", "minus",
        "digit_1", "digit_2", "digit_3", "digit_4", "digit_5", "digit_6", "digit_7", "digit_8",
        "timer_0", "timer_1", "timer_2", "timer_3", "timer_4",
        "timer_5", "timer_6", "timer_7", "timer_8", "timer_9",
        "smiley", "smiley_oh", "smiley_win", "smiley_lose"
    };

    private static void LoadTextures()
    {
        foreach (var name in AssetNames)
        {
            Image image = LoadImageFromMemory(".png", Assets.GetPng(name));
            var texture = LoadTextureFromImage(image);
            // Качественный ресемплинг при уменьшении 64→24: GPU-фильтрация
            // Bilinear (nearest запрещён спецификацией).
            SetTextureFilter(texture, TextureFilter.Bilinear);
            UnloadImage(image);
            _textures[name] = texture;
        }
    }

    /// <summary>Рисует ассет в прямоугольник dest (ресемплинг — Bilinear).</summary>
    private static void DrawAsset(string name, Rectangle dest)
    {
        var texture = _textures[name];
        DrawTexturePro(texture, new Rectangle(0, 0, texture.Width, texture.Height),
            dest, Vector2.Zero, 0f, Color.White);
    }

    // ------------------------------------------------------------------
    // Окно
    // ------------------------------------------------------------------

    // --- Заголовок (собственный, без кнопок мин/макс) ---
    private static bool _draggingTitle;
    private static Vector2 _dragOffset;

    private static Rectangle TitleCloseRect =>
        new(GetScreenWidth() - 36 * _scale, 4 * _scale, 30 * _scale, TitleH - 8 * _scale);

    private static Rectangle TitleBarRect => new(0, 0, GetScreenWidth(), TitleH);

    /// <summary>Перетаскивание окна за заголовок и кнопка закрытия.</summary>
    private static void HandleTitleBar(Vector2 mouse)
    {
        if (IsMouseButtonPressed(MouseButton.Left) && CheckCollisionPointRec(mouse, TitleCloseRect))
        {
            _exitRequested = true;
            return;
        }
        if (IsMouseButtonPressed(MouseButton.Left) && CheckCollisionPointRec(mouse, TitleBarRect))
        {
            _draggingTitle = true;
            _dragOffset = mouse;
        }
        if (_draggingTitle)
        {
            if (IsMouseButtonReleased(MouseButton.Left))
            {
                _draggingTitle = false;
            }
            else
            {
                var delta = GetMouseDelta();
                var pos = GetWindowPosition();
                SetWindowPosition((int)(pos.X + delta.X), (int)(pos.Y + delta.Y));
            }
        }
    }

    private static void DrawTitleBar()
    {
        DrawRectangle(0, 0, GetScreenWidth(), TitleH, new Color(60, 60, 60, 255));
        DrawAsset("bomb", new Rectangle(8 * _scale, (TitleH - 20 * _scale) / 2, 20 * _scale, 20 * _scale));
        DrawTextEx(_font, "Сапёр", new Vector2(36 * _scale, (TitleH - FontSize) / 2), FontSize, 1, Color.White);

        // Кнопка закрытия (единственная — без мин/макс по спецификации)
        var mouse = GetMousePosition();
        var closeColor = CheckCollisionPointRec(mouse, TitleCloseRect) ? new Color(220, 60, 60, 255) : new Color(90, 90, 90, 255);
        DrawRectangleRec(TitleCloseRect, closeColor);
        var size = MeasureTextEx(_font, "✕", FontSize, 1);
        // ✕ может отсутствовать в шрифте — рисуем крестик линиями
        if (size.X <= 1)
        {
            float cx = TitleCloseRect.X + TitleCloseRect.Width / 2, cy = TitleCloseRect.Y + TitleCloseRect.Height / 2;
            float r = 6 * _scale;
            DrawLineEx(new Vector2(cx - r, cy - r), new Vector2(cx + r, cy + r), 2f, Color.White);
            DrawLineEx(new Vector2(cx - r, cy + r), new Vector2(cx + r, cy - r), 2f, Color.White);
        }
        else
        {
            DrawTextEx(_font, "✕",
                new Vector2(TitleCloseRect.X + (TitleCloseRect.Width - size.X) / 2,
                            TitleCloseRect.Y + (TitleCloseRect.Height - size.Y) / 2),
                FontSize, 1, Color.White);
        }
        // Рамка окна (декораций нет)
        DrawRectangleLinesEx(new Rectangle(0, 0, GetScreenWidth(), GetScreenHeight()), 1f, new Color(120, 120, 120, 255));
    }

    /// <summary>
    /// Диалог больше окна поля: временно расширяем окно, при закрытии — возвращаем.
    /// </summary>
    private static bool _windowExpanded;
    private static void EnsureWindowForDialog()
    {
        if (_dialog != Dialog.None)
        {
            var (dw, dh) = _dialog switch
            {
                Dialog.Records => (470, 370),
                Dialog.About => (430, 270),
                Dialog.NamePrompt => (330, 170),
                Dialog.Controls => (450, 230),
                _ => (0, 0)
            };
            int needW = (int)(dw * _scale + 16 * _scale);
            int needH = (int)(dh * _scale + 16 * _scale + TitleH);
            if (GetScreenWidth() < needW || GetScreenHeight() < needH)
            {
                int mon = GetCurrentMonitor();
                SetWindowSize(Math.Max(GetScreenWidth(), needW), Math.Max(GetScreenHeight(), needH));
                SetWindowPosition(GetMonitorWidth(mon) / 2 - GetScreenWidth() / 2,
                                  GetMonitorHeight(mon) / 2 - GetScreenHeight() / 2);
                _windowExpanded = true;
            }
        }
        else if (_windowExpanded)
        {
            _windowExpanded = false;
            ResizeWindow(); // возврат к размеру поля
        }
    }

    private static void ResizeWindow()
    {
        int width = _engine.Width * CellSize + 2 * BoardX;
        int height = BoardY + _engine.Height * CellSize + (int)(8 * _scale);
        SetWindowSize(width, height);
        // Центрируем относительно монитора, а не окна (GetScreenWidth — размер окна).
        int mon = GetCurrentMonitor();
        SetWindowPosition(GetMonitorWidth(mon) / 2 - width / 2, GetMonitorHeight(mon) / 2 - height / 2);
    }

    // ------------------------------------------------------------------
    // События ядра
    // ------------------------------------------------------------------

    private static void OnGameStateChanged(object? sender, GameStateChangedEventArgs e)
    {
        _triggerCell = e.NewState == GameState.Lost ? e.TriggerCell?.Position : null;

        if (e.NewState == GameState.Won && _engine.Difficulty != DifficultyLevel.Custom)
        {
            bool isNewRecord = _engine.Records.Any(r => Math.Abs(r.TimeSeconds - _engine.Elapsed.TotalSeconds) < 0.1);
            if (isNewRecord)
            {
                _nameBuffer = "Игрок";
                _nameRenameOnOk = true;
                _dialog = Dialog.NamePrompt;
                return; // Records откроется после ввода имени
            }
            OpenRecords();
        }
    }

    private static void OpenRecords()
    {
        _recordsTab = 0;
        ReloadRecords();
        _dialog = Dialog.Records;
    }

    private static void ReloadRecords()
    {
        var level = _recordsTab switch
        {
            1 => DifficultyLevel.Intermediate,
            2 => DifficultyLevel.Expert,
            _ => DifficultyLevel.Beginner
        };
        _records = _recordStore.LoadRecords(level).ToList();
    }

    // ------------------------------------------------------------------
    // Ввод
    // ------------------------------------------------------------------

    private static void HandleInput()
    {
        var mouse = GetMousePosition();

        // --- Собственный заголовок: перетаскивание, кнопка закрытия ---
        if (_dialog == Dialog.None) HandleTitleBar(mouse);

        // --- Клавиатура: Esc закрывает диалог ---
        if (IsKeyPressed(KeyboardKey.Escape))
        {
            if (_dialog == Dialog.NamePrompt) CancelNamePrompt();
            else if (_dialog != Dialog.None) _dialog = Dialog.None;
        }

        // --- Ввод имени ---
        if (_dialog == Dialog.NamePrompt) HandleNameInput();

        // --- Нажатие ЛКМ ---
        if (IsMouseButtonPressed(MouseButton.Left))
        {
            if (_dialog == Dialog.None && CheckCollisionPointRec(mouse, BoardRect))
            {
                _leftDownOnBoard = true;
                _longPressCell = ToCellPoint(mouse);
                _leftDownTime = GetTime();
            }
        }

        // Долгое нажатие (~0,5 с) — метка, как по ПКМ.
        if (_leftDownOnBoard
            && _longPressCell is not null
            && !_suppressNextMouseUp
            && GetTime() - _leftDownTime > 0.5
            && (_engine.State == GameState.InProgress || _engine.State == GameState.NotStarted))
        {
            _suppressNextMouseUp = true;
            _leftDownOnBoard = false;
            _engine.CycleMark(_longPressCell.Value);
        }

        // --- Отпускание ЛКМ: клик засчитывается в момент отпускания ---
        if (IsMouseButtonReleased(MouseButton.Left))
        {
            bool wasOnBoard = _leftDownOnBoard;
            _leftDownOnBoard = false;

            // Диалоги обрабатывают свои кнопки
            if (_dialog != Dialog.None)
            {
                HandleDialogClick(mouse);
                return;
            }

            // Меню: клик по заголовку открывает, по пункту — выполняет
            if (HandleMenuClick(mouse)) return;

            // Смайлик — новая игра
            if (CheckCollisionPointRec(mouse, _smileyRect))
            {
                _engine.StartNewGame(_engine.Settings);
                return;
            }

            if (_suppressNextMouseUp)
            {
                _suppressNextMouseUp = false;
                return;
            }

            if (!wasOnBoard) return;
            var cell = ToCellPoint(mouse);
            if (cell is null) return;

            if (IsKeyDown(KeyboardKey.LeftControl) || IsKeyDown(KeyboardKey.RightControl))
            {
                _engine.CycleMark(cell.Value); // Ctrl+ЛКМ = ПКМ
            }
            else if (_engine.GetCell(cell.Value).State == CellState.Opened)
            {
                _engine.Chord(cell.Value);     // ЛКМ по открытой цифре — аккорд
            }
            else
            {
                _engine.OpenCell(cell.Value);
            }
        }

        // --- Отпускание ПКМ: метка ---
        if (IsMouseButtonReleased(MouseButton.Right) && _dialog == Dialog.None)
        {
            var cell = ToCellPoint(mouse);
            if (cell is not null)
                _engine.CycleMark(cell.Value);
        }
    }

    private static CellPoint? ToCellPoint(Vector2 mouse)
    {
        if (!CheckCollisionPointRec(mouse, BoardRect)) return null;
        int x = (int)((mouse.X - BoardX) / CellSize);
        int y = (int)((mouse.Y - BoardY) / CellSize);
        if (x < 0 || x >= _engine.Width || y < 0 || y >= _engine.Height) return null;
        return new CellPoint(x, y);
    }

    /// <summary>Клик по меню; true — событие обработано.</summary>
    private static bool HandleMenuClick(Vector2 mouse)
    {
        // Открытое меню: клик по пункту
        if (_openMenu >= 0)
        {
            var items = MenuItems(_openMenu);
            for (int i = 0; i < items.Count; i++)
            {
                if (CheckCollisionPointRec(mouse, items[i].Rect))
                {
                    items[i].Action();
                    _openMenu = -1;
                    return true;
                }
            }
        }

        // Заголовки меню
        if (CheckCollisionPointRec(mouse, MenuGameRect))
        {
            _openMenu = _openMenu == 0 ? -1 : 0;
            return true;
        }
        if (CheckCollisionPointRec(mouse, MenuHelpRect))
        {
            _openMenu = _openMenu == 1 ? -1 : 1;
            return true;
        }

        if (_openMenu >= 0)
        {
            // Клик мимо открытого меню — просто закрыть
            _openMenu = -1;
            return true;
        }
        return false;
    }

    private sealed record MenuItem(string Title, Rectangle Rect, Action Action);

    private static List<MenuItem> MenuItems(int menu)
    {
        var result = new List<MenuItem>();
        float x = menu == 0 ? 0 : 64 * _scale;
        float y = TitleH + MenuH;
        float width = 190 * _scale;
        float itemH = 24 * _scale;

        void Add(string title, Action action)
        {
            result.Add(new MenuItem(title, new Rectangle(x, y, width, itemH), action));
            y += itemH;
        }
        void Sep()
        {
            y += 6 * _scale;
        }

        if (menu == 0)
        {
            Add("Новая игра", () => _engine.StartNewGame(_engine.Settings));
            Sep();
            Add("Новичок", () => { _engine.StartNewGame(DifficultyPresets.Beginner); ResizeWindow(); });
            Add("Любитель", () => { _engine.StartNewGame(DifficultyPresets.Intermediate); ResizeWindow(); });
            Add("Профессионал", () => { _engine.StartNewGame(DifficultyPresets.Expert); ResizeWindow(); });
            Sep();
            Add("Выход", CloseWindowRequest);
        }
        else
        {
            Add("Лучшие результаты", OpenRecords);
            Sep();
            Add("Управление", () => _dialog = Dialog.Controls);
            Sep();
            Add("О программе", () => _dialog = Dialog.About);
        }
        return result;
    }

    private static void CloseWindowRequest()
    {
        // raylib не даёт программного закрытия изнутри цикла, кроме флага.
        // WindowShouldClose проверяет кнопку закрытия ОС; для «Выход» используем
        // SetExitKey+Esc? Проще: просим закрытия через спец-флаг.
        _exitRequested = true;
    }

    private static bool _exitRequested;

    // ------------------------------------------------------------------
    // Диалоги: клики
    // ------------------------------------------------------------------

    private static void HandleDialogClick(Vector2 mouse)
    {
        switch (_dialog)
        {
            case Dialog.Records:
                // Вкладки
                for (int i = 0; i < 3; i++)
                {
                    if (CheckCollisionPointRec(mouse, RecordsTabRect(i)))
                    {
                        _recordsTab = i;
                        ReloadRecords();
                        return;
                    }
                }
                // OK / крестик — вся область вне окна закрывает? нет: только OK
                if (CheckCollisionPointRec(mouse, DialogButtonRect(DialogRect(470, 370))))
                {
                    _dialog = Dialog.None;
                }
                break;

            case Dialog.About:
                if (CheckCollisionPointRec(mouse, DialogButtonRect(DialogRect(430, 270)))) _dialog = Dialog.None;
                if (CheckCollisionPointRec(mouse, AboutLinkRect(DialogRect(430, 270)))) OpenUrl();
                break;

            case Dialog.NamePrompt:
                if (CheckCollisionPointRec(mouse, DialogButtonRect(DialogRect(330, 170), 0))) ConfirmNamePrompt();
                if (CheckCollisionPointRec(mouse, DialogButtonRect(DialogRect(330, 170), 1))) CancelNamePrompt();
                break;

            case Dialog.Controls:
                if (CheckCollisionPointRec(mouse, DialogButtonRect(DialogRect(360, 170)))) _dialog = Dialog.None;
                break;
        }
    }

    private static void ConfirmNamePrompt()
    {
        var name = string.IsNullOrWhiteSpace(_nameBuffer) ? "Аноним" : _nameBuffer.Trim();
        if (_nameRenameOnOk && _recordStore is JsonRecordStore jsonStore)
            jsonStore.RenameRecord(_engine.Difficulty, _engine.Elapsed.TotalSeconds, name);
        _nameRenameOnOk = false;
        OpenRecords();
    }

    private static void CancelNamePrompt()
    {
        _nameRenameOnOk = false;
        _dialog = Dialog.None;
    }

    private static void OpenUrl()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "https://github.com/miptleha/cs-minesweeper",
                UseShellExecute = true
            });
        }
        catch
        {
            // Открыть браузер не удалось — не критично.
        }
    }

    private static void HandleNameInput()
    {
        // Символы
        int c;
        while ((c = GetCharPressed()) != 0)
        {
            if (c >= 32 && _nameBuffer.Length < 32)
                _nameBuffer += char.ToString((char)c);
        }
        if (IsKeyPressed(KeyboardKey.Backspace) && _nameBuffer.Length > 0)
            _nameBuffer = _nameBuffer[..^1];
        if (IsKeyPressed(KeyboardKey.Enter)) ConfirmNamePrompt();
    }

    // ------------------------------------------------------------------
    // Геометрия диалогов
    // ------------------------------------------------------------------

    private static Rectangle DialogRect(float w, float h)
    {
        float x = (GetScreenWidth() - w * _scale) / 2;
        float y = (GetScreenHeight() - h * _scale) / 2;
        return new Rectangle(x, y, w * _scale, h * _scale);
    }

    /// <summary>Кнопка OK (index=0) / Отмена (index=1) в нижнем правом углу диалога.</summary>
    private static Rectangle DialogButtonRect(Rectangle dialog, int index = 0)
    {
        float bw = 80 * _scale, bh = 28 * _scale, gap = 8 * _scale, m = 12 * _scale;
        float x = dialog.X + dialog.Width - m - bw - index * (bw + gap);
        float y = dialog.Y + dialog.Height - m - bh;
        return new Rectangle(x, y, bw, bh);
    }

    private static Rectangle RecordsTabRect(int index)
    {
        var dialog = DialogRect(470, 370);
        float tw = 100 * _scale, th = 26 * _scale, m = 12 * _scale;
        return new Rectangle(dialog.X + m + index * tw, dialog.Y + m, tw - 2, th);
    }

    private static Rectangle RecordsTableRect(Rectangle dialog)
    {
        float m = 12 * _scale;
        return new Rectangle(dialog.X + m, dialog.Y + m + 28 * _scale,
            dialog.Width - 2 * m, dialog.Height - 2 * m - 28 * _scale - 40 * _scale);
    }

    private static Rectangle AboutLinkRect(Rectangle dialog)
    {
        float m = 16 * _scale;
        var size = MeasureTextEx(_font, "Скачать последнюю версию с GitHub", 14 * _scale, 1);
        return new Rectangle(dialog.X + m, dialog.Y + dialog.Height - 76 * _scale, size.X, size.Y);
    }

    // ------------------------------------------------------------------
    // Отрисовка
    // ------------------------------------------------------------------

    private static void DrawMenu()
    {
        var mouse = GetMousePosition();
        // Подсветка рисуется ДО текста, иначе перекрывает подпись пункта.
        if (CheckCollisionPointRec(mouse, MenuGameRect))
            DrawRectangleRec(MenuGameRect, new Color(200, 220, 255, 255));
        if (CheckCollisionPointRec(mouse, MenuHelpRect))
            DrawRectangleRec(MenuHelpRect, new Color(200, 220, 255, 255));
        DrawRectangle(0, TitleH, GetScreenWidth(), MenuH, Color.White);
        DrawTextEx(_font, "Игра", new Vector2(10 * _scale, TitleH + (MenuH - FontSize) / 2), FontSize, 1, Color.Black);
        DrawTextEx(_font, "Справка", new Vector2(74 * _scale, TitleH + (MenuH - FontSize) / 2), FontSize, 1, Color.Black);
    }

    /// <summary>Выпадающее меню рисуется после поля, чтобы не оказаться под ним.</summary>
    private static void DrawMenuDropdown()
    {
        if (_openMenu < 0) return;
        var mouse = GetMousePosition();
        var items = MenuItems(_openMenu);
        float menuBottom = items[^1].Rect.Y + items[^1].Rect.Height;
        DrawRectangleRec(new Rectangle(items[0].Rect.X, TitleH + MenuH, 190 * _scale, menuBottom - TitleH - MenuH), Color.White);
        DrawRectangleLinesEx(new Rectangle(items[0].Rect.X, TitleH + MenuH, 190 * _scale, menuBottom - TitleH - MenuH), 1f, Color.Gray);

        foreach (var item in items)
        {
            if (CheckCollisionPointRec(mouse, item.Rect))
                DrawRectangleRec(item.Rect, new Color(200, 220, 255, 255));
            DrawTextEx(_font, item.Title,
                new Vector2(item.Rect.X + 10 * _scale, item.Rect.Y + (item.Rect.Height - FontSize) / 2),
                FontSize, 1, Color.Black);
        }
    }

    private static void DrawTopPanel()
    {
        int y = TitleH + MenuH;
        DrawRectangle(0, y, GetScreenWidth(), TopH, new Color(192, 192, 192, 255));
        int panelW = GetScreenWidth() - (int)(16 * _scale);

        // LED-счётчик мин (слева)
        DrawLed(8 * _scale, y + (TopH - LedH) / 2, _engine.RemainingMines, allowMinus: true);

        // Таймер (справа)
        int timerX = GetScreenWidth() - 3 * LedW - (int)(8 * _scale);
        DrawLed(timerX, y + (TopH - LedH) / 2,
            Math.Min((int)_engine.Elapsed.TotalSeconds, 999), allowMinus: false);

        // Смайлик (по центру)
        int sx = GetScreenWidth() / 2 - SmileySize / 2;
        int sy = y + (TopH - SmileySize) / 2;
        _smileyRect = new Rectangle(sx, sy, SmileySize, SmileySize);
        DrawRectangleRec(_smileyRect, new Color(192, 192, 192, 255));
        DrawRectangleLines((int)sx, (int)sy, SmileySize, SmileySize, Color.Gray);
        string smileyName = CurrentSmiley();
        DrawAsset(smileyName, new Rectangle(sx + 2 * _scale, sy + 2 * _scale,
            SmileySize - 4 * _scale, SmileySize - 4 * _scale));
    }

    private static string CurrentSmiley()
    {
        // Смайлик «о» — ЛКМ зажата над полем; в Won/Lost не показывается.
        if (_leftDownOnBoard
            && _engine.State is GameState.InProgress or GameState.NotStarted
            && !_suppressNextMouseUp)
            return "smiley_oh";
        return _engine.State switch
        {
            GameState.Won => "smiley_win",
            GameState.Lost => "smiley_lose",
            _ => "smiley"
        };
    }

    private static void DrawLed(float x, float y, int value, bool allowMinus)
    {
        string[] names;
        if (allowMinus && value < 0)
        {
            var digits = Math.Min(Math.Abs(value), 99).ToString("D2");
            names = new[] { "minus", $"timer_{digits[0]}", $"timer_{digits[1]}" };
        }
        else
        {
            var digits = Math.Clamp(value, 0, 999).ToString("D3");
            names = new[] { $"timer_{digits[0]}", $"timer_{digits[1]}", $"timer_{digits[2]}" };
        }

        // Чёрный фон LED-экрана
        DrawRectangle((int)x, (int)y, LedW * 3, LedH, Color.Black);
        for (int i = 0; i < 3; i++)
            DrawAsset(names[i], new Rectangle(x + i * LedW, y, LedW, LedH));
    }

    private static void DrawBoard()
    {
        bool won = _engine.State == GameState.Won;
        for (int y = 0; y < _engine.Height; y++)
        {
            for (int x = 0; x < _engine.Width; x++)
            {
                var info = _engine.GetCell(new CellPoint(x, y));
                var dest = new Rectangle(BoardX + x * CellSize, BoardY + y * CellSize, CellSize, CellSize);
                DrawCell(info, dest, won);
            }
        }
    }

    /// <summary>Отрисовка клетки — по таблице §18 docs/02-GAME-RULES.md.</summary>
    private static void DrawCell(CellInfo info, Rectangle dest, bool won)
    {
        // Победа: все закрытые клетки гарантированно мины — рисуем флаг (§17.1)
        if (won && info.State is CellState.Closed or CellState.Flagged or CellState.Question)
        {
            DrawAsset("cell_closed", dest);
            DrawAsset("cell_flag", dest);
            return;
        }

        switch (info.State)
        {
            case CellState.WrongFlag:
                DrawAsset("cell_wrong_flag", dest);
                break;

            case CellState.Opened when info.Position == _triggerCell:
                DrawAsset("cell_exploded", dest);
                break;

            case CellState.Opened when info.Content == CellContent.Mine:
                DrawAsset("cell_empty", dest);
                DrawAsset("bomb", dest);
                break;

            case CellState.Opened when info.Content == CellContent.Number:
                DrawAsset("cell_empty", dest);
                DrawAsset($"digit_{info.AdjacentMines}", dest);
                break;

            case CellState.Opened:
                DrawAsset("cell_empty", dest);
                break;

            case CellState.Flagged:
                DrawAsset("cell_closed", dest);
                DrawAsset("cell_flag", dest);
                break;

            case CellState.Question:
                DrawAsset("cell_closed", dest);
                DrawAsset("cell_question", dest);
                break;

            default:
                DrawAsset("cell_closed", dest);
                break;
        }
    }

    // ------------------------------------------------------------------
    // Отрисовка диалогов (модальные оверлеи)
    // ------------------------------------------------------------------

    private static void DrawDialogs()
    {
        if (_dialog == Dialog.None) return;

        // Затемнение фона — модальность
        DrawRectangle(0, 0, GetScreenWidth(), GetScreenHeight(), new Color(0, 0, 0, 96));

        switch (_dialog)
        {
            case Dialog.Records: DrawRecords(); break;
            case Dialog.About: DrawAbout(); break;
            case Dialog.NamePrompt: DrawNamePrompt(); break;
            case Dialog.Controls: DrawControls(); break;
        }
    }

    private static void DrawFrame(Rectangle rect, string title)
    {
        DrawRectangleRec(rect, new Color(240, 240, 240, 255));
        DrawRectangleLinesEx(rect, 1.5f, Color.Gray);
        DrawRectangle((int)rect.X, (int)rect.Y, (int)rect.Width, (int)(26 * _scale), new Color(200, 200, 200, 255));
        DrawTextEx(_font, title, new Vector2(rect.X + 10 * _scale, rect.Y + 4 * _scale), FontSize, 1, Color.Black);
    }

    private static void DrawButton(Rectangle rect, string label)
    {
        var mouse = GetMousePosition();
        var color = CheckCollisionPointRec(mouse, rect) ? new Color(200, 220, 255, 255) : new Color(225, 225, 225, 255);
        DrawRectangleRec(rect, color);
        DrawRectangleLinesEx(rect, 1f, Color.Gray);
        var size = MeasureTextEx(_font, label, FontSize, 1);
        DrawTextEx(_font, label,
            new Vector2(rect.X + (rect.Width - size.X) / 2, rect.Y + (rect.Height - size.Y) / 2),
            FontSize, 1, Color.Black);
    }

    private static void DrawRecords()
    {
        var rect = DialogRect(470, 370);
        DrawFrame(rect, "Лучшие результаты");

        string[] tabs = { "Новичок", "Любитель", "Профессионал" };
        for (int i = 0; i < 3; i++)
        {
            var tabRect = RecordsTabRect(i);
            DrawRectangleRec(tabRect, i == _recordsTab ? Color.White : new Color(210, 210, 210, 255));
            DrawRectangleLinesEx(tabRect, 1f, Color.Gray);
            var size = MeasureTextEx(_font, tabs[i], 13 * _scale, 1);
            DrawTextEx(_font, tabs[i],
                new Vector2(tabRect.X + (tabRect.Width - size.X) / 2, tabRect.Y + (tabRect.Height - size.Y) / 2),
                15 * _scale, 1, Color.Black);
        }

        var table = RecordsTableRect(rect);
        DrawRectangleRec(table, Color.White);
        DrawRectangleLinesEx(table, 1f, Color.Gray);

        // Заголовок таблицы
        float rowH = 22 * _scale;
        string[] headers = { "#", "Имя", "Время" };
        float[] colX = { table.X + 8 * _scale, table.X + 40 * _scale, table.X + table.Width - 90 * _scale };
        for (int i = 0; i < 3; i++)
            DrawTextEx(_font, headers[i], new Vector2(colX[i], table.Y + 4 * _scale), 15 * _scale, 1, Color.Gray);

        // Строки
        for (int i = 0; i < _records.Count; i++)
        {
            float rowY = table.Y + rowH + i * rowH;
            if (rowY + rowH > table.Y + table.Height) break;
            string name = string.IsNullOrWhiteSpace(_records[i].PlayerName) ? "Аноним" : _records[i].PlayerName;
            DrawTextEx(_font, (i + 1).ToString(), new Vector2(colX[0], rowY), 15 * _scale, 1, Color.Black);
            DrawTextEx(_font, name, new Vector2(colX[1], rowY), 15 * _scale, 1, Color.Black);
            DrawTextEx(_font, $"{_records[i].TimeSeconds:F1} сек", new Vector2(colX[2], rowY), 15 * _scale, 1, Color.Black);
        }

        DrawButton(DialogButtonRect(rect), "OK");
    }

    private static void DrawAbout()
    {
        var rect = DialogRect(430, 270);
        DrawFrame(rect, "О программе");

        // Иконка мины в исходном размере 64×64 (без ресемплинга)
        DrawAsset("bomb", new Rectangle(rect.X + 16 * _scale, rect.Y + 40 * _scale, 64 * _scale, 64 * _scale));

        float textX = rect.X + 96 * _scale;
        DrawTextEx(_font, "Сапёр", new Vector2(textX, rect.Y + 40 * _scale), 20 * _scale, 1, Color.Black);
        DrawTextEx(_font, "Классическая игра «Сапёр».", new Vector2(textX, rect.Y + 68 * _scale), 15 * _scale, 1, Color.Black);
        DrawTextEx(_font, "Автор: miptleha.", new Vector2(textX, rect.Y + 88 * _scale), 15 * _scale, 1, Color.Black);

        var link = AboutLinkRect(rect);
        var mouse = GetMousePosition();
        DrawTextEx(_font, "Скачать последнюю версию с GitHub", new Vector2(link.X, link.Y), 14 * _scale, 1,
            CheckCollisionPointRec(mouse, link) ? Color.Red : Color.Blue);

        DrawButton(DialogButtonRect(rect), "OK");
    }

    private static void DrawNamePrompt()
    {
        var rect = DialogRect(330, 170);
        DrawFrame(rect, "Новый рекорд!");

        DrawTextEx(_font, "Введите ваше имя:", new Vector2(rect.X + 14 * _scale, rect.Y + 40 * _scale), 15 * _scale, 1, Color.Black);

        // Поле ввода
        var box = new Rectangle(rect.X + 14 * _scale, rect.Y + 66 * _scale, rect.Width - 28 * _scale, 26 * _scale);
        DrawRectangleRec(box, Color.White);
        DrawRectangleLinesEx(box, 1f, Color.Gray);
        DrawTextEx(_font, _nameBuffer + "_", new Vector2(box.X + 6 * _scale, box.Y + 5 * _scale), 15 * _scale, 1, Color.Black);

        DrawButton(DialogButtonRect(rect, 0), "OK");
        DrawButton(DialogButtonRect(rect, 1), "Отмена");
    }

    private static void DrawControls()
    {
        var rect = DialogRect(450, 230);
        DrawFrame(rect, "Управление");

        string[] lines =
        {
            "ЛКМ — открыть клетку; повторный ЛКМ по открытой цифре —",
            "аккорд (открыть соседей).",
            "ПКМ — метка: флаг → вопрос → пусто.",
            "Ctrl+ЛКМ или долгое нажатие (~0,5 с) — то же, что ПКМ."
        };
        for (int i = 0; i < lines.Length; i++)
            DrawTextEx(_font, lines[i], new Vector2(rect.X + 14 * _scale, rect.Y + 36 * _scale + i * 20 * _scale), 15 * _scale, 1, Color.Black);

        DrawButton(DialogButtonRect(rect), "OK");
    }
}
