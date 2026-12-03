using ReaLTaiizor.Enum.Material;
using ReaLTaiizor.Forms;

namespace MinesweeperReaLTaiizor;

/// <summary>
/// Диалог ввода имени игрока при достижении рекорда
/// (MaterialForm + MaterialSingleTextBox с Hint + MaterialButton).
/// </summary>
internal class NamePromptForm : MaterialForm
{
    public string PlayerName { get; private set; } = "Игрок";

    public NamePromptForm()
    {
        Text = "Новый рекорд!";

        AutoScaleMode = AutoScaleMode.None;
        FormStyle = FormStyles.ActionBar_None;
        Sizable = false;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        float scale = DeviceDpi / 96f;
        ClientSize = new Size((int)(280 * scale), (int)(150 * scale));
        ShowInTaskbar = false;

        var label = new ReaLTaiizor.Controls.MaterialLabel
        {
            Text = "Введите ваше имя:",
            Location = new Point((int)(20 * scale), (int)(30 * scale)),
            AutoSize = true
        };

        // Поле ввода пакета (MaterialTextBoxEdit, Hint — подсказка).
        var textBox = new ReaLTaiizor.Controls.MaterialTextBoxEdit
        {
            Location = new Point((int)(20 * scale), (int)(55 * scale)),
            Width = (int)(240 * scale),
            Text = "Игрок",
            Hint = "Введите имя игрока"
        };

        var btnOk = new ReaLTaiizor.Controls.MaterialButton
        {
            Text = "OK",
            Location = new Point((int)(180 * scale), (int)(100 * scale)),
            Size = new Size((int)(80 * scale), (int)(32 * scale))
        };

        btnOk.Click += (s, e) =>
        {
            if (!string.IsNullOrWhiteSpace(textBox.Text))
                PlayerName = textBox.Text.Trim();
            DialogResult = DialogResult.OK;
            Close();
        };

        Controls.AddRange(new Control[] { label, textBox, btnOk });
        AcceptButton = btnOk;

        Font = new Font("Segoe UI", 9F);
    }
}
