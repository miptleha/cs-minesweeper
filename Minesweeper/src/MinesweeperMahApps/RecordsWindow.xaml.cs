using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MahApps.Metro.Controls;
using MinesweeperCore.Abstractions;
using MinesweeperCore.Domain;

namespace MinesweeperMahApps;

/// <summary>
/// Окно «Лучшие результаты» (MetroWindow): вкладки уровней, таблица топ-5.
/// </summary>
public partial class RecordsWindow : MetroWindow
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
