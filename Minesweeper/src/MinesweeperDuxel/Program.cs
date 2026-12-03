// Duxel — immediate-mode GUI. Окно создаётся через DuxelWindowsApp.Run
// (пакет Duxel.Windows.App), каждый кадр перерисовывается в MinesweeperScreen.Render.

using System.Runtime.InteropServices;
using Duxel.App;
using MinesweeperDuxel;
using Duxel.Windows.App;

// Окно фиксированного размера (Resizable=false, без кнопок сворачивания/разворачивания),
// рассчитано под максимальный уровень «Профессионал» (30×16 клеток по 24px + меню + шапка):
// пакет не позволяет менять размер окна после запуска — поле центрируется.
DuxelWindowsApp.Run(new DuxelAppOptions
{
Window = new DuxelWindowOptions
{
    Title = "Сапёр",
    Width = 760,
    Height = 540,
    Resizable = false,
    ShowMinimizeButton = false,
    ShowMaximizeButton = false,
    CenterOnScreen = true,
    VSync = true,
    IconData = Assets.GetIco("icon")
},
Screen = new MinesweeperScreen()
});
