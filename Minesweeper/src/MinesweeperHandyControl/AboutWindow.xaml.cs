using System.Windows;
using System.Windows.Navigation;

namespace MinesweeperHandyControl;

/// <summary>
/// Окно «О программе».
/// </summary>
public partial class AboutWindow : HandyControl.Controls.Window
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
