using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MinesweeperFna;

/// <summary>
/// Растровый шрифт из встроенного атласа font_atlas.png + метаданных font_atlas.txt.
/// В FNA нет контент-пайплайна SpriteFont, пакеты добавлять нельзя —
/// поэтому текст рендерится своим атласом (кириллица + ASCII).
/// </summary>
public sealed class BitmapFont
{
    private readonly Texture2D _atlas;
    private readonly Dictionary<char, Rectangle> _glyphs;
    private readonly int _size;

    private BitmapFont(Texture2D atlas, Dictionary<char, Rectangle> glyphs, int size)
    {
        _atlas = atlas;
        _glyphs = glyphs;
        _size = size;
    }

    public static BitmapFont Load(GraphicsDevice device)
    {
        using var png = new MemoryStream(Assets.GetPng("font_atlas"));
        var atlas = Texture2D.FromStream(device, png);

        using var metaStream = new MemoryStream(Assets.GetPng("font_atlas_txt"));
        using var reader = new StreamReader(metaStream);

        var header = reader.ReadLine()!.Split(' ');
        int size = int.Parse(header[0]);
        int count = int.Parse(header[3]);

        var glyphs = new Dictionary<char, Rectangle>(count);
        for (int i = 0; i < count; i++)
        {
            var parts = reader.ReadLine()!.Split(' ');
            char c = (char)int.Parse(parts[0]);
            glyphs[c] = new Rectangle(int.Parse(parts[1]), int.Parse(parts[2]), int.Parse(parts[3]), int.Parse(parts[4]));
        }

        return new BitmapFont(atlas, glyphs, size);
    }

    /// <summary>Ширина строки в пикселях при масштабе 1:1.</summary>
    public Vector2 MeasureString(string text)
    {
        float w = 0;
        foreach (var c in text)
        {
            if (_glyphs.TryGetValue(c, out var g))
                w += g.Width;
        }
        return new Vector2(w, _size);
    }

    /// <summary>Рисует строку белым атласом, окрашенную цветом (умножение).</summary>
    public void Draw(SpriteBatch sb, string text, Vector2 position, Color color, float scale)
    {
        float x = position.X;
        foreach (var c in text)
        {
            if (_glyphs.TryGetValue(c, out var g))
            {
                var dest = new Rectangle((int)x, (int)position.Y, (int)(g.Width * scale), (int)(g.Height * scale));
                sb.Draw(_atlas, dest, g, color);
                x += g.Width * scale;
            }
        }
    }
}
