// «Сапёр» на TerraFX.Interop.Windows: окно, меню, контролы и отрисовка —
// напрямую через RegisterClassW/CreateWindowExW и классический цикл сообщений
// GetMessageW/TranslateMessage/DispatchMessageW (TASK.md §2.5).
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;

public static unsafe class Program
{
    public static int Main()
    {
        // Системные контролы (ListView/Tab/SysLink) требуют comctl32-инициализации.
        var icc = new INITCOMMONCONTROLSEX
        {
            dwSize = (uint)sizeof(INITCOMMONCONTROLSEX),
            dwICC = (uint)ICC.ICC_LISTVIEW_CLASSES | (uint)ICC.ICC_TAB_CLASSES | (uint)ICC.ICC_LINK_CLASS,
        };
        _ = InitCommonControlsEx(&icc);

        // DoD: хотя бы один встроенный PNG-ассет читается из ресурсов.
        try
        {
            _ = Assets.GetPng("smiley");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
        }

        HINSTANCE hInstance = new HINSTANCE(GetModuleHandleW(null).Value);

        HWND hwnd = GameWindow.Create(hInstance);
        if (hwnd.Value == null)
        {
            Console.Error.WriteLine("Не удалось создать окно Win32.");
            return 1;
        }

        _ = ShowWindow(hwnd, SW.SW_SHOW);
        _ = UpdateWindow(hwnd);

        // Главный цикл сообщений. Диалоги (RunModal) гоняют вложенные циклы,
        // WM_QUIT из них поглощается вложенным GetMessageW — внешний цикл продолжает работу.
        MSG msg;
        while (GetMessageW(&msg, HWND.NULL, 0, 0).Value > 0)
        {
            _ = TranslateMessage(&msg);
            _ = DispatchMessageW(&msg);
        }

        return (int)msg.wParam;
    }
}
