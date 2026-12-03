using System.Reflection;

namespace MinesweeperMaui;

/// <summary>
/// Доступ к PNG-ассетам. Все картинки лежат в Resources/Images (MauiImage)
/// и доступны через ImageSource.FromFile; для отрисовки в GraphicsView
/// они декодируются в растровые массивы один раз и кэшируются.
/// </summary>
internal static class Assets
{
    private static readonly Dictionary<string, byte[]> _pngCache = new();

    /// <summary>Возвращает PNG-байты ассета по имени без расширения.</summary>
    public static byte[] GetPng(string name)
    {
        if (_pngCache.TryGetValue(name, out var cached))
            return cached;

        // MauiImage копирует файлы в каталог приложения с исходным именем.
        var root = Microsoft.Maui.Storage.FileSystem.AppDataDirectory;
        // Ассеты лежат в каталоге приложения рядом со сборкой (MauiImage -> Content).
        string[] candidates =
        {
            Path.Combine(AppContext.BaseDirectory, name + ".png"),
        };

        foreach (var path in candidates)
        {
            if (File.Exists(path))
            {
                var bytes = File.ReadAllBytes(path);
                _pngCache[name] = bytes;
                return bytes;
            }
        }

        throw new FileNotFoundException($"Ассет '{name}.png' не найден.", candidates[0]);
    }
}
