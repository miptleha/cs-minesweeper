using System.Diagnostics;
using AntdUI;
using MinesweeperCore.Abstractions;
using MinesweeperCore.Domain;

namespace MinesweeperAntdUI
{
    /// <summary>
    /// Диалоги на AntdUI.Modal: «Управление», «О программе», «Лучшие результаты», «Введите имя».
    /// AntdUI не умеет отдельные модальные окна — модальные попапы пакета открываются
    /// поверх главного окна (LayeredForm), это идиоматичный для пакета способ.
    /// </summary>
    internal static class Dialogs
    {
        public const string ControlsHelpText =
            "ЛКМ — открыть клетку; повторный ЛКМ по открытой цифре — аккорд (открыть соседей)." + "\n" +
            "ПКМ — метка: флаг → вопрос → пусто." + "\n" +
            "Ctrl+ЛКМ или долгое нажатие (~0,5 с) — то же, что ПКМ.";

        /// <summary>Диалог «Управление».</summary>
        public static void ShowControlsHelp(MainForm owner) =>
            Modal.open(new Modal.Config(owner, "Управление", ControlsHelpText, TType.Info)
            {
                Keyboard = true,
                Width = 420
            });

        /// <summary>Диалог «О программе»: бомба 64×64 + текст + ссылка на GitHub.</summary>
        public static void ShowAbout(MainForm owner)
        {
            var content = new AntdUI.Panel { Size = new Size(360, 150), InnerPadding = new Padding(0) };

            // Иконка бомбы в исходном размере 64×64, без ресемплинга.
            var bomb = new AntdUI.Avatar
            {
                Square = true,
                Round = false,
                ImageFit = TFit.Fill,
                Location = new Point(12, 12),
                Size = new Size(64, 64),
                BorderWidth = 0
            };
            using (var ms = new MemoryStream(Assets.GetPng("bomb")))
            {
                bomb.Image = new Bitmap(ms);
            }

            var title = new AntdUI.Label
            {
                Text = "Сапёр",
                Font = new Font("Segoe UI", 16F, FontStyle.Bold),
                Location = new Point(88, 12),
                AutoSize = true
            };
            var desc = new AntdUI.Label
            {
                Text = "Классическая игра «Сапёр».",
                Location = new Point(88, 48),
                AutoSize = true
            };
            var author = new AntdUI.Label
            {
                Text = "Автор: miptleha.",
                Location = new Point(88, 70),
                AutoSize = true
            };

            // Ссылка-кнопка из пакета.
            var link = new AntdUI.Button
            {
                Text = "Скачать последнюю версию с GitHub",
                IsLink = true,
                Location = new Point(12, 92),
                AutoSize = true,
                BorderWidth = 0
            };
            link.Click += (s, e) =>
                Process.Start(new ProcessStartInfo { FileName = "https://github.com/miptleha/cs-minesweeper", UseShellExecute = true });

            content.Controls.Add(bomb);
            content.Controls.Add(title);
            content.Controls.Add(desc);
            content.Controls.Add(author);
            content.Controls.Add(link);

            Modal.open(new Modal.Config(owner, "О программе", content)
            {
                Keyboard = true, // Esc закрывает
                Width = 420,
                OkText = "OK"
            });
        }

        /// <summary>Диалог «Лучшие результаты»: вкладки AntdUI.Tabs + таблицы AntdUI.Table.</summary>
        public static void ShowRecords(MainForm owner, IRecordStore store)
        {
            var content = new AntdUI.Panel { Size = new Size(380, 230), InnerPadding = new Padding(0) };
            var tabs = new AntdUI.Tabs { Dock = DockStyle.Fill, Type = TabType.Line };
            tabs.Pages.Add(CreateRecordsTab("Новичок", DifficultyLevel.Beginner, store));
            tabs.Pages.Add(CreateRecordsTab("Любитель", DifficultyLevel.Intermediate, store));
            tabs.Pages.Add(CreateRecordsTab("Профессионал", DifficultyLevel.Expert, store));
            content.Controls.Add(tabs);

            Modal.open(new Modal.Config(owner, "Лучшие результаты", content)
            {
                Keyboard = true,
                Width = 420
            });
        }

        private static AntdUI.TabPage CreateRecordsTab(string title, DifficultyLevel level, IRecordStore store)
        {
            var page = new AntdUI.TabPage { Text = title };

            var table = new AntdUI.Table
            {
                Dock = DockStyle.Fill,
                Bordered = true,
                VisibleHeader = true
            };
            table.Columns.Add(new Column("place", "#") { Width = "15%" });
            table.Columns.Add(new Column("name", "Имя") { Width = "50%" });
            table.Columns.Add(new Column("time", "Время") { Width = "35%" });

            // Пустое имя отображается как «Аноним».
            table.DataSource = store.LoadRecords(level)
                .Select((r, i) => new
                {
                    place = (i + 1).ToString(),
                    name = string.IsNullOrWhiteSpace(r.PlayerName) ? "Аноним" : r.PlayerName,
                    time = $"{r.TimeSeconds:F1} сек"
                })
                .ToArray();

            page.Controls.Add(table);
            return page;
        }

        /// <summary>
        /// Диалог ввода имени при новом рекорде. После OK вызывает <paramref name="onOk"/>
        /// с введённым именем и открывает таблицу рекордов.
        /// </summary>
        public static void ShowNamePrompt(MainForm owner, Action<string> onOk)
        {
            var input = new AntdUI.Input { Text = "Игрок" };
            var config = new Modal.Config(owner, "Новый рекорд!", "Введите ваше имя:")
            {
                Keyboard = true,
                Width = 380
            };
            config.SetInput(input);
            config.SetOk("OK");
            config.SetCancel("Отмена");
            config.OnOk = _ =>
            {
                string name = string.IsNullOrWhiteSpace(input.Text) ? "Игрок" : input.Text.Trim();
                onOk(name);
                return true;
            };
            Modal.open(config);
        }
    }
}
