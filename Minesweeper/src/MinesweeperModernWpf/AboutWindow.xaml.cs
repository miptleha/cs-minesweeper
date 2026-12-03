using System;
using System.Windows;
using System.Windows.Media.Imaging;

namespace MinesweeperModernWpf;

/// <summary>
/// Окно «О программе».
/// </summary>
public partial class AboutWindow : Window
{
    /// <summary>Мина 64×64 без ресемплинга — для привязки в XAML.</summary>
    public BitmapSource BombImage { get; } = WpfAssets.GetPng("bomb");

    public AboutWindow()
    {
        InitializeComponent();
    }

    private void OnOkClick(object sender, RoutedEventArgs e) => Close();
}
