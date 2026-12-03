using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;

namespace MinesweeperWinUi3;

/// <summary>
/// Загрузка PNG-ассетов из папки Assets (Content в csproj).
/// Ресемплинг — масштабированное декодирование BitmapImage (DecodePixelWidth/Height):
/// WinUI применяет качественную интерполяцию при декодировании (nearest-neighbor не используется).
/// Кэш по (имя, размер): декодирование не выполняется каждый кадр.
/// Внимание: SkiaSharp/ImageSharp в проект не подключены (пакеты заморожены),
/// поэтому кубический ресемплинг сторонними средствами недоступен.
/// </summary>
internal static class WinUi3Assets
{
    private static readonly Dictionary<(string Name, int Size), BitmapImage> _cache = new();

    public static BitmapImage Get(string name, int size)
    {
        var key = (name, size);
        if (_cache.TryGetValue(key, out var cached)) return cached;

        var bmp = new BitmapImage
        {
            DecodePixelWidth = size,
            DecodePixelHeight = size
        };
        bmp.SetSource(OpenAsset(name));
        _cache[key] = bmp;
        return bmp;
    }

    /// <summary>Оригинал 64×64 (для About — без ресемплинга).</summary>
    public static BitmapImage GetOriginal(string name) => Get(name, 64);

    private static IRandomAccessStream OpenAsset(string name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", name + ".png");
        var stream = File.OpenRead(path).AsRandomAccessStream();
        stream.Seek(0);
        return stream;
    }
}
