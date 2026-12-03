using System.Windows;
using Panuon.WPF.UI;

namespace MinesweeperPanuon;

/// <summary>
/// Диалог ввода имени игрока при достижении рекорда (окно пакета WindowX).
/// </summary>
public partial class NamePromptWindow : WindowX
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
