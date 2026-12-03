using Duxel.Core;

namespace MinesweeperDuxel
{
    /// <summary>
    /// Кэш текстур Duxel для ассетов: декодирует встроенный PNG и уменьшает
    /// до заданного размера (бикубически), текстуры создаются один раз
    /// и переиспользуются (UiImageTexture + Prepare). Пересчёт — только при
    /// смене размера (кэш чистится по ключу размера).
    /// </summary>
    internal sealed class DuxelAssets
    {
        private readonly Dictionary<(string Name, int Width, int Height), UiImageTexture> _cache = new();
        private readonly Dictionary<string, PngDecoder> _originals = new();
        private uint _nextTextureId = 0x10000;

        /// <summary>Возвращает подготовленную (загруженную в GPU) текстуру ассета (квадрат).</summary>
        public UiImageTexture Get(UiImmediateContext ui, string name, int size)
            => Get(ui, name, size, size);

        /// <summary>Возвращает подготовленную (загруженную в GPU) текстуру ассета (прямоугольник).</summary>
        public UiImageTexture Get(UiImmediateContext ui, string name, int width, int height)
        {
            var key = (name, width, height);
            if (_cache.TryGetValue(key, out var cached))
            {
                Prepare(ui, cached);
                return cached;
            }

            if (!_originals.TryGetValue(name, out var original))
            {
                original = PngDecoder.Decode(Assets.GetPng(name));
                _originals[name] = original;
            }

            var resized = original.Resize(width, height);
            var texture = new UiImageTexture(
                new UiTextureId((UIntPtr)_nextTextureId++),
                resized.Width, resized.Height, resized.Rgba);
            _cache[key] = texture;
            Prepare(ui, texture);
            return texture;
        }

        private static void Prepare(UiImmediateContext ui, UiImageTexture texture)
        {
            // ФИКС: было default(UiImageEffects).
            //
            // default(структуры) обнуляет ВСЕ поля, игнорируя инициализаторы
            // свойств. Для UiImageEffects (Grayscale=false, Invert=false,
            // Brightness=0, Contrast=0, Pixelate=0) это означало: Brightness=0
            // и Contrast=0 — ApplyEffects умножал RGB на 0 (чёрный цвет),
            // а альфу не трогал. Отсюда и картина на скриншоте: LED-счётчики
            // и клетка — сплошные чёрные прямоугольники (они непрозрачные),
            // а смайлик — чёрный кружок с прозрачным фоном (форма сохранена).
            //
            // UiImageEffects.Default = (false, false, 1f, 1f, 1) — нейтральные
            // эффекты. В Prepare есть проверка effects != UiImageEffects.Default,
            // поэтому ApplyEffects полностью пропускается и в GPU уходит
            // нетронутый RGBA-буфер.
            texture.Prepare(ui, UiImageEffects.Default);
        }
    }
}
