// Кэш текстур поля: декодирует PNG один раз и ресемплирует кубическим фильтром
// (nearest запрещён спецификацией). Ключ — (имя, размер).
using SkiaSharp;

public sealed class TextureCache : IDisposable
{
    private readonly Dictionary<(string Name, int Size), SKBitmap> _cache = new();

    // Кубический ресемплер (аналог HighQualityBicubic): Catmull-Rom.
    private static readonly SKSamplingOptions HighQuality =
        new(new SKCubicResampler(1f / 3f, 1f / 3f));

    /// <summary>Возвращает ассет, уменьшенный до size×size. Результат кэшируется.</summary>
    public SKBitmap Get(string name, int size)
    {
        var key = (name, size);
        if (_cache.TryGetValue(key, out var cached))
            return cached;

        using SKBitmap source = Assets.GetPng(name);
        SKBitmap scaled = source.Resize(new SKSizeI(size, size), HighQuality);

        _cache[key] = scaled;
        return scaled;
    }

    public void Dispose()
    {
        foreach (var bmp in _cache.Values)
            bmp.Dispose();
        _cache.Clear();
    }
}
