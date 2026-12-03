using Eto.Drawing;
using Eto.Forms;

namespace MinesweeperEto
{
    /// <summary>
    /// Ассеты Eto: встроенные PNG читаются в Bitmap, уменьшаются до нужного размера
    /// конструктором Bitmap(image, w, h, ImageInterpolation.High) и кэшируются
    /// по (имя, размер). Пересчёт — только при смене масштаба (ключ размера).
    /// </summary>
    internal sealed class EtoAssets
    {
        private readonly Dictionary<(string Name, int W, int H), Bitmap> _cache = new();
        private readonly Dictionary<string, Bitmap> _originals = new();

        // Eto (WinForms/Gtk-платформы) сам масштабирует отрисовку под DPI,
        // поэтому все размеры задаются в логических пикселях: клетка ровно 24×24,
        // как в спецификации (умножение на scale давало «раздутые» клетки).
        public int CellSize(float scale) => 24;

        public Bitmap Get(string name, int size, float scale) => Get(name, size, size);

        public Bitmap Get(string name, int width, int height)
        {
            var key = (name, width, height);
            if (_cache.TryGetValue(key, out var cached))
                return cached;

            if (!_originals.TryGetValue(name, out var original))
            {
                using var stream = new MemoryStream(Assets.GetPng(name));
                original = new Bitmap(stream);
                _originals[name] = original;
            }

            // Качественный ресемплинг средствами Eto (High).
            var scaled = new Bitmap(original, width, height, ImageInterpolation.High);
            _cache[key] = scaled;
            return scaled;
        }
    }
}
