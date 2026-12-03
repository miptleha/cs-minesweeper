using Krypton.Toolkit;
namespace MinesweeperKrypton;

/// <summary>
/// Диалог ввода имени при установлении рекорда.
/// Все контролы — Krypton.Toolkit: KryptonLabel, KryptonTextBox, KryptonButton.
/// </summary>
public class NamePromptForm : KryptonForm
{
    public string PlayerName { get; private set; } = "Игрок";

    public NamePromptForm()
    {
        Text = "Новый рекорд!";

        AutoScaleMode = AutoScaleMode.None;
        float scale = DeviceDpi / 96f;

        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size((int)(280 * scale), (int)(140 * scale));
        ShowInTaskbar = false;

        var label = new KryptonLabel { AutoSize = true, Location = new Point((int)(20 * scale), (int)(18 * scale)) };
        label.Values.Text = "Введите ваше имя:";

        var textBox = new KryptonTextBox
        {
            Location = new Point((int)(20 * scale), (int)(45 * scale)),
            Width = (int)(240 * scale),
            Text = "Игрок"
        };

        var btnOk = new KryptonButton
        {
            Text = "OK",
            Location = new Point((int)(180 * scale), (int)(95 * scale)),
            Size = new Size((int)(80 * scale), (int)(30 * scale)),
            DialogResult = DialogResult.OK
        };

        btnOk.Click += (s, e) =>
        {
            if (!string.IsNullOrWhiteSpace(textBox.Text))
                PlayerName = textBox.Text.Trim();
        };

        Controls.AddRange(new Control[] { label, textBox, btnOk });
        AcceptButton = btnOk;
    }
}
