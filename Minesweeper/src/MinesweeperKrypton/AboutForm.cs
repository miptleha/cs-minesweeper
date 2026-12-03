using Krypton.Toolkit;
using System.Diagnostics;

namespace MinesweeperKrypton;

/// <summary>
/// Окно «О программе»: KryptonPictureBox (мина 64×64 без ресемплинга),
/// KryptonLabel/KryptonWrapLabel, ссылка KryptonLinkLabel, кнопка KryptonButton.
/// </summary>
public class AboutForm : KryptonForm
{
    public AboutForm()
    {
        Text = "О программе";

        AutoScaleMode = AutoScaleMode.None;
        float scale = DeviceDpi / 96f;

        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size((int)(350 * scale), (int)(200 * scale));
        ShowInTaskbar = false;

        // Мина в исходном размере 64×64 — без ресемплинга.
        var iconBox = new KryptonPictureBox
        {
            Image = LoadOriginal("bomb"),
            SizeMode = PictureBoxSizeMode.Zoom,
            Size = new Size((int)(64 * scale), (int)(64 * scale)),
            Location = new Point((int)(20 * scale), (int)(20 * scale))
        };

        var titleLabel = new KryptonLabel { AutoSize = true, Location = new Point((int)(100 * scale), (int)(14 * scale)) };
        titleLabel.Values.Text = "Сапёр";
        titleLabel.StateCommon.ShortText.Font = new Font("Segoe UI", 16F, FontStyle.Bold);

        var descLabel = new KryptonLabel { AutoSize = true, Location = new Point((int)(100 * scale), (int)(55 * scale)) };
        descLabel.Values.Text = "Классическая игра «Сапёр».";

        var authorLabel = new KryptonLabel { AutoSize = true, Location = new Point((int)(100 * scale), (int)(78 * scale)) };
        authorLabel.Values.Text = "Автор: miptleha.";

        var linkLabel = new KryptonLinkLabel
        {
            AutoSize = true,
            Location = new Point((int)(20 * scale), (int)(120 * scale)),
            Text = "Скачать последнюю версию с GitHub"
        };
        linkLabel.LinkClicked += (s, e) =>
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "https://github.com/miptleha/cs-minesweeper",
                UseShellExecute = true
            });
        };

        var okButton = new KryptonButton
        {
            Text = "OK",
            Location = new Point((int)(250 * scale), (int)(150 * scale)),
            Size = new Size((int)(80 * scale), (int)(30 * scale)),
            DialogResult = DialogResult.OK
        };

        Controls.AddRange(new Control[] { iconBox, titleLabel, descLabel, authorLabel, linkLabel, okButton });
        AcceptButton = okButton;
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

    /// <summary>Загрузка ассета в исходном размере (64×64), без ресемплинга.</summary>
    private static Image LoadOriginal(string name)
    {
        using var stream = new MemoryStream(Assets.GetPng(name));
        return new Bitmap(stream);
    }
}
