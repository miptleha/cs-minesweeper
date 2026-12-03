using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using MinesweeperCore.Abstractions;
using MinesweeperCore.Domain;
using MinesweeperCore.Records;

namespace MinesweeperMaui;

/// <summary>
/// Диалоги MAUI: «Управление» (DisplayAlert), «О программе», «Лучшие результаты»
/// (TabbedPage с вкладками уровней), «Введите имя» — отдельные окна Window
/// (модальных окон в MAUI нет; окно поверх главного — стандартный способ).
/// </summary>
internal static class Dialogs
{
    public const string ControlsHelpText =
        "ЛКМ — открыть клетку; повторный ЛКМ по открытой цифре — аккорд (открыть соседей)." + "\n" +
        "ПКМ — метка: флаг → вопрос → пусто." + "\n" +
        "Ctrl+ЛКМ или долгое нажатие (~0,5 с) — то же, что ПКМ.";

    /// <summary>Диалог «Управление» — DisplayAlert пакета.</summary>
    public static void ShowControlsHelp(MainPage owner) =>
        _ = ShowControlsHelpAsync();

    private static async Task ShowControlsHelpAsync()
    {
        var page = Application.Current?.Windows.Count > 0 ? Application.Current?.Windows[0].Page : null;
        if (page != null)
            await page.DisplayAlertAsync("Управление", ControlsHelpText, "OK");
    }

    /// <summary>Диалог «О программе»: бомба 64×64, текст, ссылка на GitHub.</summary>
    public static void ShowAbout(MainPage owner, MauiAssets assets)
    {
        var bomb = new Image { Source = MauiAssets.Source("bomb"), WidthRequest = 64, HeightRequest = 64, Aspect = Aspect.Fill };

        var link = new Label
        {
            Text = "Скачать последнюю версию с GitHub",
            TextColor = Microsoft.Maui.Graphics.Colors.Blue,
            TextDecorations = TextDecorations.Underline,
        };
        var tap = new TapGestureRecognizer();
        tap.Tapped += async (s, e) => await Launcher.OpenAsync("https://github.com/miptleha/cs-minesweeper");
        link.GestureRecognizers.Add(tap);

        var ok = new Button { Text = "OK", HorizontalOptions = LayoutOptions.End };
        var page = new ContentPage
        {
            Title = "О программе",
            Content = new VerticalStackLayout
            {
                Padding = 12,
                Spacing = 8,
                Children =
                {
                    new HorizontalStackLayout
                    {
                        Spacing = 12,
                        Children =
                        {
                            bomb,
                            new VerticalStackLayout
                            {
                                Spacing = 4,
                                VerticalOptions = LayoutOptions.Center,
                                Children =
                                {
                                    new Label { Text = "Сапёр", FontSize = 20, FontAttributes = FontAttributes.Bold },
                                    new Label { Text = "Классическая игра «Сапёр»." },
                                    new Label { Text = "Автор: miptleha." },
                                },
                            },
                        },
                    },
                    link,
                    ok,
                },
            },
        };

        var window = new Window(page) { Title = "О программе", Width = 380, Height = 240 };
        ok.Clicked += (s, e) => Application.Current?.CloseWindow(window);
        Application.Current?.OpenWindow(window);
    }

    /// <summary>Диалог «Лучшие результаты»: вкладки TabbedPage с таблицами.</summary>
    public static void ShowRecords(MainPage owner, IRecordStore store)
    {
        var tabs = new TabbedPage { Title = "Лучшие результаты" };
        tabs.Children.Add(CreateTab("Новичок", DifficultyLevel.Beginner, store));
        tabs.Children.Add(CreateTab("Любитель", DifficultyLevel.Intermediate, store));
        tabs.Children.Add(CreateTab("Профессионал", DifficultyLevel.Expert, store));

        var window = new Window(tabs) { Title = "Лучшие результаты", Width = 380, Height = 260 };
        Application.Current?.OpenWindow(window);
    }

    private static RowDefinitionCollection BuildRowDefinitions(int count)
    {
        var defs = new RowDefinitionCollection();
        for (int i = 0; i < count; i++)
            defs.Add(new RowDefinition(28));
        return defs;
    }

    private static Page CreateTab(string title, DifficultyLevel level, IRecordStore store)
    {
        // Пустое имя отображается как «Аноним».
        var rows = store.LoadRecords(level)
            .Select((r, i) => (Place: (i + 1).ToString(),
                Name: string.IsNullOrWhiteSpace(r.PlayerName) ? "Аноним" : r.PlayerName,
                Time: $"{r.TimeSeconds:F1} сек"))
            .ToList();

        var grid = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(40), new ColumnDefinition(GridLength.Star), new ColumnDefinition(90) },
            RowDefinitions = BuildRowDefinitions(rows.Count + 1),
            Padding = new Thickness(8, 8),
        };

        void AddCell(string text, int row, int col, bool bold = false)
        {
            var label = new Label { Text = text, FontAttributes = bold ? FontAttributes.Bold : FontAttributes.None, VerticalOptions = LayoutOptions.Center };
            grid.Add(label, col, row);
        }

        AddCell("#", 0, 0, bold: true);
        AddCell("Имя", 0, 1, bold: true);
        AddCell("Время", 0, 2, bold: true);
        for (int i = 0; i < rows.Count; i++)
        {
            AddCell(rows[i].Place, i + 1, 0);
            AddCell(rows[i].Name, i + 1, 1);
            AddCell(rows[i].Time, i + 1, 2);
        }

        return new ContentPage { Title = title, Content = grid };
    }

    /// <summary>Диалог ввода имени при новом рекорде; null — отмена.</summary>
    public static string? ShowNamePrompt(MainPage owner)
    {
        string? result = null;

        var textBox = new Entry { Text = "Игрок" };
        var ok = new Button { Text = "OK" };
        var cancel = new Button { Text = "Отмена" };

        var page = new ContentPage
        {
            Title = "Новый рекорд!",
            Content = new VerticalStackLayout
            {
                Padding = 12,
                Spacing = 8,
                Children =
                {
                    new Label { Text = "Введите ваше имя:" },
                    textBox,
                    new HorizontalStackLayout { Spacing = 8, HorizontalOptions = LayoutOptions.End, Children = { cancel, ok } },
                },
            },
        };

        var window = new Window(page) { Title = "Новый рекорд!", Width = 300, Height = 160 };
        ok.Clicked += (s, e) =>
        {
            result = string.IsNullOrWhiteSpace(textBox.Text) ? "Игрок" : textBox.Text.Trim();
            Application.Current?.CloseWindow(window);
        };
        cancel.Clicked += (s, e) => Application.Current?.CloseWindow(window);
        Application.Current?.OpenWindow(window);
        return result;
    }
}
