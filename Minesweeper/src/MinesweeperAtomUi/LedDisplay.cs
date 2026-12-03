using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace MinesweeperAtomUi;

/// <summary>
/// LED-экран из трёх цифр (счётчик мин / таймер).
/// Цифры — ассеты timer_N.png / minus.png, растянутые в слоты 24×32 (×масштаб).
/// Аналога LED-индикатора в AtomUI нет, поэтому отрисовка своя, ассетная.
/// </summary>
internal sealed class LedDisplay : Control
{
    private readonly AssetImages _images;
    private readonly Func<double> _getScaling;
    private string _text = "000";

    public static readonly StyledProperty<IBrush?> BackgroundProperty =
        AvaloniaProperty.Register<LedDisplay, IBrush?>(nameof(Background), Brushes.Black);

    public IBrush? Background
    {
        get => GetValue(BackgroundProperty);
        set => SetValue(BackgroundProperty, value);
    }

    public LedDisplay(AssetImages images, Func<double> getScaling)
    {
        _images = images;
        _getScaling = getScaling;
        Width = 72;
        Height = 32;
    }

    /// <summary>Устанавливает текст LED (3 цифры или минус и 2 цифры).</summary>
    public void SetText(string text)
    {
        _text = text;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        var background = Background ?? Brushes.Black;
        context.FillRectangle(background, new Rect(0, 0, Bounds.Width, Bounds.Height));

        // Слот цифры: 24×32 при 96 DPI, пропорционально системному масштабу.
        var scaling = _getScaling();
        int digitW = (int)(24 * scaling);
        int digitH = (int)(32 * scaling);

        for (int i = 0; i < _text.Length && i < 3; i++)
        {
            var ch = _text[i];
            string asset = ch == '-' ? "minus" : $"timer_{ch}";
            var bmp = _images.Get(asset, digitW, digitH);
            context.DrawImage(bmp, new Rect(i * digitW, 0, digitW, digitH));
        }
    }
}
