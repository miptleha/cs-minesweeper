using System.Windows;
using Panuon.WPF.UI;

namespace MinesweeperPanuon;

/// <summary>Окно «Управление»: закрывается кнопкой ОК, крестиком и Esc (IsCancel).</summary>
public partial class ControlsWindow : WindowX
{
    public static readonly string HelpText =
        "ЛКМ — открыть клетку; повторный ЛКМ по открытой цифре — аккорд (открыть соседей).\n" +
        "ПКМ — метка: флаг → вопрос → пусто.\n" +
        "Ctrl+ЛКМ или долгое нажатие (~0,5 с) — то же, что ПКМ.";

    public ControlsWindow()
    {
        InitializeComponent();
    }
}
