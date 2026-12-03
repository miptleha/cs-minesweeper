using Hawkynt.NativeForms;
using Hawkynt.NativeForms.Backends;
using Hawkynt.NativeForms.Backends.Windows;

namespace MinesweeperNativeForms
{
    /// <summary>Точка входа: регистрация Win32-бэкенда и запуск главного окна.</summary>
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            var backend = new Win32Backend();
            BackendRegistry.Register(backend);

            // Кэш ассетов создаёт IImage через backend.CreateImage.
            Assets.Init(backend);

            Application.Run(new MainForm());
        }
    }
}
