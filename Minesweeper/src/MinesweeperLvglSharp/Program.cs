using LVGLSharp.Forms;
using MinesweeperCore.Domain;

namespace MinesweeperLvglSharp;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // Инициализация LVGL-рантайма (регистрируется Runtime.Windows).
        ApplicationConfiguration.Initialize();

        // Нативное окно пакета не меняет размер после создания, поэтому при смене
        // уровня окно закрывается с запомненными настройками и пересоздаётся.
        var settings = DifficultyPresets.Beginner;
        while (true)
        {
            var form = new MainForm(settings);
            Application.Run(form);

            if (form.NextSettings is not GameSettings next)
                break; // окно закрыто (Выход/крестик) — выходим
            settings = next;
        }
    }
}
