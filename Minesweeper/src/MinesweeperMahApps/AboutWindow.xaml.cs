using System.Windows;
using System.Windows.Navigation;
using MahApps.Metro.Controls;

namespace MinesweeperMahApps;

/// <summary>
/// Окно «О программе» (MetroWindow).
/// </summary>
public partial class AboutWindow : MetroWindow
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
