// Общие Win32-хелперы на TerraFX.Interop.Windows: вывод DIB, модальный цикл,
// шрифт по умолчанию, регистрация классов, константы, которых нет в биндингах.
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;

// Константы, которых нет среди типизированных биндингов TerraFX (WinUser.h).
internal static class Consts
{
    public const uint TCN_FIRST = unchecked(0u - 550u);
    public const uint TCN_SELCHANGE = TCN_FIRST - 1;
    public const uint NM_CLICK = unchecked(0u - 2u); // (UINT)NM_CLICK
    public const int NM_RETURN = unchecked((int)0xFFFFFFEE);
    public const uint BN_CLICKED = 0;
    public const int GWL_STYLE = -16;
    public const uint WM_SETFONT = 0x0030;
    public const int DEFAULT_GUI_FONT = 17;
}

/// <summary>Вывод 32-битного top-down DIB на HDC (SetDIBitsToDevice).</summary>
internal static unsafe class Win32
{
    /// <summary>Блиттинг BGRA-пикселей без масштабирования (картинка уже отресемплинга).</summary>
    public static void Blit(HDC hdc, int x, int y, int width, int height, byte[] bgra)
    {
        var info = default(BITMAPINFO);
        info.bmiHeader.biSize = (uint)sizeof(BITMAPINFOHEADER);
        info.bmiHeader.biWidth = width;
        info.bmiHeader.biHeight = -height; // top-down
        info.bmiHeader.biPlanes = 1;
        info.bmiHeader.biBitCount = 32;
        info.bmiHeader.biCompression = 0; // BI_RGB

        fixed (byte* pBits = bgra)
        {
            _ = SetDIBitsToDevice(
                hdc, x, y, (uint)width, (uint)height,
                0, 0, 0, (uint)height,
                pBits, &info, 0 /* DIB_RGB_COLORS */);
        }
    }

    /// <summary>Нажата ли клавиша-модификатор (например, VK_CONTROL).</summary>
    public static bool IsKeyPressed(int vk) => (GetKeyState(vk) & 0x8000) != 0;

    /// <summary>Системный шрифт по умолчанию для дочерних контролов (WM_SETFONT).</summary>
    public static HFONT GuiFont() => new HFONT(GetStockObject(Consts.DEFAULT_GUI_FONT).Value);

    /// <summary>Отправляет WM_SETFONT контролу — текст нормального размера.</summary>
    public static void SetGuiFont(HWND control)
    {
        _ = SendMessageW(control, Consts.WM_SETFONT,
            new WPARAM((nuint)GuiFont().Value), new LPARAM(1));
    }

    /// <summary>Регистрирует класс окна; wndProc — [UnmanagedCallersOnly]-метод.</summary>
    public static ushort RegisterClass(string className, delegate* unmanaged<HWND, uint, WPARAM, LPARAM, LRESULT> wndProc, HINSTANCE hInstance)
    {
        fixed (char* pClassName = className)
        {
            var wc = new WNDCLASSW
            {
                style = CS.CS_HREDRAW | CS.CS_VREDRAW,
                lpfnWndProc = wndProc,
                hInstance = hInstance,
                hIcon = LoadIconW(HINSTANCE.NULL, IDI.IDI_APPLICATION),
                hCursor = LoadCursorW(HINSTANCE.NULL, IDC.IDC_ARROW),
                hbrBackground = new HBRUSH((void*)(nint)(COLOR.COLOR_BTNFACE + 1)),
                lpszClassName = pClassName,
            };
            return RegisterClassW(&wc);
        }
    }

    /// <summary>Создаёт дочерний контрол системного класса (BUTTON/EDIT/STATIC/...).</summary>
    public static HWND CreateControl(HWND parent, string className, string text, uint style, int id, RECT rect, HINSTANCE hInstance)
    {
        fixed (char* pClass = className)
        fixed (char* pText = text)
        {
            HWND hwnd = CreateWindowExW(
                0,
                pClass,
                pText,
                style,
                rect.left, rect.top, rect.right - rect.left, rect.bottom - rect.top,
                parent,
                new HMENU((void*)(nint)id),
                hInstance,
                null);
            if (hwnd.Value != null)
                SetGuiFont(hwnd);
            return hwnd;
        }
    }

    /// <summary>
    /// Модальный цикл сообщений: работает, пока окно dialog живо
    /// (его WndProc сбрасывает флаг в WM_DESTROY). Родителя на время отключаем.
    /// </summary>
    public static void RunModal(HWND dialog, HWND parent)
    {
        _ = EnableWindow(parent, false);
        _ = ShowWindow(dialog, SW.SW_SHOW);
        _ = SetFocus(dialog);

        MSG msg;
        while (GetMessageW(&msg, HWND.NULL, 0, 0).Value > 0)
        {
            _ = TranslateMessage(&msg);
            _ = DispatchMessageW(&msg);
        }

        _ = EnableWindow(parent, true);
        _ = SetFocus(parent);
    }

    /// <summary>LOWORD(wParam) — идентификатор команды WM_COMMAND.</summary>
    public static int LowWord(WPARAM wParam) => (int)(wParam.Value & 0xFFFF);

    /// <summary>HIWORD(wParam) — код уведомления WM_COMMAND.</summary>
    public static int HighWord(WPARAM wParam) => (int)((wParam.Value >> 16) & 0xFFFF);

    /// <summary>Рисует текст DrawTextW в прямоугольнике (для About и пр.).</summary>
    public static void DrawText(HDC hdc, string text, RECT* rect, uint flags)
    {
        fixed (char* pText = text)
        {
            _ = TerraFX.Interop.Windows.Windows.DrawTextW(hdc, pText, -1, rect, flags);
        }
    }
}
