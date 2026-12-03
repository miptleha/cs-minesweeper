using Krypton.Toolkit;
using MinesweeperCore.Abstractions;
using MinesweeperCore.Domain;

namespace MinesweeperKrypton;

/// <summary>
/// Окно «Лучшие результаты»: вкладки по уровням, в каждой — таблица
/// KryptonDataGridView. Вкладки — стандартный TabControl (в Krypton.Toolkit
/// таб-контрола нет: он в отдельном пакете Krypton.Navigator, который не подключён).
/// </summary>
public class RecordsForm : KryptonForm
{
    public RecordsForm(IRecordStore recordStore)
    {
        Text = "Лучшие результаты";

        AutoScaleMode = AutoScaleMode.None;
        float scale = DeviceDpi / 96f;

        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size((int)(360 * scale), (int)(260 * scale));
        ShowInTaskbar = false;

        var tabControl = new TabControl { Dock = DockStyle.Fill };
        tabControl.TabPages.Add(CreateTab("Новичок", DifficultyLevel.Beginner, recordStore, scale));
        tabControl.TabPages.Add(CreateTab("Любитель", DifficultyLevel.Intermediate, recordStore, scale));
        tabControl.TabPages.Add(CreateTab("Профессионал", DifficultyLevel.Expert, recordStore, scale));

        Controls.Add(tabControl);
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

        // KryptonDataGridView — таблица пакета; колонки — KryptonDataGridViewTextBoxColumn.
        var grid = new KryptonDataGridView
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            BackgroundColor = Color.White,
            BorderStyle = BorderStyle.None
        };

        grid.Columns.Add(new KryptonDataGridViewTextBoxColumn
        {
            HeaderText = "Место",
            Width = (int)(60 * scale),
            SortMode = DataGridViewColumnSortMode.NotSortable
        });
        grid.Columns.Add(new KryptonDataGridViewTextBoxColumn
        {
            HeaderText = "Имя",
            Width = (int)(160 * scale),
            SortMode = DataGridViewColumnSortMode.NotSortable
        });
        grid.Columns.Add(new KryptonDataGridViewTextBoxColumn
        {
            HeaderText = "Время",
            Width = (int)(90 * scale),
            SortMode = DataGridViewColumnSortMode.NotSortable
        });

        var records = store.LoadRecords(level).ToList();
        foreach (var (record, index) in records.Select((r, i) => (r, i)))
        {
            grid.Rows.Add(
                (index + 1).ToString(),
                string.IsNullOrWhiteSpace(record.PlayerName) ? "Аноним" : record.PlayerName,
                $"{record.TimeSeconds:F1} сек");
        }

        page.Controls.Add(grid);
        return page;
    }
}
