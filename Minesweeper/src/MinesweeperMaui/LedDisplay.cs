using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace MinesweeperMaui;

/// <summary>
/// LED-счётчик (мины/таймер): три позиции 24×32 (×масштаб), цифры —
/// timer_0..9.png, отрицательное значение — minus.png + 2 цифры.
/// Реализован как HorizontalStackLayout из Image (кэш MauiAssets).
/// </summary>
internal sealed class LedDisplay : HorizontalStackLayout
{
    private readonly MauiAssets _assets;
    private readonly Image[] _digits = new Image[3];

    public LedDisplay(MauiAssets assets)
    {
        _assets = assets;
        Spacing = 0;
        Padding = 0;
        Margin = 0;
        BackgroundColor = Colors.Black;

        for (int i = 0; i < 3; i++)
        {
            _digits[i] = new Image
            {
                WidthRequest = 24,
                HeightRequest = 32,
                Aspect = Aspect.Fill,
                Margin = 0,
            };
            Children.Add(_digits[i]);
        }

        SetText("000");
    }

    /// <summary>IImage -> ImageSource: PNG сохраняется в память и заворачивается в StreamImageSource.</summary>
    private static ImageSource ImageSourceFromImage(Microsoft.Maui.Graphics.IImage image)
    {
        using var ms = new MemoryStream();
        image.Save(ms, Microsoft.Maui.Graphics.ImageFormat.Png);
        ms.Position = 0;
        var bytes = ms.ToArray();
        return ImageSource.FromStream(() => new MemoryStream(bytes));
    }

    /// <summary>Обновляет цифры; строка из 3 символов ('0'..'9' или '-').</summary>
    public void SetText(string text, float scale = 1f)
    {
        int w = (int)Math.Round(24 * scale);
        int h = (int)Math.Round(32 * scale);

        for (int i = 0; i < 3; i++)
        {
            char c = text[i];
            string name = c == '-' ? "minus" : "timer_" + c;
            _digits[i].Source = ImageSourceFromImage(_assets.Get(name, w, h));
            _digits[i].WidthRequest = w;
            _digits[i].HeightRequest = h;
        }
    }
}
