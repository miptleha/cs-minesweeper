using System.Diagnostics;
using Siticone.Desktop.UI.WinForms;

namespace MinesweeperSiticone;

/// <summary>
/// Окно «О программе» (модальное). Картинка бомбы 64×64 без ресемплинга —
/// SiticonePictureBox пакета.
/// </summary>
internal class AboutForm : Form
{
    public AboutForm()
    {
        Text = "О программе";

        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        float scale = DeviceDpi / 96f;
        ClientSize = new Size((int)(350 * scale), (int)(200 * scale));
        ShowInTaskbar = false;

        // Иконка мины в исходном размере 64×64 (без ресемплинга).
        var iconBox = new SiticonePictureBox
        {
            Image = LoadAsset("bomb"),
            SizeMode = PictureBoxSizeMode.Zoom,
            Size = new Size((int)(64 * scale), (int)(64 * scale)),
            Location = new Point((int)(20 * scale), (int)(25 * scale)),
            BorderRadius = 4
        };

        var titleLabel = new Label
        {
            Text = "Сапёр",
            Font = new Font("Segoe UI", 16F, FontStyle.Bold),
            Location = new Point((int)(100 * scale), (int)(20 * scale)),
            AutoSize = true
        };
        var descLabel = new Label
        {
            Text = "Классическая игра «Сапёр».",
            Location = new Point((int)(100 * scale), (int)(55 * scale)),
            AutoSize = true
        };
        var authorLabel = new Label
        {
            Text = "Автор: miptleha.",
            Location = new Point((int)(100 * scale), (int)(75 * scale)),
            AutoSize = true
        };

        // Ссылка: LinkLabel (в пакете аналога нет).
        var linkLabel = new LinkLabel
        {
            Text = "Скачать последнюю версию с GitHub",
            Location = new Point((int)(20 * scale), (int)(120 * scale)),
            AutoSize = true
        };
        linkLabel.LinkClicked += (s, e) =>
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "https://github.com/miptleha/cs-minesweeper",
                UseShellExecute = true
            });
        };

        // Кнопка OK — SiticoneButton пакета.
        var okButton = new SiticoneButton
        {
            Text = "OK",
            Location = new Point((int)(250 * scale), (int)(150 * scale)),
            Size = new Size((int)(80 * scale), (int)(30 * scale))
        };
        okButton.Click += (s, e) => Close();

        Controls.AddRange(new Control[] { iconBox, titleLabel, descLabel, authorLabel, linkLabel, okButton });
        AcceptButton = okButton;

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

    private static Image LoadAsset(string name)
    {
        using var stream = new MemoryStream(Assets.GetPng(name));
        return new Bitmap(stream);
    }
}
