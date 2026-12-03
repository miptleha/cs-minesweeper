using System.Windows;
using MahApps.Metro.Controls;

namespace MinesweeperMahApps;

/// <summary>
/// Диалог ввода имени игрока при достижении рекорда (MetroWindow).
/// </summary>
public partial class NamePromptWindow : MetroWindow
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
