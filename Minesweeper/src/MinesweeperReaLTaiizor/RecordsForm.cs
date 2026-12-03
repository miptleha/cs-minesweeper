using MinesweeperCore.Abstractions;
using MinesweeperCore.Domain;
using ReaLTaiizor.Enum.Material;
using ReaLTaiizor.Forms;

namespace MinesweeperReaLTaiizor;

/// <summary>
/// Окно «Лучшие результаты»: MaterialForm + MaterialTabControl (вкладки)
/// + MaterialListView (таблица топ-5). Модальное (ShowDialog).
/// </summary>
internal class RecordsForm : MaterialForm
{
    public RecordsForm(IRecordStore recordStore)
    {
        Text = "Лучшие результаты";

        AutoScaleMode = AutoScaleMode.None;
        FormStyle = FormStyles.ActionBar_None;
        Sizable = false;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        float scale = DeviceDpi / 96f;
        ClientSize = new Size((int)(360 * scale), (int)(260 * scale));
        ShowInTaskbar = false;

        // Вкладки и таблица — компоненты пакета.
        var tabControl = new ReaLTaiizor.Controls.MaterialTabControl
        {
            Dock = DockStyle.Fill
        };
        tabControl.TabPages.Add(CreateTab("Новичок", DifficultyLevel.Beginner, recordStore, scale));
        tabControl.TabPages.Add(CreateTab("Любитель", DifficultyLevel.Intermediate, recordStore, scale));
        tabControl.TabPages.Add(CreateTab("Профессионал", DifficultyLevel.Expert, recordStore, scale));

        // Селектор вкладок пакета (у MaterialTabControl не видны заголовки без него).
        var selector = new ReaLTaiizor.Controls.MaterialTabSelector
        {
            Dock = DockStyle.Top,
            BaseTabControl = tabControl,
            Height = (int)(36 * scale),
            Font = new Font("Segoe UI", 10F)
        };
        Controls.Add(tabControl);
        Controls.Add(selector);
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

        // Таблица пакета (MaterialListView).
        var listView = new ReaLTaiizor.Controls.MaterialListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            GridLines = true,
            HeaderStyle = ColumnHeaderStyle.Nonclickable,
            BorderStyle = BorderStyle.None
        };

        listView.Columns.Add("Место", (int)(60 * scale));
        listView.Columns.Add("Имя", (int)(160 * scale));
        listView.Columns.Add("Время", (int)(90 * scale));

        var records = store.LoadRecords(level).ToList();
        for (int i = 0; i < records.Count; i++)
        {
            var row = new ListViewItem((i + 1).ToString());
            row.SubItems.Add(string.IsNullOrWhiteSpace(records[i].PlayerName) ? "Аноним" : records[i].PlayerName);
            row.SubItems.Add($"{records[i].TimeSeconds:F1} сек");
            listView.Items.Add(row);
        }

        page.Controls.Add(listView);
        return page;
    }
}
