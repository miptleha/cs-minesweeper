namespace MinesweeperKrypton;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // Инициализация WinForms (visual styles, DPI-масштабирование).
        ApplicationConfiguration.Initialize();

        Application.Run(new MainForm());
    }
}
