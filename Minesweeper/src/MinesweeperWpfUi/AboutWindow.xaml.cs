using System.Diagnostics;
using System.Windows.Navigation;
using Wpf.Ui.Controls;

namespace MinesweeperWpfUi;

/// <summary>
/// Окно «О программе» (FluentWindow пакета WPF-UI).
/// </summary>
public partial class AboutWindow : FluentWindow
{
    public AboutWindow()
    {
        InitializeComponent();
        // Обнуляем минимумы FluentWindow — иначе снизу после кнопки ОК остаётся лишняя высота.
        MinWidth = 0;
        MinHeight = 0;
    }

    private void OnHyperlinkRequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        e.Handled = true;
    }
}
