using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace MinesweeperMewUi;

/// <summary>
/// Диалог ввода имени при установлении рекорда (роль NamePrompt):
/// Label + TextBox («Игрок» по умолчанию) + OK/Отмена. Модальный.
/// Возвращает имя или null при отмене.
/// </summary>
public static class NamePromptWindow
{
    public static string? ShowModal(Window owner, double scale)
    {
        string? result = null;

        var window = new Window()
            .Title("Новый рекорд!")
            .Fixed(280, 140)
            .StartCenterOwner()
            .CanMinimize(false)
            .CanMaximize(false)
            .ShowInTaskbar(false);

        var input = new TextBox { Text = "Игрок" };

        var ok = new Button().Content("OK");
        var cancel = new Button().Content("Отмена");

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 * scale };
        buttons.Add(ok);
        buttons.Add(cancel);

        var content = new StackPanel { Orientation = Orientation.Vertical, Padding = 20 * scale, Spacing = 8 * scale };
        content.Add(new Label { Text = "Введите ваше имя:" });
        content.Add(input);
        content.Add(buttons);

        window.Content = content;

        ok.Click += () =>
        {
            result = string.IsNullOrWhiteSpace(input.Text) ? "Игрок" : input.Text.Trim();
            window.Close();
        };
        cancel.Click += () => window.Close();

        // Esc = отмена (docs/04 §NamePrompt — Esc закрывает).
        window.KeyDown += e =>
        {
            if (e.Key == Key.Escape)
                window.Close();
        };

        owner.ShowDialog(window);
        return result;
    }
}
