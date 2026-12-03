using System.Runtime.InteropServices;

namespace MinesweeperCoreWindows
{
    /// <summary>
    /// Минимальный набор Win32-функций, которых нет в CoreWindowsWrapper:
    /// вывод 32-битного DIB на HDC поля (SetDIBitsToDevice), состояние
    /// клавиш-модификаторов (GetKeyState) и системный DPI (GetDpiForSystem).
    /// </summary>
    internal static class Win32Gdi
    {
        public const int VK_CONTROL = 0x11;
        private const uint DIB_RGB_COLORS = 0;

        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAPINFOHEADER
        {
            public uint biSize;
            public int biWidth;
            public int biHeight;
            public ushort biPlanes;
            public ushort biBitCount;
            public uint biCompression;
            public uint biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public uint biClrUsed;
            public uint biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAPINFO
        {
            public BITMAPINFOHEADER bmiHeader;
            public uint bmiColors;
        }

        /// <summary>Выводит 32-битный top-down DIB на контекст устройства без масштабирования.</summary>
        public static void Blit(IntPtr hdc, int x, int y, int width, int height, byte[] bgra)
        {
            var info = new BITMAPINFO
            {
                bmiHeader = new BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                    biWidth = width,
                    biHeight = -height, // top-down
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0 // BI_RGB
                }
            };
            SetDIBitsToDevice(hdc, x, y, (uint)width, (uint)height, 0, 0, 0, (uint)height, bgra, ref info, DIB_RGB_COLORS);
        }

        /// <summary>Нажата ли клавиша (модификатор).</summary>
        public static bool IsKeyPressed(int virtualKey) => (GetKeyState(virtualKey) & 0x8000) != 0;

        [DllImport("gdi32.dll")]
        private static extern int SetDIBitsToDevice(IntPtr hdc, int xDest, int yDest, uint width, uint height,
            int xSrc, int ySrc, uint startScan, uint scanLines, byte[] bits, ref BITMAPINFO bmi, uint colorUse);

        [DllImport("user32.dll")]
        private static extern short GetKeyState(int virtualKey);

        [DllImport("user32.dll")]
        public static extern uint GetDpiForSystem();

        [DllImport("user32.dll")]
        public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        public const uint SWP_NOMOVE = 0x0002;
        public const uint SWP_NOZORDER = 0x0004;
    }
}
