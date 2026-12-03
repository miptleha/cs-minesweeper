// Проект исполняется только на Windows (RID win-x64); System.Drawing —
// транзитивная зависимость LVGLSharp.Runtime.Windows (тот же подход, что
// в самом пакете: WindowsImageSource).
#pragma warning disable CA1416

using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using LVImage = LVGLSharp.Drawing.Image;

namespace MinesweeperLvglSharp;

/// <summary>
/// Материализация встроенных PNG-ассетов (64×64) во временные файлы и кэш
/// LVGLSharp.Drawing.Image. Ресемплинг выполняется один раз на размер
/// бикубическим фильтром (HighQualityBicubic), результат кэшируется.
/// Составные состояния клеток (фон + оверлей) композитятся в один PNG 24×24.
/// ImageElement/PictureBox пакета грузит картинки только из файлов —
/// встраивание напрямую в контролы не поддерживается.
/// </summary>
internal static class LvglAssets
{
    private const int Cell = 24;
    private const int LedDigitW = 24;
    private const int LedDigitH = 32;
    private const int SmileySize = 28;

    private static readonly string Dir = Path.Combine(Path.GetTempPath(), "MinesweeperLvglSharp.Assets");

    // Ключ композиции -> загруженный Image пакета (разделяется между контролами).
    private static readonly Dictionary<string, LVImage> _images = new();

    /// <summary>Состояние клетки: фон + оверлей → один PNG 24×24.</summary>
    public static LVImage CellImage(string key, params string[] layers) => Get(key, Cell, Cell, layers);

    /// <summary>Цифра LED-счётчика 24×32.</summary>
    public static LVImage Digit(int d) => Get($"led_{d}", LedDigitW, LedDigitH, $"timer_{d}");

    /// <summary>Минус LED-счётчика 24×32.</summary>
    public static LVImage Minus() => Get("led_minus", LedDigitW, LedDigitH, "minus");

    /// <summary>Смайлик 28×28.</summary>
    public static LVImage Smiley(string name) => Get($"sm_{name}", SmileySize, SmileySize, name);

    /// <summary>Мина 64×64 для окна «О программе» — без ресемплинга.</summary>
    public static LVImage Bomb64() => Get("bomb64", 64, 64, "bomb");

    private static LVImage Get(string key, int w, int h, params string[] layers)
    {
        if (_images.TryGetValue(key, out var cached)) return cached;

        Directory.CreateDirectory(Dir);
        var path = Path.Combine(Dir, key + ".png");
        if (!File.Exists(path))
        {
            using var composed = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(composed))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                foreach (var layer in layers)
                {
                    using var original = new Bitmap(new MemoryStream(Assets.GetPng(layer)));
                    g.DrawImage(original, 0, 0, w, h);
                }
            }
            composed.Save(path, ImageFormat.Png);
        }

        var image = LVImage.FromFile(path);
        _images[key] = image;
        return image;
    }
}
