using Microsoft.UI.Xaml;

namespace MinesweeperMaui.WinUI;

/// <summary>
/// Точка входа Windows-головы MAUI.
/// Стандартный App.xaml сгенерировал бы Main через XAML-компилятор WinUI,
/// но он требует Windows (нативные вызовы), поэтому точка входа задана явно —
/// код эквивалентен шаблонному App.xaml.g.cs.
/// </summary>
public static class Program
{
    [System.STAThread]
    public static void Main(string[] args)
    {
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Microsoft.UI.Xaml.Application.Start((p) => { _ = new App(); });
    }
}
