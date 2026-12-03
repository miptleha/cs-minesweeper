using Microsoft.Maui.Graphics;

namespace MinesweeperMaui;

/// <summary>
/// Ассеты MAUI: PNG из Resources/Images декодируются в Microsoft.Maui.Graphics.IImage
/// (GraphicsService), уменьшаются Microsoft.Maui.Graphics.IImage.Resize (качественный ресемплинг
/// платформы) и кэшируются по (имя, размер). Пересчёт — только при смене
/// масштаба (ключ размера).
/// </summary>
internal sealed class MauiAssets
{
    private readonly Dictionary<(string Name, int W, int H), Microsoft.Maui.Graphics.IImage> _cache = new();
    private readonly Dictionary<string, Microsoft.Maui.Graphics.IImage> _originals = new();

    public int CellSize(float scale) => (int)Math.Round(24 * scale);

    public float Scale => (float)DeviceDisplay.Current.MainDisplayInfo.Density;

    public Microsoft.Maui.Graphics.IImage Get(string name, int width, int height)
    {
        var key = (name, width, height);
        if (_cache.TryGetValue(key, out var cached))
            return cached;

        if (!_originals.TryGetValue(name, out var original))
        {
            using var stream = new MemoryStream(Assets.GetPng(name));
            original = new Microsoft.Maui.Graphics.Win2D.W2DImageLoadingService().FromStream(stream) ?? throw new InvalidOperationException($"Не удалось декодировать ассет '{name}'.");
            _originals[name] = original ?? throw new InvalidOperationException($"Не удалось декодировать ассет '{name}'.");
        }

        // Качественный ресемплинг средствами платформы (Microsoft.Maui.Graphics.IImage.Resize).
        var scaled = original.Resize(width, height, ResizeMode.Stretch);
        _cache[key] = scaled ?? throw new InvalidOperationException($"Не удалось уменьшить ассет '{name}'.");
        return scaled;
    }

    public Microsoft.Maui.Graphics.IImage Get(string name, int size, float scale) => Get(name, size, size);

    /// <summary>ImageSource для ImageButton/Label — MauiImage-файл по имени.</summary>
    public static ImageSource Source(string name) => ImageSource.FromFile(name + ".png");
}
