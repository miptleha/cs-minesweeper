using System.Diagnostics;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace MinesweeperMewUi;

/// <summary>
/// Окно «О программе» (роль About): бомба 64×64 без ресемплинга, заголовок,
/// текст автора, ссылка на GitHub, кнопка OK. Модальное, Esc закрывает.
/// </summary>
public static class AboutWindow
{
    public static Window Create(Window owner, MewAssets assets, double scale)
    {
        var window = new Window()
            .Title("О программе")
            .Fixed(350, 200)
            .StartCenterOwner()
            .CanMinimize(false)
            .CanMaximize(false)
            .ShowInTaskbar(false);

        // Бомба в исходном размере 64×64 — без ресемплинга (docs/04 §About).
        var bomb = new Image { StretchMode = Stretch.None };
        bomb.Source = assets.Get("bomb", 64, 64);
        bomb.Width = 64;
        bomb.Height = 64;

        var title = new TextBlock { Text = "Сапёр" };
        title.FontSize(16 * scale);
        title.Bold();

        var text = new StackPanel { Orientation = Orientation.Vertical, Spacing = 2 * scale };
        text.Add(title);
        text.Add(new TextBlock { Text = "Классическая игра «Сапёр»." });
        text.Add(new TextBlock { Text = "Автор: miptleha." });

        // Ссылка: hyperlink-контрола в пакете нет — Run с подчёркиванием + клик.
        var linkRun = new Run("Скачать последнюю версию с GitHub");
        linkRun.Underline();
        var link = new TextBlock();
        link.Inlines.Add(linkRun);
        link.MouseUp += e =>
        {
            if (e.Button == MouseButton.Left)
                Process.Start(new ProcessStartInfo
                {
                    FileName = "https://github.com/miptleha/cs-minesweeper",
                    UseShellExecute = true
                });
        };

        var ok = new Button().Content("OK");
        ok.Click += () => window.Close();

        var body = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 * scale };
        body.Add(bomb);
        body.Add(text);

        var content = new StackPanel { Orientation = Orientation.Vertical, Padding = 20 * scale };
        content.Add(body);
        content.Add(link);
        var okRow = new StackPanel { Orientation = Orientation.Horizontal };
        okRow.Add(ok);
        content.Add(okRow);

        window.Content = content;

        // Esc закрывает окно (docs/04 §About).
        window.KeyDown += e =>
        {
            if (e.Key == Key.Escape)
                window.Close();
        };

        return window;
    }
}
