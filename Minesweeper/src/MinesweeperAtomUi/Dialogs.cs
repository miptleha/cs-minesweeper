using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using System.Linq;
using Avalonia.Media;
using AtomUI.Desktop.Controls;
using MinesweeperCore.Abstractions;
using MinesweeperCore.Domain;
using MinesweeperCore.Engine;
using MinesweeperCore.Infrastructure;
using MinesweeperCore.Records;

// TextBlock/ScrollViewer — компоненты пакета AtomUI (не стандартные Avalonia).
using TextBlock = AtomUI.Desktop.Controls.TextBlock;
using ScrollViewer = AtomUI.Desktop.Controls.ScrollViewer;

namespace MinesweeperAtomUi;

/// <summary>
/// Диалоги на AtomUI.Dialog (модальные): «Управление», «О программе»,
/// «Лучшие результаты» (TabControl пакета), «Введите имя».
/// </summary>
internal static class Dialogs
{
    public const string ControlsHelpText =
        "ЛКМ — открыть клетку; повторный ЛКМ по открытой цифре — аккорд (открыть соседей)." + "\n" +
        "ПКМ — метка: флаг → вопрос → пусто." + "\n" +
        "Ctrl+ЛКМ или долгое нажатие (~0,5 с) — то же, что ПКМ.";

    /// <summary>Диалог «Управление».</summary>
    public static async void ShowControlsHelp(MainWindow owner)
    {
        var content = new TextBlock
        {
            Text = ControlsHelpText,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 420
        };
        await Dialog.ShowDialogModalAsync(
            content, null,
            Options("Управление", 460),
            TopLevel.GetTopLevel(owner)!);
    }

    /// <summary>Диалог «О программе»: бомба 64×64 + текст + ссылка на GitHub.</summary>
    public static async void ShowAbout(MainWindow owner)
    {
        // Иконка бомбы в исходном размере 64×64, без ресемплинга.
        var bomb = new Image
        {
            Source = owner.Images.Get("bomb", 64, 64),
            Width = 64,
            Height = 64
        };

        var text = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock
        {
            Text = "Сапёр",
            FontSize = 18,
            FontWeight = FontWeight.Bold
        });
        text.Children.Add(new TextBlock { Text = "Классическая игра «Сапёр»." });
        text.Children.Add(new TextBlock { Text = "Автор: miptleha." });

        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        head.Children.Add(bomb);
        head.Children.Add(text);

        // Ссылка из пакета AtomUI.
        var link = new HyperLinkButton
        {
            Content = "Скачать последнюю версию с GitHub",
            NavigateUri = new System.Uri("https://github.com/miptleha/cs-minesweeper"),
            Margin = new Thickness(0, 12, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left
        };

        var content = new StackPanel { Margin = new Thickness(16) };
        content.Children.Add(head);
        content.Children.Add(link);

        await Dialog.ShowDialogModalAsync(
            content, null,
            Options("О программе", 420),
            TopLevel.GetTopLevel(owner)!);
    }

    /// <summary>Диалог «Лучшие результаты»: вкладки TabControl пакета.</summary>
    public static async void ShowRecords(MainWindow owner, IRecordStore store)
    {
        var tabs = new AtomUI.Desktop.Controls.TabControl();
        tabs.Items.Add(CreateTab("Новичок", DifficultyLevel.Beginner, store));
        tabs.Items.Add(CreateTab("Любитель", DifficultyLevel.Intermediate, store));
        tabs.Items.Add(CreateTab("Профессионал", DifficultyLevel.Expert, store));

        var content = new StackPanel { Margin = new Thickness(16) };
        content.Children.Add(tabs);

        await Dialog.ShowDialogModalAsync(
            content, null,
            Options("Лучшие результаты", 420),
            TopLevel.GetTopLevel(owner)!);
    }

    private static AtomUI.Desktop.Controls.TabItem CreateTab(string title, DifficultyLevel level, IRecordStore store)
    {
        var page = CreateRecordsTable(store.LoadRecords(level).ToList());

        var scroll = new ScrollViewer { Content = page, MaxHeight = 220 };
        var host = new StackPanel();
        host.Children.Add(scroll);

        return new AtomUI.Desktop.Controls.TabItem
        {
            Header = title,
            Content = host
        };
    }

    /// <summary>Таблица рекордов: Grid с колонками #, Имя, Время (DataGrid в пакете нет).</summary>
    private static Grid CreateRecordsTable(System.Collections.Generic.List<RecordEntry> records)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Parse("30")));
        grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Parse("*")));
        grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Parse("90")));

        void AddRow(int rowIndex, string place, string name, string time, bool header)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            TextBlock Cell(string text, bool bold) => new()
            {
                Text = text,
                FontWeight = bold ? FontWeight.Bold : FontWeight.Normal,
                Margin = new Thickness(4, 2, 4, 2)
            };
            var placeCell = Cell(place, header);
            var nameCell = Cell(name, header);
            var timeCell = Cell(time, header);
            Grid.SetRow(placeCell, rowIndex);
            Grid.SetColumn(placeCell, 0);
            Grid.SetRow(nameCell, rowIndex);
            Grid.SetColumn(nameCell, 1);
            Grid.SetRow(timeCell, rowIndex);
            Grid.SetColumn(timeCell, 2);
            grid.Children.Add(placeCell);
            grid.Children.Add(nameCell);
            grid.Children.Add(timeCell);
        }

        AddRow(0, "#", "Имя", "Время", true);
        for (int i = 0; i < records.Count; i++)
        {
            // Пустое имя отображается как «Аноним».
            string name = string.IsNullOrWhiteSpace(records[i].PlayerName) ? "Аноним" : records[i].PlayerName;
            AddRow(i + 1, (i + 1).ToString(), name, $"{records[i].TimeSeconds:F1} сек", false);
        }

        return grid;
    }

    /// <summary>
    /// Диалог ввода имени при новом рекорде: после OK — переименование записи
    /// и открытие таблицы рекордов.
    /// </summary>
    public static async void ShowNamePrompt(MainWindow owner, IRecordStore store, GameEngine engine)
    {
        var input = new AtomUI.Desktop.Controls.TextBox
        {
            Text = "Игрок",
            PlaceholderText = "Введите ваше имя"
        };

        var content = new StackPanel
        {
            Margin = new Thickness(16),
            Width = 300
        };
        content.Children.Add(new TextBlock { Text = "Введите ваше имя:" });
        content.Children.Add(input);

        var topLevel = TopLevel.GetTopLevel(owner)!;
        var options = new DialogOptions
        {
            Title = "Новый рекорд!",
            HostWidth = 360,
            IsClosable = true,
            IsMaskClosable = false,
            IsMaximizable = false,
            IsMinimizable = false,
            IsResizable = false,
            IsDragMovable = true,
            StandardButtons = new DialogStandardButtons(DialogStandardButton.Ok | DialogStandardButton.Cancel),
            DefaultStandardButton = DialogStandardButton.Ok
        };

        var result = await Dialog.ShowDialogModalAsync(content, null, options, topLevel);
        if (result is DialogCode.Accepted)
        {
            string name = string.IsNullOrWhiteSpace(input.Text) ? "Игрок" : input.Text.Trim();
            engine.PlayerName = name;
            if (store is JsonRecordStore jsonStore)
                jsonStore.RenameRecord(engine.Difficulty, engine.Elapsed.TotalSeconds, name);
            ShowRecords(owner, store);
        }
    }

    private static DialogOptions Options(string title, double width) => new()
    {
        Title = title,
        HostWidth = width,
        IsClosable = true,
        IsMaskClosable = false,
        IsMaximizable = false,
        IsMinimizable = false,
        IsResizable = false,
        IsDragMovable = true
    };
}
