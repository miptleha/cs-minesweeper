using CoreWindowsWrapper;
using MinesweeperCore.Abstractions;
using MinesweeperCore.Domain;
using MinesweeperCore.Records;

namespace MinesweeperCoreWindows
{
    /// <summary>Модальный диалог «Лучшие результаты»: вкладки-кнопки + NativeListView.</summary>
    internal class RecordsWindow : NativeChildWindow
    {
        private const int WindowWidth = 380;
        private const int WindowHeight = 280;

        private readonly IRecordStore _store;
        private readonly NativeListView _listView = new();
        private readonly NativeButton[] _tabButtons = new NativeButton[3];
        private static readonly (string Title, DifficultyLevel Level)[] Tabs =
        {
            ("Новичок", DifficultyLevel.Beginner),
            ("Любитель", DifficultyLevel.Intermediate),
            ("Профессионал", DifficultyLevel.Expert)
        };

        public RecordsWindow(IRecordStore store, NativeWindow? parent = null) : base(parent ?? throw new ArgumentNullException(nameof(parent)))
        {
            _store = store;
            Text = "Лучшие результаты";
            Width = WindowWidth;
            Height = WindowHeight;

            for (int i = 0; i < Tabs.Length; i++)
            {
                int index = i;
                var button = new NativeButton
                {
                    Text = Tabs[i].Title,
                    Left = 10 + i * 120,
                    Top = 10,
                    Width = 115,
                    Height = 28
                };
                button.Clicked += (_, _) => ShowTab(index);
                _tabButtons[i] = button;
                Controls.Add(button);
            }

            _listView.Left = 10;
            _listView.Top = 45;
            _listView.Width = WindowWidth - 30;
            _listView.Height = WindowHeight - 95;
            Controls.Add(_listView);

            var closeButton = new NativeButton { Text = "OK", Left = WindowWidth - 100, Top = WindowHeight - 45, Width = 80, Height = 28 };
            closeButton.Clicked += (_, _) => Close();
            Controls.Add(closeButton);

            KeyDown += OnKeyDown;
        }

        private void OnKeyDown(object? sender, NativeKeyEventArgs e)
        {
            // Esc закрывает окно (VK_ESCAPE = 0x1B).
            if (e.VirtalKey == 0x1B)
                Close();
        }

        public void ShowTab(int index)
        {
            _listView.Clear();
            _listView.InsertColumn(new ListViewColumn { Text = "#", Cx = 40, SubItemIndex = 0 });
            _listView.InsertColumn(new ListViewColumn { Text = "Имя", Cx = 170, SubItemIndex = 1 });
            _listView.InsertColumn(new ListViewColumn { Text = "Время", Cx = 100, SubItemIndex = 2 });

            var records = _store.LoadRecords(Tabs[index].Level).ToList();
            for (int i = 0; i < records.Count; i++)
            {
                // Пустое имя отображается как «Аноним».
                string name = string.IsNullOrWhiteSpace(records[i].PlayerName) ? "Аноним" : records[i].PlayerName;
                int itemIndex = _listView.InsertItem(new ListViewItem { Text = (i + 1).ToString() });
                _listView.SetItemText(itemIndex, 1, name);
                _listView.SetItemText(itemIndex, 2, $"{records[i].TimeSeconds:F1} сек");
            }
        }

        public void ShowRecords(NativeWindow parent)
        {
            ShowTab(0);
            base.ShowModal(parent);
        }
    }

    /// <summary>Модальный диалог «О программе»: бомба 64×64, текст, ссылка на GitHub.</summary>
    internal class AboutWindow : NativeChildWindow
    {
        public AboutWindow() : base(null!)
        {
            Text = "О программе";
            Width = 350;
            Height = 200;

            // Иконка бомбы в исходном размере 64×64 (без ресемплинга):
            // NativeBitmap пакета читает картинку из файла — извлекаем встроенный ассет во временный файл.
            string bombPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "minesweeper_corewindows_bomb.png");
            try
            {
                System.IO.File.WriteAllBytes(bombPath, Assets.GetPng("bomb"));
                var bomb = new NativeBitmap { BitMap = bombPath, Left = 16, Top = 16, Width = 64, Height = 64 };
                Controls.Add(bomb);
            }
            catch
            {
                // картинка не критична для диалога
            }

            var title = new NativeLabel { Text = "Сапёр", Left = 96, Top = 16, Width = 240, Height = 32 };
            var description = new NativeLabel { Text = "Классическая игра «Сапёр».", Left = 96, Top = 52, Width = 240, Height = 20 };
            var author = new NativeLabel { Text = "Автор: miptleha.", Left = 96, Top = 72, Width = 240, Height = 20 };
            Controls.Add(title);
            Controls.Add(description);
            Controls.Add(author);

            // Ссылка из пакета.
            var link = new NativeLink { Text = "Скачать последнюю версию с GitHub", Left = 16, Top = 110, Width = 300, Height = 20 };
            link.LinkClicked += (_, _) =>
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "https://github.com/miptleha/cs-minesweeper",
                    UseShellExecute = true
                });
            Controls.Add(link);

            var okButton = new NativeButton { Text = "OK", Left = 250, Top = 150, Width = 80, Height = 28 };
            okButton.Clicked += (_, _) => Close();
            Controls.Add(okButton);

            KeyDown += OnKeyDown;
        }

        private void OnKeyDown(object? sender, NativeKeyEventArgs e)
        {
            if (e.VirtalKey == 0x1B) // Esc
                Close();
        }
    }

    /// <summary>Модальный диалог ввода имени при новом рекорде.</summary>
    internal class NamePromptWindow : NativeChildWindow
    {
        private readonly NativeTextBox _textBox = new() { Text = "Игрок" };

        public bool ResultOk { get; private set; }
        public string PlayerName { get; private set; } = "Игрок";

        public NamePromptWindow() : base(null!)
        {
            Text = "Новый рекорд!";
            Width = 280;
            Height = 140;

            var label = new NativeLabel { Text = "Введите ваше имя:", Left = 16, Top = 14, Width = 240, Height = 20 };
            _textBox.Left = 16;
            _textBox.Top = 40;
            _textBox.Width = 240;
            _textBox.Height = 24;
            Controls.Add(label);
            Controls.Add(_textBox);

            var okButton = new NativeButton { Text = "OK", Left = 180, Top = 80, Width = 80, Height = 28 };
            okButton.Clicked += (_, _) =>
            {
                ResultOk = true;
                PlayerName = string.IsNullOrWhiteSpace(_textBox.Text) ? "Игрок" : _textBox.Text.Trim();
                Close();
            };
            Controls.Add(okButton);

            var cancelButton = new NativeButton { Text = "Отмена", Left = 96, Top = 80, Width = 80, Height = 28 };
            cancelButton.Clicked += (_, _) => Close();
            Controls.Add(cancelButton);

            KeyDown += OnKeyDown;
        }

        private void OnKeyDown(object? sender, NativeKeyEventArgs e)
        {
            if (e.VirtalKey == 0x1B) // Esc
                Close();
        }
    }
}
