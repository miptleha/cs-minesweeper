using Siticone.Desktop.UI.WinForms;

namespace MinesweeperSiticone;

/// <summary>
/// Диалог ввода имени игрока при достижении рекорда
/// (SiticoneTextBox с PlaceholderText + SiticoneButton).
/// </summary>
internal class NamePromptForm : Form
{
    public string PlayerName { get; private set; } = "Игрок";

    public NamePromptForm()
    {
        Text = "Новый рекорд!";

        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        float scale = DeviceDpi / 96f;
        ClientSize = new Size((int)(280 * scale), (int)(150 * scale));
        ShowInTaskbar = false;

        var label = new Label
        {
            Text = "Введите ваше имя:",
            Location = new Point((int)(20 * scale), (int)(20 * scale)),
            AutoSize = true
        };

        // Поле ввода пакета (SiticoneTextBox, PlaceholderText — водяной знак).
        var textBox = new SiticoneTextBox
        {
            Location = new Point((int)(20 * scale), (int)(45 * scale)),
            Size = new Size((int)(240 * scale), (int)(30 * scale)),
            Text = "Игрок",
            PlaceholderText = "Введите имя игрока"
        };

        // Кнопки — SiticoneButton пакета.
        var btnOk = new SiticoneButton
        {
            Text = "OK",
            Location = new Point((int)(180 * scale), (int)(95 * scale)),
            Size = new Size((int)(80 * scale), (int)(32 * scale))
        };

        btnOk.Click += (s, e) =>
        {
            if (!string.IsNullOrWhiteSpace(textBox.Text))
                PlayerName = textBox.Text.Trim();
            DialogResult = DialogResult.OK;
        };

        var btnCancel = new SiticoneButton
        {
            Text = "Отмена",
            Location = new Point((int)(92 * scale), (int)(95 * scale)),
            Size = new Size((int)(80 * scale), (int)(32 * scale))
        };
        btnCancel.Click += (s, e) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };

        Controls.AddRange(new Control[] { label, textBox, btnOk, btnCancel });
        AcceptButton = btnOk;
        CancelButton = btnCancel;

        Font = new Font("Segoe UI", 9F);
    }
}
