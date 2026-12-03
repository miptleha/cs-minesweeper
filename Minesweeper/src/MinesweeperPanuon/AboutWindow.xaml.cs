using System.Windows;
using System.Windows.Navigation;
using Panuon.WPF.UI;

namespace MinesweeperPanuon;

/// <summary>
/// Окно «О программе» (окно пакета WindowX, модальное).
/// </summary>
public partial class AboutWindow : WindowX
{
    public AboutWindow()
    {
        InitializeComponent();
    }

    private void OnHyperlinkRequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = e.Uri.AbsoluteUri,
            UseShellExecute = true
        });
        e.Handled = true;
    }
}
