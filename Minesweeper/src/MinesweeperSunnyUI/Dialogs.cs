// Диалоги Records (UITabControl + UIDataGridView), About (UIForm).
using System.Diagnostics;
using MinesweeperCore.Abstractions;
using MinesweeperCore.Domain;
using Sunny.UI;

namespace MinesweeperSunnyUI;

/// <summary>Окно таблицы рекордов: вкладки UITabControl, в каждой — UIDataGridView.</summary>
internal class RecordsForm : UIForm
{
    public RecordsForm(IRecordStore recordStore)
    {
        Text = "Лучшие результаты";
        Resizable = false;
        MaximizeBox = false;
        MinimizeBox = false;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;

        float scale = DeviceDpi / 96f;
        ClientSize = new Size((int)(380 * scale), (int)(280 * scale));

        // Вкладки из пакета SunnyUI.
        var tabControl = new UITabControl { Dock = DockStyle.Fill, Margin = new Padding(0) };
        tabControl.TabPages.Add(CreateTab("Новичок", DifficultyLevel.Beginner, recordStore));
        tabControl.TabPages.Add(CreateTab("Любитель", DifficultyLevel.Intermediate, recordStore));
        tabControl.TabPages.Add(CreateTab("Профессионал", DifficultyLevel.Expert, recordStore));

        Controls.Add(tabControl);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        // Esc закрывает окно.
        if (keyData == Keys.Escape)
        {
            Close();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private TabPage CreateTab(string title, DifficultyLevel level, IRecordStore store)
    {
        var page = new TabPage(title);

        // Таблица из пакета SunnyUI.
        var grid = new UIDataGridView
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        };
        grid.Columns.Add("Place", "#");
        grid.Columns.Add("Name", "Имя");
        grid.Columns.Add("Time", "Время");

        var records = store.LoadRecords(level).ToList();
        for (int i = 0; i < records.Count; i++)
        {
            string name = string.IsNullOrWhiteSpace(records[i].PlayerName)
                ? "«Аноним»"
                : records[i].PlayerName;
            grid.Rows.Add((i + 1).ToString(), name,
                records[i].TimeSeconds.ToString("F1") + " сек");
        }

        page.Controls.Add(grid);
        return page;
    }
}

/// <summary>Окно «О программе»: бомба 64×64 (без ресемплинга), заголовок, ссылка на GitHub.</summary>
internal class AboutForm : UIForm
{
    public AboutForm()
    {
        Text = "О программе";
        Resizable = false;
        MaximizeBox = false;
        MinimizeBox = false;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        EscClose = true; // Esc закрывает окно (встроено в UIBaseForm).

        float scale = DeviceDpi / 96f;
        ClientSize = new Size((int)(360 * scale), (int)(210 * scale));

        // Бомба в исходном размере 64×64 — без ресемплинга.
        var bombBox = new PictureBox
        {
            Image = Image.FromStream(new MemoryStream(Assets.GetPng("bomb"))),
            SizeMode = PictureBoxSizeMode.Zoom,
            Size = new Size((int)(64 * scale), (int)(64 * scale)),
            Location = new Point((int)(20 * scale), (int)(20 * scale)),
        };

        var titleLabel = new UILabel
        {
            Text = "Сапёр",
            Font = new Font("Segoe UI", 16F, FontStyle.Bold),
            Location = new Point((int)(100 * scale), (int)(20 * scale)),
            AutoSize = true,
        };
        var descLabel = new UILabel
        {
            Text = "Классическая игра «Сапёр».",
            Location = new Point((int)(100 * scale), (int)(58 * scale)),
            AutoSize = true,
        };
        var authorLabel = new UILabel
        {
            Text = "Автор: miptleha.",
            Location = new Point((int)(100 * scale), (int)(80 * scale)),
            AutoSize = true,
        };

        var linkLabel = new LinkLabel
        {
            Text = "Скачать последнюю версию с GitHub",
            Location = new Point((int)(20 * scale), (int)(130 * scale)),
            AutoSize = true,
        };
        linkLabel.LinkClicked += (s, e) =>
            Process.Start(new ProcessStartInfo
            {
                FileName = "https://github.com/miptleha/cs-minesweeper",
                UseShellExecute = true,
            });

        var okButton = new UIButton
        {
            Text = "OK",
            Location = new Point((int)(260 * scale), (int)(160 * scale)),
            Size = new Size((int)(80 * scale), (int)(32 * scale)),
        };
        okButton.Click += (s, e) => Close();

        Controls.AddRange(new Control[] { bombBox, titleLabel, descLabel, authorLabel, linkLabel, okButton });
    }
}
