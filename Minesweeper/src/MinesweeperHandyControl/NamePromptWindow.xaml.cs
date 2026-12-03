using System.Windows;

namespace MinesweeperHandyControl;

/// <summary>
/// Диалог ввода имени игрока при достижении рекорда (окно пакета handy:Window).
/// </summary>
public partial class NamePromptWindow : HandyControl.Controls.Window
{
    public string PlayerName { get; private set; } = "Игрок";

    public NamePromptWindow()
    {
        InitializeComponent();
    }

    private void OnOkClick(object sender, RoutedEventArgs e)
    {
        PlayerName = string.IsNullOrWhiteSpace(NameBox.Text) ? "Аноним" : NameBox.Text.Trim();
        DialogResult = true;
    }
}
