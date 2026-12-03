// Диалоги «Сапёра» на системных Win32-контролах через TerraFX:
// Records — SysTabControl32 + SysListView32; About — STATIC + SysLink;
// NamePrompt — STATIC + EDIT + BUTTON. Все окна модальные (RunModal).
using System.Diagnostics;
using System.Runtime.InteropServices;
using MinesweeperCore.Abstractions;
using MinesweeperCore.Infrastructure;
using MinesweeperCore.Domain;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;

/// <summary>Окно «Лучшие результаты»: вкладки уровней, в каждой — таблица ListView.</summary>
internal static unsafe class RecordsWindow
{
    private const string ClassName = "MinesweeperTerraFxRecords";
    private const int IdTab = 100;
    private const int IdList = 101;

    private static HWND _hwnd;
    private static HWND _tab;
    private static HWND _list;
    private static JsonRecordStore _records = null!;

    // Размеры (масштаб фиксируется при запуске, как в главном окне).
    private static readonly float _scale = GetScale();

    private static float GetScale()
    {
        uint dpi = GetDpiForSystem();
        return dpi == 0 ? 1f : dpi / 96f;
    }

    public static void Show(HWND parent, JsonRecordStore records)
    {
        _records = records;
        var hInstance = new HINSTANCE(GetModuleHandleW(null).Value);
        _ = Win32.RegisterClass(ClassName, &WndProc, hInstance);

        int w = (int)Math.Round(400 * _scale);
        int h = (int)Math.Round(300 * _scale);
        uint style = (uint)WS.WS_OVERLAPPED | (uint)WS.WS_CAPTION | (uint)WS.WS_SYSMENU;

        RECT rect = default;
        _ = SetRect(&rect, 0, 0, w, h);
        _ = AdjustWindowRect(&rect, style, BOOL.FALSE);

        fixed (char* pClass = ClassName)
        fixed (char* pTitle = "Лучшие результаты")
        {
            _hwnd = CreateWindowExW(
                0x00000001u /* WS_EX_DLGMODALFRAME */,
                pClass, pTitle, style,
                CW_USEDEFAULT, CW_USEDEFAULT,
                rect.right - rect.left, rect.bottom - rect.top,
                parent, HMENU.NULL, hInstance, null);
        }

        CreateControls(hInstance);
        FillList();

        Win32.RunModal(_hwnd, parent);
    }

    private static void CreateControls(HINSTANCE hInstance)
    {
        int w = (int)Math.Round(400 * _scale);
        int h = (int)Math.Round(300 * _scale);

        RECT tabRect = default;
        _ = SetRect(&tabRect, 0, 0, w, h);
        _tab = Win32.CreateControl(_hwnd, WC.WC_TABCONTROL, "",
            (uint)WS.WS_CHILD | (uint)WS.WS_VISIBLE | (uint)WS.WS_TABSTOP,
            IdTab, tabRect, hInstance);

        // Вкладки уровней.
        string[] tabs = { "Новичок", "Любитель", "Профессионал" };
        fixed (char* p0 = tabs[0])
        fixed (char* p1 = tabs[1])
        fixed (char* p2 = tabs[2])
        {
            char*[] texts = { p0, p1, p2 };
            for (int i = 0; i < 3; i++)
            {
                var item = new TCITEMW
                {
                    mask = (uint)TCIF_TEXT,
                    pszText = texts[i],
                    cchTextMax = tabs[i].Length + 1,
                };
                _ = SendMessageW(_tab, (uint)TCM.TCM_INSERTITEMW,
                    new WPARAM((nuint)i), new LPARAM((nint)(&item)));
            }
        }

        // ListView под вкладками (таб оставляет место сверху).
        RECT display = default;
        _ = GetClientRect(_hwnd, &display);
        RECT listRect = default;
        _ = SetRect(&listRect, 4, 30, display.right - 4, display.bottom - 4);
        _list = Win32.CreateControl(_hwnd, WC.WC_LISTVIEW, "",
            (uint)WS.WS_CHILD | (uint)WS.WS_VISIBLE | (uint)LVS.LVS_REPORT | (uint)LVS.LVS_SINGLESEL
                | (uint)LVS.LVS_NOSORTHEADER,
            IdList, listRect, hInstance);

        // Колонки: #, Имя, Время.
        AddColumn("#", (int)Math.Round(36 * _scale), 0);
        AddColumn("Имя", (int)Math.Round(180 * _scale), 1);
        AddColumn("Время", (int)Math.Round(80 * _scale), 2);
    }

    private static void AddColumn(string text, int width, int index)
    {
        fixed (char* pText = text)
        {
            var column = new LVCOLUMNW
            {
                mask = (uint)LVCF_TEXT | (uint)LVCF_WIDTH | (uint)LVCF_FMT,
                fmt = (int)LVCFMT.LVCFMT_LEFT,
                cx = width,
                pszText = pText,
                cchTextMax = text.Length + 1,
            };
            _ = SendMessageW(_list, (uint)LVM.LVM_INSERTCOLUMNW,
                new WPARAM((nuint)index), new LPARAM((nint)(&column)));
        }
    }

    /// <summary>Заполняет таблицу рекордами текущей вкладки.</summary>
    private static void FillList()
    {
        _ = SendMessageW(_list, (uint)LVM.LVM_DELETEALLITEMS, new WPARAM(0), new LPARAM(0));

        int tab = (int)SendMessageW(_tab, (uint)TCM.TCM_GETCURSEL, new WPARAM(0), new LPARAM(0)).Value;
        if (tab < 0) tab = 0;

        var level = (DifficultyLevel)tab;
        var records = _records.LoadRecords(level).ToList();

        for (int i = 0; i < records.Count; i++)
        {
            string name = string.IsNullOrWhiteSpace(records[i].PlayerName)
                ? "«Аноним»"
                : records[i].PlayerName;
            AddItem(i, i + 1, name, records[i].TimeSeconds.ToString("F1") + " сек");
        }
    }

    private static void AddItem(int index, int place, string name, string time)
    {
        fixed (char* pPlace = place.ToString())
        fixed (char* pName = name)
        fixed (char* pTime = time)
        {
            char*[] cells = { pPlace, pName, pTime };
            string[] texts = { place.ToString(), name, time };

            var item = new LVITEMW
            {
                mask = (uint)LVIF.LVIF_TEXT,
                iItem = index,
                pszText = cells[0],
                cchTextMax = texts[0].Length + 1,
            };
            int inserted = (int)SendMessageW(_list, (uint)LVM.LVM_INSERTITEMW,
                new WPARAM(0), new LPARAM((nint)(&item))).Value;

            for (int col = 1; col < 3; col++)
            {
                var sub = new LVITEMW
                {
                    mask = (uint)LVIF.LVIF_TEXT,
                    iItem = inserted,
                    iSubItem = col,
                    pszText = cells[col],
                    cchTextMax = texts[col].Length + 1,
                };
                _ = SendMessageW(_list, (uint)LVM.LVM_SETITEMW,
                    new WPARAM(0), new LPARAM((nint)(&sub)));
            }
        }
    }

    [UnmanagedCallersOnly]
    private static LRESULT WndProc(HWND hWnd, uint message, WPARAM wParam, LPARAM lParam)
    {
        switch (message)
        {
            case (uint)WM.WM_KEYDOWN:
                // Esc закрывает окно.
                if (wParam.Value == (nuint)VK.VK_ESCAPE)
                    _ = DestroyWindow(hWnd);
                return 0;

            case (uint)WM.WM_CLOSE:
                _ = DestroyWindow(hWnd);
                return 0;

            case (uint)WM.WM_DESTROY:
                // Единственный способ выйти из RunModal — WM_QUIT; выходим мягко:
                // PeekMessage-цикл RunModal завершится по этому PostQuitMessage.
                PostQuitMessage(0);
                return 0;

            case (uint)WM.WM_NOTIFY:
                OnNotify(lParam);
                return 0;

            case (uint)WM.WM_SIZE:
                OnSize(Lo(lParam), Hi(lParam));
                return 0;

            default:
                return DefWindowProcW(hWnd, message, wParam, lParam);
        }
    }

    private static int Lo(LPARAM lParam) => (int)(lParam.Value & 0xFFFF);
    private static int Hi(LPARAM lParam) => (int)((lParam.Value >> 16) & 0xFFFF);

    private static void OnNotify(LPARAM lParam)
    {
        var hdr = (NMHDR*)lParam.Value;
        // Смена вкладки → перезаполнить таблицу.
        if (hdr->hwndFrom == _tab && hdr->code == Consts.TCN_SELCHANGE)
            FillList();
    }

    private static void OnSize(int w, int h)
    {
        _ = MoveWindow(_tab, 0, 0, w, h, BOOL.TRUE);
        _ = MoveWindow(_list, 4, 30, w - 8, h - 34, BOOL.TRUE);
    }
}

/// <summary>Окно «О программе»: бомба 64×64, тексты STATIC, ссылка SysLink, кнопка OK.</summary>
internal static unsafe class AboutWindow
{
    private const string ClassName = "MinesweeperTerraFxAbout";
    private const int IdLink = 20;
    private const int IdOk = 21;

    private static HWND _hwnd;
    private static readonly float _scale = GetScale();

    private static float GetScale()
    {
        uint dpi = GetDpiForSystem();
        return dpi == 0 ? 1f : dpi / 96f;
    }

    public static void Show(HWND parent)
    {
        var hInstance = new HINSTANCE(GetModuleHandleW(null).Value);
        _ = Win32.RegisterClass(ClassName, &WndProc, hInstance);

        int w = (int)Math.Round(400 * _scale);
        int h = (int)Math.Round(240 * _scale);
        uint style = (uint)WS.WS_OVERLAPPED | (uint)WS.WS_CAPTION | (uint)WS.WS_SYSMENU;

        RECT rect = default;
        _ = SetRect(&rect, 0, 0, w, h);
        _ = AdjustWindowRect(&rect, style, BOOL.FALSE);

        fixed (char* pClass = ClassName)
        fixed (char* pTitle = "О программе")
        {
            _hwnd = CreateWindowExW(
                0x00000001u /* WS_EX_DLGMODALFRAME */,
                pClass, pTitle, style,
                CW_USEDEFAULT, CW_USEDEFAULT,
                rect.right - rect.left, rect.bottom - rect.top,
                parent, HMENU.NULL, hInstance, null);
        }

        int s(int v) => (int)Math.Round(v * _scale);

        RECT r = default;

        // Тексты справа от бомбы.
        _ = SetRect(&r, s(96), s(44), s(380), s(64));
        _ = Win32.CreateControl(_hwnd, "STATIC", "Сапёр",
            (uint)SS.SS_CENTER | (uint)WS.WS_CHILD | (uint)WS.WS_VISIBLE, 0, r, hInstance);
        _ = SetRect(&r, s(96), s(70), s(380), s(88));
        _ = Win32.CreateControl(_hwnd, "STATIC", "Классическая игра «Сапёр».",
            (uint)WS.WS_CHILD | (uint)WS.WS_VISIBLE, 0, r, hInstance);
        _ = SetRect(&r, s(96), s(92), s(380), s(110));
        _ = Win32.CreateControl(_hwnd, "STATIC", "Автор: miptleha.",
            (uint)WS.WS_CHILD | (uint)WS.WS_VISIBLE, 0, r, hInstance);

        // Ссылка на GitHub — системный контрол SysLink.
        _ = SetRect(&r, s(16), s(150), s(300), s(170));
        _ = Win32.CreateControl(_hwnd, "SysLink",
            "<a href=\"https://github.com/miptleha/cs-minesweeper\">Скачать последнюю версию с GitHub</a>",
            (uint)WS.WS_CHILD | (uint)WS.WS_VISIBLE | (uint)WS.WS_TABSTOP, IdLink, r, hInstance);

        // OK.
        _ = SetRect(&r, w - s(90), h - s(42), w - s(10), h - s(12));
        _ = Win32.CreateControl(_hwnd, "BUTTON", "OK",
            (uint)WS.WS_CHILD | (uint)WS.WS_VISIBLE | (uint)BS.BS_DEFPUSHBUTTON, IdOk, r, hInstance);

        Win32.RunModal(_hwnd, parent);
    }

    [UnmanagedCallersOnly]
    private static LRESULT WndProc(HWND hWnd, uint message, WPARAM wParam, LPARAM lParam)
    {
        switch (message)
        {
            case (uint)WM.WM_PAINT:
                // Бомба 64×64 (без ресемплинга) в левом верхнем углу.
                PAINTSTRUCT ps;
                HDC hdc = BeginPaint(hWnd, &ps);
                var bomb = PngImage.Decode(Assets.GetPng("bomb"));
                Win32.Blit(hdc, (int)Math.Round(16 * _scale), (int)Math.Round(44 * _scale),
                    64, 64, bomb.ToBgraRows());
                _ = EndPaint(hWnd, &ps);
                return 0;

            case (uint)WM.WM_KEYDOWN:
                if (wParam.Value == (nuint)VK.VK_ESCAPE)
                    _ = DestroyWindow(hWnd);
                return 0;

            case (uint)WM.WM_CLOSE:
                _ = DestroyWindow(hWnd);
                return 0;

            case (uint)WM.WM_DESTROY:
                PostQuitMessage(0);
                return 0;

            case (uint)WM.WM_COMMAND:
                if (Win32.LowWord(wParam) == IdOk && Win32.HighWord(wParam) == (int)Consts.BN_CLICKED)
                    _ = DestroyWindow(hWnd);
                return 0;

            case (uint)WM.WM_NOTIFY:
                // Клик по SysLink: открываем URL.
                var hdr = (NMHDR*)lParam.Value;
                if (hdr->idFrom == (UIntPtr)(nuint)IdLink && hdr->code == Consts.NM_CLICK)
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "https://github.com/miptleha/cs-minesweeper",
                        UseShellExecute = true,
                    });
                }
                return 0;

            default:
                return DefWindowProcW(hWnd, message, wParam, lParam);
        }
    }
}

/// <summary>Диалог ввода имени при рекорде: STATIC + EDIT + OK/Cancel.</summary>
internal static unsafe class NamePromptWindow
{
    private const string ClassName = "MinesweeperTerraFxNamePrompt";
    private const int IdEdit = 11;
    private const int IdOk = 12;
    private const int IdCancel = 13;

    private static HWND _hwnd;
    private static HWND _edit;
    private static bool _ok;
    private static readonly float _scale = GetScale();

    private static float GetScale()
    {
        uint dpi = GetDpiForSystem();
        return dpi == 0 ? 1f : dpi / 96f;
    }

    /// <summary>Показывает диалог; возвращает имя или null при отмене.</summary>
    public static string? Show(HWND parent)
    {
        _ok = false;

        var hInstance = new HINSTANCE(GetModuleHandleW(null).Value);
        _ = Win32.RegisterClass(ClassName, &WndProc, hInstance);

        int w = (int)Math.Round(320 * _scale);
        int h = (int)Math.Round(160 * _scale);
        uint style = (uint)WS.WS_OVERLAPPED | (uint)WS.WS_CAPTION | (uint)WS.WS_SYSMENU;

        RECT rect = default;
        _ = SetRect(&rect, 0, 0, w, h);
        _ = AdjustWindowRect(&rect, style, BOOL.FALSE);

        fixed (char* pClass = ClassName)
        fixed (char* pTitle = "Новый рекорд!")
        {
            _hwnd = CreateWindowExW(
                0x00000001u /* WS_EX_DLGMODALFRAME */,
                pClass, pTitle, style,
                CW_USEDEFAULT, CW_USEDEFAULT,
                rect.right - rect.left, rect.bottom - rect.top,
                parent, HMENU.NULL, hInstance, null);
        }

        int s(int v) => (int)Math.Round(v * _scale);

        RECT r = default;
        _ = SetRect(&r, s(14), s(14), w - s(14), s(34));
        _ = Win32.CreateControl(_hwnd, "STATIC", "Введите ваше имя:",
            (uint)WS.WS_CHILD | (uint)WS.WS_VISIBLE, 0, r, hInstance);

        _ = SetRect(&r, s(14), s(40), w - s(14), s(68));
        _edit = Win32.CreateControl(_hwnd, "EDIT", "Игрок",
            (uint)WS.WS_CHILD | (uint)WS.WS_VISIBLE | (uint)WS.WS_TABSTOP
                | (uint)ES.ES_AUTOHSCROLL | (uint)WS.WS_BORDER,
            IdEdit, r, hInstance);

        _ = SetRect(&r, w - s(190), h - s(42), w - s(100), h - s(12));
        _ = Win32.CreateControl(_hwnd, "BUTTON", "OK",
            (uint)WS.WS_CHILD | (uint)WS.WS_VISIBLE | (uint)BS.BS_DEFPUSHBUTTON | (uint)WS.WS_TABSTOP,
            IdOk, r, hInstance);

        _ = SetRect(&r, w - s(90), h - s(42), w - s(10), h - s(12));
        _ = Win32.CreateControl(_hwnd, "BUTTON", "Cancel",
            (uint)WS.WS_CHILD | (uint)WS.WS_VISIBLE | (uint)WS.WS_TABSTOP,
            IdCancel, r, hInstance);

        Win32.RunModal(_hwnd, parent);

        return _ok ? GetEditText() : null;
    }

    private static string GetEditText()
    {
        int len = (int)SendMessageW(_edit, (uint)WM.WM_GETTEXTLENGTH, new WPARAM(0), new LPARAM(0)).Value;
        char* buffer = stackalloc char[len + 1];
        _ = GetWindowTextW(_edit, buffer, len + 1);
        string text = new string(buffer, 0, len);
        return string.IsNullOrWhiteSpace(text) ? "Аноним" : text.Trim();
    }

    [UnmanagedCallersOnly]
    private static LRESULT WndProc(HWND hWnd, uint message, WPARAM wParam, LPARAM lParam)
    {
        switch (message)
        {
            case (uint)WM.WM_KEYDOWN:
                // Esc — отмена.
                if (wParam.Value == (nuint)VK.VK_ESCAPE)
                    _ = DestroyWindow(hWnd);
                return 0;

            case (uint)WM.WM_CLOSE:
                _ = DestroyWindow(hWnd);
                return 0;

            case (uint)WM.WM_DESTROY:
                PostQuitMessage(0);
                return 0;

            case (uint)WM.WM_COMMAND:
                int id = Win32.LowWord(wParam);
                int code = Win32.HighWord(wParam);
                if (code == (int)Consts.BN_CLICKED)
                {
                    if (id == IdOk)
                    {
                        _ok = true;
                        _ = DestroyWindow(hWnd);
                    }
                    else if (id == IdCancel)
                    {
                        _ok = false;
                        _ = DestroyWindow(hWnd);
                    }
                }
                // Enter в поле ввода (EN_RETURN нет — Enter жмёт BS_DEFPUSHBUTTON).
                return 0;

            default:
                return DefWindowProcW(hWnd, message, wParam, lParam);
        }
    }
}
