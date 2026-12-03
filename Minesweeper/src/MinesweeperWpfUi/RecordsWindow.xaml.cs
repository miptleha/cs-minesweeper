using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using MinesweeperCore.Abstractions;
using MinesweeperCore.Domain;
using Wpf.Ui.Controls;

namespace MinesweeperWpfUi;

/// <summary>
/// Окно «Лучшие результаты» (FluentWindow пакета WPF-UI): вкладки уровней, таблица топ-5.
/// </summary>
public partial class RecordsWindow : FluentWindow
{
    private sealed class RecordDisplay
    {
        public int Rank { get; set; }
        public string PlayerName { get; set; } = "Аноним";
        public string TimeDisplay { get; set; } = string.Empty;
    }

    public RecordsWindow(IRecordStore store)
    {
        InitializeComponent();
        // FluentWindow задаёт большие MinWidth/MinHeight — при фиксированной высоте
        // окна это даёт вертикальную прокрутку таблицы. Подгоняем окно под содержимое.
        MinWidth = 0;
        MinHeight = 0;
        SizeToContent = SizeToContent.Height;
        LoadTab(DifficultyLevel.Beginner, BeginnerList, store);
        LoadTab(DifficultyLevel.Intermediate, IntermediateList, store);
        LoadTab(DifficultyLevel.Expert, ExpertList, store);
    }

    private void LoadTab(DifficultyLevel level, DataGrid list, IRecordStore store)
    {
        var records = store.LoadRecords(level).ToList();
        var display = new ObservableCollection<RecordDisplay>();
        for (int i = 0; i < records.Count; i++)
        {
            display.Add(new RecordDisplay
            {
                Rank = i + 1,
                PlayerName = string.IsNullOrWhiteSpace(records[i].PlayerName) ? "Аноним" : records[i].PlayerName,
                TimeDisplay = $"{records[i].TimeSeconds:F1} сек"
            });
        }
        list.ItemsSource = display;
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
            Close();
    }
}
