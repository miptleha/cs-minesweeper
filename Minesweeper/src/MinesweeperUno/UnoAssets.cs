using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;
using Windows.Storage.Streams;

namespace MinesweeperUno;

/// <summary>
/// Загрузка PNG-ассетов из папки Assets (Content в csproj) и качественный
/// ресемплинг 64×64 → 24×24 средствами SkiaSharp (кубический ресамплер
/// Catmull-Rom — прямой аналог HighQualityBicubic). Кэш по (имя, размер):
/// ресемплинг не выполняется каждый кадр, пересчёт — только при смене масштаба.
/// </summary>
internal static class UnoAssets
{
    private static readonly Dictionary<(string Name, int Size), BitmapImage> _cache = new();

    public static BitmapImage Get(string name, int size)
    {
        var key = (name, size);
        if (_cache.TryGetValue(key, out var cached)) return cached;

        using var source = ReadBitmap(name);

        SKBitmap resized;
        if (source.Width == size && source.Height == size)
        {
            resized = source.Copy(); // оригинал 64×64 без ресемплинга
        }
        else
        {
            // Качественный ресемплинг: кубический ресамплер Catmull-Rom.
            var info = new SKImageInfo(size, size);
            resized = new SKBitmap(info);
            source.Resize(info, new SKSamplingOptions(SKCubicResampler.CatmullRom));
        }

        var bmp = BitmapFromPng(resized);
        resized.Dispose();
        _cache[key] = bmp;
        return bmp;
    }

    /// <summary>Оригинал 64×64 (для About — без ресемплинга).</summary>
    public static BitmapImage GetOriginal(string name) => Get(name, 64);

    private static BitmapImage BitmapFromPng(SKBitmap bitmap)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        var stream = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(stream))
        {
            writer.WriteBytes(data.ToArray());
            writer.StoreAsync().AsTask().Wait();
            writer.FlushAsync().AsTask().Wait();
        }
        stream.Seek(0);

        var bmp = new BitmapImage();
        bmp.SetSource(stream);
        return bmp;
    }

    private static SKBitmap ReadBitmap(string name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", name + ".png");
        using var stream = File.OpenRead(path);
        return SKBitmap.Decode(stream);
    }
}
