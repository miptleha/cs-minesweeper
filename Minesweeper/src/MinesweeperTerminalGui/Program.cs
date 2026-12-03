// Точка входа Terminal.Gui v2: instance-lifecycle (Application.Create().Run[T]()).
using Terminal.Gui.App;
using Terminal.Gui.Configuration;
using Terminal.Gui.ViewBase;
using MinesweeperTerminalGui;

ThemeManager.Theme = "TurboPascal 5";

using IApplication app = Application.Create();

// В v2 Create() только создаёт контекст — обязательна инициализация до Run.
app.Init();

// Главное окно создаётся вручную: к нему подключается секундный таймер.
var main = new MainWindow();

// Таймер: раз в секунду обновляем LED-таймер, пока окно работает.
object? timeout = app.AddTimeout(TimeSpan.FromSeconds(1), () =>
{
    main.OnTick();
    app.LayoutAndDraw(false);
    return true; // повторять
});

app.Run(main);
if (timeout is not null)
{
    app.RemoveTimeout(timeout);
}
