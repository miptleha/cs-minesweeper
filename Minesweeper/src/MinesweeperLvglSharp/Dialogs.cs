using System.Diagnostics;
using LVGLSharp.Drawing;
using LVGLSharp.Forms;
using MinesweeperCore.Abstractions;
using MinesweeperCore.Domain;

namespace MinesweeperLvglSharp;

/// <summary>
/// Диалоги Records / About / NamePrompt / «Управление».
/// Показывать отдельные окна в пакете нельзя (вторую Form создать нельзя —
/// RootObject формы статический, ShowDialog отсутствует), поэтому по правилу
/// «если во фреймворке модальных окон нет — рисуем окно поверх главного»
/// диалоги реализованы оверлеями поверх содержимого главного окна.
/// </summary>
internal static class Dialogs
{
    /// <summary>«Лучшие результаты»: вкладки-кнопки + таблица рекордов.</summary>
    public static void ShowRecords(MainForm form, IRecordStore store)
    {
        var dialog = CreateDialog(form, "Лучшие результаты", 320, 250);
        var content = dialog.ContentPanel;

        // TabControl в пакете нет — вкладки-кнопки.
        var tabs = new Panel { Size = new Size(320, 30), Location = new Point(0, 0) };
        AddTabButton(tabs, 0, "Новичок", () => dialog.SetRecordsTable(store, DifficultyLevel.Beginner));
        AddTabButton(tabs, 105, "Любитель", () => dialog.SetRecordsTable(store, DifficultyLevel.Intermediate));
        AddTabButton(tabs, 210, "Профессионал", () => dialog.SetRecordsTable(store, DifficultyLevel.Expert));
        content.Controls.Add(tabs);

        var table = new Panel { Size = new Size(320, 170), Location = new Point(0, 35) };
        content.Controls.Add(table);
        dialog.RecordsTable = table;

        dialog.SetRecordsTable(store, DifficultyLevel.Beginner);
        AddOkButton(form, dialog);
    }

    /// <summary>«Управление»: текст справки.</summary>
    public static void ShowControls(MainForm form)
    {
        var dialog = CreateDialog(form, "Управление", 380, 170);
        var content = dialog.ContentPanel;

        content.Controls.Add(DialogLabel("ЛКМ — открыть клетку; повторный ЛКМ по открытой цифре —", 10, 10, 360));
        content.Controls.Add(DialogLabel("аккорд (открыть соседей).", 10, 32, 360));
        content.Controls.Add(DialogLabel("ПКМ — метка: флаг → вопрос → пусто.", 10, 62, 360));
        content.Controls.Add(DialogLabel("Ctrl+ЛКМ или долгое нажатие (~0,5 с) — то же, что ПКМ.", 10, 92, 360));

        AddOkButton(form, dialog);
    }

    /// <summary>«О программе»: мина 64×64, заголовок, ссылка на GitHub.</summary>
    public static void ShowAbout(MainForm form)
    {
        var dialog = CreateDialog(form, "О программе", 360, 200);
        var content = dialog.ContentPanel;

        var bomb = new PictureBox
        {
            Image = LvglAssets.Bomb64(),
            Size = new Size(64, 64),
            Location = new Point(15, 15),
            SizeMode = PictureBoxSizeMode.Zoom
        };
        content.Controls.Add(bomb);

        content.Controls.Add(DialogLabel("Сапёр", 95, 15, 250, bold: true));
        content.Controls.Add(DialogLabel("Классическая игра «Сапёр».", 95, 50, 250));
        content.Controls.Add(DialogLabel("Автор: miptleha.", 95, 72, 250));

        // LinkLabel в пакете нет — метка-ссылка с Click.
        var link = DialogLabel("Скачать последнюю версию с GitHub", 15, 105, 330);
        link.ForeColor = Color.FromArgb(29, 78, 216);
        link.Click += (s, e) => Process.Start(new ProcessStartInfo
        {
            FileName = "https://github.com/miptleha/cs-minesweeper",
            UseShellExecute = true
        });
        content.Controls.Add(link);

        AddOkButton(form, dialog);
    }

    /// <summary>Ввод имени при новом рекорде: по OK — колбэк с именем.</summary>
    public static void ShowNamePrompt(MainForm form, Action<string> onOk)
    {
        var dialog = CreateDialog(form, "Новый рекорд!", 300, 150);
        var content = dialog.ContentPanel;

        content.Controls.Add(DialogLabel("Введите ваше имя:", 15, 12, 270));

        var input = new TextBox
        {
            Text = "Игрок",
            Size = new Size(265, 28),
            Location = new Point(15, 40)
        };
        content.Controls.Add(input);

        var ok = DialogButton("OK", 115, 100);
        ok.Click += (s, e) =>
        {
            var name = string.IsNullOrWhiteSpace(input.Text) ? "Игрок" : input.Text.Trim();
            form.CloseDialog(dialog.Panel);
            onOk(name);
        };
        content.Controls.Add(ok);

        var cancel = DialogButton("Отмена", 200, 100);
        cancel.Click += (s, e) => form.CloseDialog(dialog.Panel);
        content.Controls.Add(cancel);
    }

    // --- Вспомогательные построители ---

    /// <summary>Каркас диалога: рамка, заголовок, панель содержимого.</summary>
    private static DialogFrame CreateDialog(MainForm form, string title, int width, int height)
    {
        // Центрируем оверлей в клиентской области главного окна.
        int x = Math.Max(0, (form.ClientSize.Width - width) / 2);
        int y = Math.Max(0, (form.ClientSize.Height - height) / 2);

        var panel = new Panel
        {
            Size = new Size(width, height),
            Location = new Point(x, y),
            BackColor = Color.FromArgb(240, 240, 240)
        };

        panel.Controls.Add(DialogLabel(title, 12, 8, width - 24, bold: true));

        var content = new Panel
        {
            Size = new Size(width - 20, height - 45),
            Location = new Point(10, 35)
        };
        panel.Controls.Add(content);

        form.Controls.Add(panel);
        form.RegisterDialog(panel);

        return new DialogFrame(panel, content);
    }

    private static void AddOkButton(MainForm form, DialogFrame dialog)
    {
        var ok = DialogButton("OK", dialog.Panel.Width - 90, dialog.Panel.Height - 42);
        ok.Click += (s, e) => form.CloseDialog(dialog.Panel);
        dialog.ContentPanel.Controls.Add(ok);
    }

    private static void AddTabButton(Panel tabs, int x, string text, Action onClick)
    {
        var button = new Button
        {
            Text = text,
            Size = new Size(103, 28),
            Location = new Point(x, 0),
            UseVisualStyleBackColor = true
        };
        button.Click += (s, e) => onClick();
        tabs.Controls.Add(button);
    }

    private static Label DialogLabel(string text, int x, int y, int width, bool bold = false)
    {
        var label = new Label
        {
            Text = text,
            Size = new Size(width, 22),
            Location = new Point(x, y),
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = Color.FromArgb(31, 41, 55)
        };
        return label;
    }

    private static Button DialogButton(string text, int x, int y)
    {
        var button = new Button
        {
            Text = text,
            Size = new Size(80, 30),
            Location = new Point(x, y),
            UseVisualStyleBackColor = true
        };
        return button;
    }

    /// <summary>Таблица рекордов одного уровня: шапка + строки.</summary>
    private static void SetRecordsTable(this DialogFrame dialog, IRecordStore store, DifficultyLevel level)
    {
        var table = dialog.RecordsTable!;
        table.Controls.Clear();

        // DataGrid/ListView в пакете нет — таблица из меток (# / Имя / Время).
        table.Controls.Add(RecordCell("#", 0, 0, 46, bold: true));
        table.Controls.Add(RecordCell("Имя", 46, 0, 160, bold: true));
        table.Controls.Add(RecordCell("Время", 206, 0, 90, bold: true));

        var records = store.LoadRecords(level).ToList();
        for (int i = 0; i < records.Count; i++)
        {
            int y = (i + 1) * 26;
            var name = string.IsNullOrWhiteSpace(records[i].PlayerName) ? "Аноним" : records[i].PlayerName;
            table.Controls.Add(RecordCell((i + 1).ToString(), 0, y, 46));
            table.Controls.Add(RecordCell(name, 46, y, 160));
            table.Controls.Add(RecordCell($"{records[i].TimeSeconds:F1} сек", 206, y, 90));
        }
    }

    private static Label RecordCell(string text, int x, int y, int width, bool bold = false)
        => new()
        {
            Text = text,
            Size = new Size(width, 24),
            Location = new Point(x, y),
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = Color.FromArgb(31, 41, 55)
        };

    /// <summary>Каркас диалога: внешний и внутренний панели.</summary>
    private sealed class DialogFrame
    {
        public DialogFrame(Panel panel, Panel contentPanel)
        {
            Panel = panel;
            ContentPanel = contentPanel;
        }

        public Panel Panel { get; }
        public Panel ContentPanel { get; }
        public Panel? RecordsTable { get; set; }
    }
}
