using System.Windows;
using Wpf.Ui.Controls;

namespace MinesweeperWpfUi;

/// <summary>
/// Диалог ввода имени игрока при достижении рекорда (FluentWindow пакета WPF-UI).
/// </summary>
public partial class NamePromptWindow : FluentWindow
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
