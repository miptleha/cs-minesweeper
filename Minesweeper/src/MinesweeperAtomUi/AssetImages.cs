using Avalonia;
using System;
using System.Collections.Generic;
using System.IO;
using Avalonia.Media.Imaging;

namespace MinesweeperAtomUi;

/// <summary>
/// Загрузка и качественный ресемплинг PNG-ассетов с кэшированием.
/// Исходники 64×64 уменьшаются через CreateScaledBitmap(HighQuality);
/// результат кэшируется по (имя, размер) и пересчитывается только при смене масштаба.
/// </summary>
internal sealed class AssetImages
{
    private readonly Dictionary<(string Name, int W, int H), Bitmap> _cache = new();

    /// <summary>Возвращает кэшированный масштабированный битмап ассета.</summary>
    public Bitmap Get(string name, int width, int height)
    {
        var key = (name, width, height);
        if (_cache.TryGetValue(key, out var cached))
            return cached;

        using var ms = new MemoryStream(Assets.GetPng(name));
        using var original = new Bitmap(ms);
        var scaled = original.CreateScaledBitmap(new PixelSize(width, height), BitmapInterpolationMode.HighQuality);
        _cache[key] = scaled;
        return scaled;
    }

    /// <summary>Очищает кэш (при смене системного масштаба).</summary>
    public void Clear() => _cache.Clear();
}
