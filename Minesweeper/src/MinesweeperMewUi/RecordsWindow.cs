using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MinesweeperCore.Abstractions;
using MinesweeperCore.Domain;
using MinesweeperCore.Records;

namespace MinesweeperMewUi;

/// <summary>
/// Окно «Лучшие результаты» (роль Records): TabControl+TabItem пакета,
/// в каждой вкладке — GridView с колонками #, Имя, Время. Модальное
/// (Window.ShowDialog(owner)), Esc закрывает.
/// </summary>
public static class RecordsWindow
{
    public static Window Create(IRecordStore store, Window owner)
    {
        var window = new Window()
            .Title("Лучшие результаты")
            .Fixed(360, 240)
            .StartCenterOwner()
            .CanMinimize(false)
            .CanMaximize(false)
            .ShowInTaskbar(false);

        var tabs = new TabControl { TabPlacement = TabPlacement.Top };
        tabs.AddTab(CreateTab("Новичок", DifficultyLevel.Beginner, store));
        tabs.AddTab(CreateTab("Любитель", DifficultyLevel.Intermediate, store));
        tabs.AddTab(CreateTab("Профессионал", DifficultyLevel.Expert, store));

        window.Content = tabs;

        // Esc закрывает окно (docs/04 §Records).
        window.KeyDown += e =>
        {
            if (e.Key == Key.Escape)
                window.Close();
        };

        return window;
    }

    private static TabItem CreateTab(string title, DifficultyLevel level, IRecordStore store)
    {
        var rows = store.LoadRecords(level)
            .Select((r, i) => new RecordRow(i + 1, r))
            .ToList();

        var grid = new GridView();
        grid.AddColumn<RecordRow>("#", 40, _ => new TextBlock { Text = string.Empty },
            (el, r, _, _) => { if (el is TextBlock tb) tb.Text = r.Place.ToString(); });
        grid.AddColumn<RecordRow>("Имя", 160, _ => new TextBlock { Text = string.Empty },
            (el, r, _, _) => { if (el is TextBlock tb) tb.Text = string.IsNullOrWhiteSpace(r.Name) ? "Аноним" : r.Name; });
        grid.AddColumn<RecordRow>("Время", 90, _ => new TextBlock { Text = string.Empty },
            (el, r, _, _) => { if (el is TextBlock tb) tb.Text = $"{r.Time:F1} сек"; });
        grid.ItemsSource(rows);

        return new TabItem { HeaderText = title, Content = grid };
    }

    private sealed record RecordRow(int Place, RecordEntry Entry)
    {
        public string Name => Entry.PlayerName;
        public double Time => Entry.TimeSeconds;
    }
}
