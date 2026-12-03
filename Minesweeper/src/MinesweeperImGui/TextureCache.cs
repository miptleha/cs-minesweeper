using StbImageSharp;

/// <summary>
/// Кэш GL-текстур ассетов. PNG декодируется (StbImageSharp), уменьшается
/// до целевого размера (клетка 24, смайлик 28, LED 24×32) через StbImageResizeSharp
/// нет — StbImageSharp не ресайзит, поэтому ресемплинг делается вручную (бикубически)
/// в ResizeBicubic. Ключ кэша — (имя, w, h): пересчёт только при новых размерах.
/// </summary>
public sealed class TextureCache : IDisposable
{
    private readonly ImGuiController _controller;
    private readonly Dictionary<(string Name, int W, int H), nint> _cache = new();
    private readonly Dictionary<string, byte[]> _decoded = new();

    public TextureCache(ImGuiController controller) => _controller = controller;

    /// <summary>Готовая GL-текстура ассета в целевом размере.</summary>
    public nint Get(string name, int w, int h)
    {
        var key = (name, w, h);
        if (_cache.TryGetValue(key, out var cached)) return cached;

        if (!_decoded.TryGetValue(name, out var rgba))
        {
            var img = ImageResult.FromMemory(Assets.GetPng(name), ColorComponents.RedGreenBlueAlpha);
            rgba = img.Data;
            _decoded[name] = rgba;
            // оригинал 64×64 нужен и сам по себе (About)
            _cache[(name, img.Width, img.Height)] = _controller.CreateTextureFromBytes(img.Data, img.Width, img.Height);
            if (img.Width == w && img.Height == h)
                return _cache[(name, img.Width, img.Height)];
        }

        var resized = ResizeBicubic(rgba, 64, 64, w, h);
        var tex = _controller.CreateTextureFromBytes(resized, w, h);
        _cache[key] = tex;
        return tex;
    }

    /// <summary>
    /// Бикубический ресемплинг RGBA-буфера (качественное уменьшение, Mitchell/Catmull-Rom).
    /// Веса — Catmull-Rom (a = -0.5), горизонтальный + вертикальный проход.
    /// </summary>
    private static byte[] ResizeBicubic(byte[] src, int srcW, int srcH, int dstW, int dstH)
    {
        var tmp = new float[dstW * srcH * 4];
        var dst = new byte[dstW * dstH * 4];

        float scaleX = srcW / (float)dstW;
        float scaleY = srcH / (float)dstH;

        // Горизонтальный проход
        for (int y = 0; y < srcH; y++)
        for (int x = 0; x < dstW; x++)
        {
            float center = (x + 0.5f) * scaleX - 0.5f;
            int x0 = (int)MathF.Floor(center);
            float sum0 = 0, sum1 = 0, sum2 = 0, sum3 = 0, wsum = 0;
            for (int m = -1; m <= 2; m++)
            {
                int sx = Math.Clamp(x0 + m, 0, srcW - 1);
                float t = center - (x0 + m);
                float w = CatmullRom(t);
                int si = (y * srcW + sx) * 4;
                sum0 += src[si] * w; sum1 += src[si + 1] * w; sum2 += src[si + 2] * w; sum3 += src[si + 3] * w;
                wsum += w;
            }
            if (wsum != 0) { sum0 /= wsum; sum1 /= wsum; sum2 /= wsum; sum3 /= wsum; }
            int di = (y * dstW + x) * 4;
            tmp[di] = sum0; tmp[di + 1] = sum1; tmp[di + 2] = sum2; tmp[di + 3] = sum3;
        }

        // Вертикальный проход
        for (int y = 0; y < dstH; y++)
        for (int x = 0; x < dstW; x++)
        {
            float center = (y + 0.5f) * scaleY - 0.5f;
            int y0 = (int)MathF.Floor(center);
            float sum0 = 0, sum1 = 0, sum2 = 0, sum3 = 0, wsum = 0;
            for (int m = -1; m <= 2; m++)
            {
                int sy = Math.Clamp(y0 + m, 0, srcH - 1);
                float t = center - (y0 + m);
                float w = CatmullRom(t);
                int si = (sy * dstW + x) * 4;
                sum0 += tmp[si] * w; sum1 += tmp[si + 1] * w; sum2 += tmp[si + 2] * w; sum3 += tmp[si + 3] * w;
                wsum += w;
            }
            if (wsum != 0) { sum0 /= wsum; sum1 /= wsum; sum2 /= wsum; sum3 /= wsum; }
            int di = (y * dstW + x) * 4;
            dst[di] = Clamp(sum0); dst[di + 1] = Clamp(sum1); dst[di + 2] = Clamp(sum2); dst[di + 3] = Clamp(sum3);
        }

        return dst;
    }

    private static float CatmullRom(float t)
    {
        t = MathF.Abs(t);
        if (t <= 1) return 1.5f * t * t * t - 2.5f * t * t + 1;
        if (t < 2) return -0.5f * t * t * t + 2.5f * t * t - 4 * t + 2;
        return 0;
    }

    private static byte Clamp(float v) => (byte)Math.Clamp((int)MathF.Round(v), 0, 255);

    public void Dispose() { }
}
