using Microsoft.UI.Xaml;

namespace MinesweeperMaui.WinUI;

/// <summary>
/// Windows-голова MAUI (WinUI 3). Код-фёрст: App.xaml удалён, потому что
/// XAML-компилятор WinUI не работает вне Windows (нативные P/Invoke).
/// </summary>
public class App : MauiWinUIApplication
{
    public App()
    {
    }

    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();
}
