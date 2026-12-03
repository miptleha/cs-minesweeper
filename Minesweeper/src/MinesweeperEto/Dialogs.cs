using Eto.Drawing;
using Eto.Forms;
using MinesweeperCore.Abstractions;
using MinesweeperCore.Domain;
using MinesweeperCore.Records;

namespace MinesweeperEto
{
    /// <summary>
    /// Диалоги Eto: «Управление» (MessageBox), «О программе», «Лучшие результаты»
    /// (TabControl + GridView), «Введите имя» — модальные Dialog.
    /// </summary>
    internal static class Dialogs
    {
        public const string ControlsHelpText =
            "ЛКМ — открыть клетку; повторный ЛКМ по открытой цифре — аккорд (открыть соседей)." + "\n" +
            "ПКМ — метка: флаг → вопрос → пусто." + "\n" +
            "Ctrl+ЛКМ или долгое нажатие (~0,5 с) — то же, что ПКМ.";

        public static void ShowControlsHelp(MainForm owner) =>
            MessageBox.Show(owner, ControlsHelpText, "Управление", MessageBoxType.Information);

        /// <summary>Диалог «О программе»: бомба 64×64, текст, ссылка на GitHub.</summary>
        public static void ShowAbout(MainForm owner, EtoAssets assets)
        {
            // Иконка бомбы в исходном размере 64×64, без ресемплинга.
            var bomb = new ImageView { Image = assets.Get("bomb", 64, 64) };

            var link = new LinkButton { Text = "Скачать последнюю версию с GitHub" };
            link.Click += (s, e) =>
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "https://github.com/miptleha/cs-minesweeper",
                    UseShellExecute = true
                });

            var layout = new DynamicLayout { DefaultSpacing = new Size(4, 4), Padding = 12 };
            layout.BeginHorizontal();
            layout.Add(bomb);
            layout.BeginVertical(spacing: new Size(4, 4));
            layout.Add(new Label { Text = "Сапёр", Font = new Font(SystemFonts.Label().Family, 16, FontStyle.Bold) });
            layout.Add(new Label { Text = "Классическая игра «Сапёр»." });
            layout.Add(new Label { Text = "Автор: miptleha." });
            layout.EndVertical();
            layout.EndHorizontal();
            layout.Add(new Panel { Height = 8 });
            layout.Add(link);
            layout.Add(null);

            var dialog = new Dialog
            {
                Title = "О программе",
                Content = layout,
                //ClientSize = new Size(360, 190),
                Resizable = false
            };
            dialog.KeyDown += (s, e) =>
            {
                if (e.Key == Keys.Escape)
                    dialog.Close();
            };
            dialog.ShowModal(owner);
        }

        /// <summary>Диалог «Лучшие результаты»: вкладки TabControl с таблицами GridView.</summary>
        public static void ShowRecords(MainForm owner, IRecordStore store)
        {
            var tabs = new TabControl();
            tabs.Pages.Add(CreateTab("Новичок", DifficultyLevel.Beginner, store));
            tabs.Pages.Add(CreateTab("Любитель", DifficultyLevel.Intermediate, store));
            tabs.Pages.Add(CreateTab("Профессионал", DifficultyLevel.Expert, store));

            var dialog = new Dialog
            {
                Title = "Лучшие результаты",
                Content = tabs,
                ClientSize = new Size(360, 240),
                Resizable = false
            };
            dialog.KeyDown += (s, e) =>
            {
                if (e.Key == Keys.Escape)
                    dialog.Close();
            };
            dialog.ShowModal(owner);
        }

        private static TabPage CreateTab(string title, DifficultyLevel level, IRecordStore store)
        {
            // Пустое имя отображается как «Аноним».
            var rows = store.LoadRecords(level)
                .Select((r, i) => new RecordRow((i + 1).ToString(),
                    string.IsNullOrWhiteSpace(r.PlayerName) ? "Аноним" : r.PlayerName,
                    $"{r.TimeSeconds:F1} сек"))
                .ToList();

            var grid = new GridView
            {
                DataStore = rows,
                Columns =
                {
                    new GridColumn { HeaderText = "#", DataCell = new TextBoxCell("Place"), Width = 40 },
                    new GridColumn { HeaderText = "Имя", DataCell = new TextBoxCell("Name"), Width = 180 },
                    new GridColumn { HeaderText = "Время", DataCell = new TextBoxCell("Time"), Width = 90 }
                }
            };

            return new TabPage(grid) { Text = title };
        }

        /// <summary>Диалог ввода имени при новом рекорде; null — отмена.</summary>
        public static string? ShowNamePrompt(MainForm owner)
        {
            var textBox = new TextBox { Text = "Игрок" };
            string? result = null;

            var layout = new DynamicLayout { DefaultSpacing = new Size(4, 4), Padding = 12 };
            layout.Add(new Label { Text = "Введите ваше имя:" });
            layout.Add(textBox, true);
            layout.Add(new Panel { Height = 8 });
            layout.BeginHorizontal();
            layout.Add(null, true);
            var cancelButton = new Button { Text = "Отмена" };
            var okButton = new Button { Text = "OK" };
            layout.Add(cancelButton);
            layout.Add(okButton);
            layout.EndHorizontal();

            var dialog = new Dialog
            {
                Title = "Новый рекорд!",
                Content = layout,
                // Без явного ClientSize — иначе окно дважды масштабируется.
                Resizable = false
            };

            okButton.Click += (s, e) =>
            {
                result = string.IsNullOrWhiteSpace(textBox.Text) ? "Игрок" : textBox.Text.Trim();
                dialog.Close();
            };
            cancelButton.Click += (s, e) => dialog.Close();
            dialog.KeyDown += (s, e) =>
            {
                if (e.Key == Keys.Escape)
                    dialog.Close();
            };

            dialog.ShowModal(owner);
            return result;
        }

        /// <summary>Строка таблицы рекордов.</summary>
        private sealed record RecordRow(string Place, string Name, string Time);
    }
}
