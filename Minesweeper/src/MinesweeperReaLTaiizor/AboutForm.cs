using System.Diagnostics;
using ReaLTaiizor.Enum.Material;
using ReaLTaiizor.Forms;

namespace MinesweeperReaLTaiizor;

/// <summary>
/// Окно «О программе» (MaterialForm, модальное). Картинка бомбы 64×64 без ресемплинга.
/// </summary>
internal class AboutForm : MaterialForm
{
    public AboutForm()
    {
        Text = "О программе";

        AutoScaleMode = AutoScaleMode.None;
        FormStyle = FormStyles.ActionBar_None;
        Sizable = false;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        float scale = DeviceDpi / 96f;
        ClientSize = new Size((int)(350 * scale), (int)(200 * scale));
        ShowInTaskbar = false;

        // Иконка мины в исходном размере 64×64 (без ресемплинга).
        var iconBox = new PictureBox
        {
            Image = LoadAsset("bomb"),
            SizeMode = PictureBoxSizeMode.Zoom,
            Size = new Size((int)(64 * scale), (int)(64 * scale)),
            Location = new Point((int)(20 * scale), (int)(30 * scale))
        };

        var titleLabel = new ReaLTaiizor.Controls.MaterialLabel
        {
            Text = "Сапёр",
            Font = new Font("Segoe UI", 16F, FontStyle.Bold),
            Location = new Point((int)(100 * scale), (int)(28 * scale)),
            AutoSize = true
        };
        var descLabel = new ReaLTaiizor.Controls.MaterialLabel
        {
            Text = "Классическая игра «Сапёр».",
            Location = new Point((int)(100 * scale), (int)(62 * scale)),
            AutoSize = true
        };
        var authorLabel = new ReaLTaiizor.Controls.MaterialLabel
        {
            Text = "Автор: miptleha.",
            Location = new Point((int)(100 * scale), (int)(82 * scale)),
            AutoSize = true
        };

        // Ссылка: LinkLabel (в пакете аналога нет).
        var linkLabel = new LinkLabel
        {
            Text = "Скачать последнюю версию с GitHub",
            Location = new Point((int)(20 * scale), (int)(125 * scale)),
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

        var okButton = new ReaLTaiizor.Controls.MaterialButton
        {
            Text = "OK",
            Location = new Point((int)(250 * scale), (int)(155 * scale)),
            Size = new Size((int)(80 * scale), (int)(32 * scale))
        };
        okButton.Click += (s, e) => Close();

        Controls.AddRange(new Control[] { iconBox, titleLabel, descLabel, authorLabel, linkLabel, okButton });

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
