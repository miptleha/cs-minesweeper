using System.Windows;

namespace MinesweeperExtendedToolkit;

/// <summary>
/// Диалог ввода имени игрока при достижении рекорда.
/// </summary>
public partial class NamePromptWindow : Window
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
