using MinesweeperCore.Abstractions;
using MinesweeperCore.Domain;
using Siticone.Desktop.UI.WinForms;

namespace MinesweeperSiticone;

/// <summary>
/// Окно «Лучшие результаты»: SiticoneTabControl (вкладки)
/// + SiticoneDataGridView (таблица топ-5). Модальное (ShowDialog).
/// </summary>
internal class RecordsForm : Form
{
    public RecordsForm(IRecordStore recordStore)
    {
        Text = "Лучшие результаты";

        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        float scale = DeviceDpi / 96f;
        ClientSize = new Size((int)(360 * scale), (int)(260 * scale));
        ShowInTaskbar = false;

        // Вкладки и таблица — компоненты пакета.
        var tabControl = new SiticoneTabControl { Dock = DockStyle.Fill };
        tabControl.TabPages.Add(CreateTab("Новичок", DifficultyLevel.Beginner, recordStore, scale));
        tabControl.TabPages.Add(CreateTab("Любитель", DifficultyLevel.Intermediate, recordStore, scale));
        tabControl.TabPages.Add(CreateTab("Профессионал", DifficultyLevel.Expert, recordStore, scale));

        Controls.Add(tabControl);
        Font = new Font("Segoe UI", 9F);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape)
        {
            Close();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private TabPage CreateTab(string title, DifficultyLevel level, IRecordStore store, float scale)
    {
        var page = new TabPage(title);

        // Таблица пакета (SiticoneDataGridView).
        var grid = new SiticoneDataGridView
        {
            Dock = DockStyle.Fill,
            AutoGenerateColumns = false,
            ReadOnly = true,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            BorderStyle = BorderStyle.None
        };

        grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = "#",
            Width = (int)(50 * scale),
            ReadOnly = true
        });
        grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = "Имя",
            Width = (int)(150 * scale),
            ReadOnly = true
        });
        grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = "Время",
            Width = (int)(80 * scale),
            ReadOnly = true
        });

        foreach (var (index, record) in store.LoadRecords(level).ToList().Select((r, i) => (i, r)))
        {
            string name = string.IsNullOrWhiteSpace(record.PlayerName) ? "Аноним" : record.PlayerName;
            grid.Rows.Add((index + 1).ToString(), name, $"{record.TimeSeconds:F1} сек");
        }

        page.Controls.Add(grid);
        return page;
    }
}
