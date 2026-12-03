using Aprillz.MewUI;
using Aprillz.MewUI.Resources;

namespace MinesweeperMewUi;

/// <summary>
/// Ассеты MewUI: PNG декодируются средствами пакета (ImageSource.FromBytes +
/// EnsureDecode + CopyPixels), уменьшаются бикубическим ресемплингом (Catmull-Rom)
/// и собираются обратно через ImageSource.FromBgraPixels. Результат кэшируется
/// по (имя, размер); пересчёт — только при смене масштаба.
/// </summary>
public sealed class MewAssets
{
    private readonly Dictionary<(string Name, int W, int H), ImageSource> _cache = new();
    private readonly Dictionary<string, ImageSource> _originals = new();

    /// <summary>Размер клетки/иконки при заданном масштабе (базовый — 24, 28, 32).</summary>
    public static int Scale(int baseSize, double scale) => Math.Max(1, (int)Math.Round(baseSize * scale));

    /// <summary>Возвращает ассет в заданном размере (качественный бикубический ресемплинг, кэш).</summary>
    public ImageSource Get(string name, int width, int height)
    {
        var key = (name, width, height);
        if (_cache.TryGetValue(key, out var cached))
            return cached;

        ImageSource original = GetOriginal(name);

        // Быстрый путь: исходник уже нужного размера (или ресемплинг не требуется).
        if (original.PixelWidth == width && original.PixelHeight == height)
        {
            _cache[key] = original;
            return original;
        }

        original.EnsureDecode();

        int sw = original.PixelWidth, sh = original.PixelHeight;
        int stride = sw * 4;
        var pixels = new byte[sw * sh * 4];
        original.CopyPixels(pixels, stride);

        var (resized, strideOut) = BicubicResize(pixels, sw, sh, width, height);

        var scaled = ImageSource.FromBgraPixels(width, height, resized, hasAlpha: original.HasAlpha);
        _cache[key] = scaled;
        return scaled;
    }

    private ImageSource GetOriginal(string name)
    {
        if (_originals.TryGetValue(name, out var original))
            return original;

        original = ImageSource.FromBytes(Assets.GetPng(name));
        _originals[name] = original;
        return original;
    }

    /// <summary>
    /// Наложение слоёв (клетка + флаг/цифра/бомба): декодируем слои в BGRA
    /// и смешиваем по альфе, результат собираем через FromBgraPixels. Кэш общий.
    /// </summary>
    public ImageSource Compose(string baseName, string overlayName, int width, int height)
    {
        var key = $"${baseName}+{overlayName}";
        // Композиция кэшируется под составным ключом через Get().
        if (_cache.TryGetValue((key, width, height), out var cached))
            return cached;

        var baseImg = GetOriginal(baseName);
        var overlayImg = GetOriginal(overlayName);
        baseImg.EnsureDecode();
        overlayImg.EnsureDecode();

        int sw = baseImg.PixelWidth, sh = baseImg.PixelHeight;
        int stride = sw * 4;
        var basePixels = new byte[sw * sh * 4];
        baseImg.CopyPixels(basePixels, stride);

        var overlayPixels = new byte[sw * sh * 4];
        overlayImg.CopyPixels(overlayPixels, stride);

        // Смешивание overlay поверх base по альфе (source-over).
        for (int i = 0; i < basePixels.Length; i += 4)
        {
            double a = overlayPixels[i + 3] / 255.0;
            if (a == 0) continue;
            double inv = 1 - a;
            basePixels[i] = (byte)Math.Clamp(overlayPixels[i] * a + basePixels[i] * inv, 0, 255);
            basePixels[i + 1] = (byte)Math.Clamp(overlayPixels[i + 1] * a + basePixels[i + 1] * inv, 0, 255);
            basePixels[i + 2] = (byte)Math.Clamp(overlayPixels[i + 2] * a + basePixels[i + 2] * inv, 0, 255);
            basePixels[i + 3] = (byte)Math.Max(basePixels[i + 3], overlayPixels[i + 3]);
        }

        var composed = ImageSource.FromBgraPixels(sw, sh, basePixels, hasAlpha: true);
        _originals[key] = composed;

        // Дальше — ресемплинг композиции в нужный размер через общий путь Get().
        return Get(key, width, height);
    }

    /// <summary>
    /// Строка из нескольких ассетов одинаковой высоты (LED-счётчик из трёх цифр):
    /// ресемплит каждую цифру и склеивает в один BGRA-буфер. Кэш общий.
    /// </summary>
    public ImageSource ComposeRow(IReadOnlyList<string> names, int digitWidth, int height)
    {
        var key = "$row:" + string.Join("+", names);
        if (_cache.TryGetValue((key, digitWidth, height), out var cached))
            return cached;

        var row = new byte[digitWidth * names.Count * height * 4];
        for (int i = 0; i < names.Count; i++)
        {
            // Цифры уже нужного размера — быстрый путь без ресемплинга (кроме смены DPI).
            var digit = Get(names[i], digitWidth, height);
            digit.EnsureDecode();

            var digitPixels = new byte[digitWidth * height * 4];
            digit.CopyPixels(digitPixels, digitWidth * 4);

            int offset = i * digitWidth * height * 4;
            Array.Copy(digitPixels, 0, row, offset, digitPixels.Length);
        }

        var result = ImageSource.FromBgraPixels(digitWidth * names.Count, height, row, hasAlpha: false);
        _cache[(key, digitWidth, height)] = result;
        return result;
    }

    /// <summary>
    /// Бикубический ресемплинг BGRA-буфера (ядро Catmull-Rom, 4×4 окно).
    /// Возвращает (массив пикселей, stride). Не nearest-neighbor — требование docs/04.
    /// </summary>
    private static (byte[] Pixels, int Stride) BicubicResize(byte[] src, int sw, int sh, int w, int h)
    {
        const int bpp = 4;
        int strideIn = sw * bpp;
        int strideOut = w * bpp;
        var dst = new byte[w * h * bpp];

        double scaleX = (double)sw / w;
        double scaleY = (double)sh / h;

        // Ядро Catmull-Rom: peso(t) на |t| < 2.
        static double Weight(double t)
        {
            double a = Math.Abs(t);
            if (a < 1)
                return 1.5 * a * a * a - 2.5 * a * a + 1;
            if (a < 2)
                return -0.5 * a * a * a + 2.5 * a * a - 4 * a + 2;
            return 0;
        }

        for (int y = 0; y < h; y++)
        {
            // Центр выходного пикселя → координата в исходнике (half-pixel центры).
            double sy = (y + 0.5) * scaleY - 0.5;
            int y0 = (int)Math.Floor(sy);

            for (int x = 0; x < w; x++)
            {
                double sx = (x + 0.5) * scaleX - 0.5;
                int x0 = (int)Math.Floor(sx);

                double b = 0, g = 0, r = 0, a = 0, sum = 0;

                for (int dy = -1; dy <= 2; dy++)
                {
                    int py = Math.Clamp(y0 + dy, 0, sh - 1);
                    double wy = Weight(sy - (y0 + dy));
                    if (wy == 0) continue;

                    for (int dx = -1; dx <= 2; dx++)
                    {
                        int px = Math.Clamp(x0 + dx, 0, sw - 1);
                        double wx = Weight(sx - (x0 + dx));
                        if (wx == 0) continue;

                        double wgt = wx * wy;
                        int o = py * strideIn + px * bpp;
                        b += src[o] * wgt;
                        g += src[o + 1] * wgt;
                        r += src[o + 2] * wgt;
                        a += src[o + 3] * wgt;
                        sum += wgt;
                    }
                }

                int d = y * strideOut + x * bpp;
                if (sum != 0)
                {
                    // Учитываем частичную прозрачность: невзвешенные по альфе пиксели
                    // нормализуем по каждому каналу отдельно.
                    dst[d] = (byte)Math.Clamp(b / sum + 0.5, 0, 255);
                    dst[d + 1] = (byte)Math.Clamp(g / sum + 0.5, 0, 255);
                    dst[d + 2] = (byte)Math.Clamp(r / sum + 0.5, 0, 255);
                    dst[d + 3] = (byte)Math.Clamp(a / sum + 0.5, 0, 255);
                }
                else
                {
                    dst[d] = dst[d + 1] = dst[d + 2] = 0;
                    dst[d + 3] = 255;
                }
            }
        }

        return (dst, strideOut);
    }
}
