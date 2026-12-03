using System.IO.Compression;

namespace MinesweeperCoreWindows
{
    /// <summary>
    /// Минимальный PNG-декодер (8-бит RGBA/RGB/Palette/Gray, без интерлейса)
    /// и качественный бикубический ресемплинг. CoreWindowsWrapper не тянет
    /// System.Drawing в проект, поэтому картинки 64×64 декодируются и
    /// уменьшаются до 24×24 (×масштаб) здесь; результат кэшируется.
    /// </summary>
    internal sealed class PngImage
    {
        public int Width { get; }
        public int Height { get; }
        public byte[] Rgba { get; } // RGBA8, построчно сверху вниз

        private PngImage(int width, int height, byte[] rgba)
        {
            Width = width;
            Height = height;
            Rgba = rgba;
        }

        /// <summary>Декодирует PNG в RGBA8. Поддерживаются цветовые типы 0/2/3/6, битовая глубина 8.</summary>
        public static PngImage Decode(byte[] png)
        {
            if (png.Length < 8 || png[0] != 0x89 || png[1] != 0x50 || png[2] != 0x4E || png[3] != 0x47)
                throw new InvalidDataException("Не PNG-файл");

            int width = 0, height = 0, colorType = 0, bitDepth = 0, interlace = 0;
            byte[]? palette = null;
            byte[]? paletteAlpha = null;
            using var idat = new MemoryStream();

            int pos = 8;
            while (pos + 8 <= png.Length)
            {
                int length = (png[pos] << 24) | (png[pos + 1] << 16) | (png[pos + 2] << 8) | png[pos + 3];
                string type = System.Text.Encoding.ASCII.GetString(png, pos + 4, 4);
                int dataPos = pos + 8;
                switch (type)
                {
                    case "IHDR":
                        width = ReadInt32BE(png, dataPos);
                        height = ReadInt32BE(png, dataPos + 4);
                        bitDepth = png[dataPos + 8];
                        colorType = png[dataPos + 9];
                        interlace = png[dataPos + 12];
                        break;
                    case "PLTE":
                        palette = png[dataPos..(dataPos + length)];
                        break;
                    case "tRNS":
                        paletteAlpha = png[dataPos..(dataPos + length)];
                        break;
                    case "IDAT":
                        idat.Write(png, dataPos, length);
                        break;
                    case "IEND":
                        pos = png.Length;
                        continue;
                }
                pos += 12 + length;
            }

            if (width <= 0 || height <= 0)
                throw new InvalidDataException("Некорректный IHDR");
            if (bitDepth != 8)
                throw new InvalidDataException($"Неподдерживаемая битовая глубина {bitDepth}");
            if (interlace != 0)
                throw new InvalidDataException("Интерлейс не поддерживается");

            int bpp = colorType switch
            {
                0 => 1, // серый
                2 => 3, // RGB
                3 => 1, // палитра
                4 => 2, // серый + альфа
                6 => 4, // RGBA
                _ => throw new InvalidDataException($"Неподдерживаемый цветовой тип {colorType}")
            };

            // zlib-поток: 2 байта заголовка (CMF/FLG), затем deflate-данные,
            // в конце — контрольная сумма Adler-32 (DeflateStream её игнорирует).
            // Без пропуска заголовка DeflateStream падает — окно закрывалось само.
            idat.Position = 2;
            using var zlib = new DeflateStream(idat, CompressionMode.Decompress, leaveOpen: true);
            using var raw = new MemoryStream();
            zlib.CopyTo(raw);
            var scanlines = raw.ToArray();

            int stride = width * bpp;
            if (scanlines.Length < (stride + 1) * height)
                throw new InvalidDataException("Данные IDAT короче ожидаемого");

            // Расфильтрация строк (фильтры 0–4).
            var lines = new byte[stride * height];
            byte[] prev = new byte[stride];
            for (int y = 0; y < height; y++)
            {
                int filter = scanlines[y * (stride + 1)];
                Buffer.BlockCopy(scanlines, y * (stride + 1) + 1, lines, y * stride, stride);
                UnfilterRow(lines, y * stride, stride, bpp, filter, prev);
                Buffer.BlockCopy(lines, y * stride, prev, 0, stride);
            }

            // Преобразование в RGBA.
            var rgba = new byte[width * height * 4];
            for (int i = 0; i < width * height; i++)
            {
                int src = i * bpp;
                int dst = i * 4;
                switch (colorType)
                {
                    case 0: // серый
                        rgba[dst] = rgba[dst + 1] = rgba[dst + 2] = lines[src];
                        rgba[dst + 3] = 255;
                        break;
                    case 2: // RGB
                        rgba[dst] = lines[src];
                        rgba[dst + 1] = lines[src + 1];
                        rgba[dst + 2] = lines[src + 2];
                        rgba[dst + 3] = 255;
                        break;
                    case 3: // палитра
                        int idx = lines[src];
                        if (palette == null || idx * 3 + 2 >= palette.Length)
                            throw new InvalidDataException("Индекс вне палитры");
                        rgba[dst] = palette[idx * 3];
                        rgba[dst + 1] = palette[idx * 3 + 1];
                        rgba[dst + 2] = palette[idx * 3 + 2];
                        rgba[dst + 3] = (paletteAlpha != null && idx < paletteAlpha.Length) ? paletteAlpha[idx] : (byte)255;
                        break;
                    case 4: // серый + альфа
                        rgba[dst] = rgba[dst + 1] = rgba[dst + 2] = lines[src];
                        rgba[dst + 3] = lines[src + 1];
                        break;
                    case 6: // RGBA
                        rgba[dst] = lines[src];
                        rgba[dst + 1] = lines[src + 1];
                        rgba[dst + 2] = lines[src + 2];
                        rgba[dst + 3] = lines[src + 3];
                        break;
                }
            }

            return new PngImage(width, height, rgba);
        }

        private static void UnfilterRow(byte[] data, int offset, int stride, int bpp, int filter, byte[] previous)
        {
            for (int x = 0; x < stride; x++)
            {
                byte raw = data[offset + x];
                byte left = x >= bpp ? data[offset + x - bpp] : (byte)0;
                byte up = previous[x];
                byte upLeft = x >= bpp ? previous[x - bpp] : (byte)0;
                data[offset + x] = filter switch
                {
                    0 => raw,
                    1 => (byte)(raw + left),
                    2 => (byte)(raw + up),
                    3 => (byte)(raw + ((left + up) >> 1)),
                    4 => (byte)(raw + Paeth(left, up, upLeft)),
                    _ => throw new InvalidDataException($"Неизвестный фильтр {filter}")
                };
            }
        }

        private static int Paeth(int a, int b, int c)
        {
            int p = a + b - c;
            int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
            if (pa <= pb && pa <= pc) return a;
            if (pb <= pc) return b;
            return c;
        }

        private static int ReadInt32BE(byte[] data, int pos) =>
            (data[pos] << 24) | (data[pos + 1] << 16) | (data[pos + 2] << 8) | data[pos + 3];

        /// <summary>
        /// Бикубическая интерполяция (Catmull-Rom) с premultiplied alpha —
        /// качественный ресемплинг (запрещённый nearest-neighbor не используется).
        /// </summary>
        public PngImage Resize(int newWidth, int newHeight)
        {
            // Горизонтальный проход.
            var horizontal = new byte[newWidth * Height * 4];
            double scaleX = (double)Width / newWidth;
            for (int y = 0; y < Height; y++)
                for (int x = 0; x < newWidth; x++)
                {
                    double center = (x + 0.5) * scaleX - 0.5;
                    int x0 = (int)Math.Floor(center);
                    double fx = center - x0;
                    int dst = (y * newWidth + x) * 4;
                    // Лямбда получает уже зажатый абсолютный индекс сэмпла по X.
                    RgbaCubic(Rgba, x0, (int v) => (y * Width + v) * 4, Width, fx, dst, horizontal);
                }

            // Вертикальный проход.
            var result = new byte[newWidth * newHeight * 4];
            double scaleY = (double)Height / newHeight;
            for (int y = 0; y < newHeight; y++)
                for (int x = 0; x < newWidth; x++)
                {
                    double center = (y + 0.5) * scaleY - 0.5;
                    int y0 = (int)Math.Floor(center);
                    double fy = center - y0;
                    int dst = (y * newWidth + x) * 4;
                    // Лямбда получает уже зажатый абсолютный индекс сэмпла по Y.
                    RgbaCubic(horizontal, y0, (int v) => (v * newWidth + x) * 4, Height, fy, dst, result);
                }

            return new PngImage(newWidth, newHeight, result);
        }

        /// <summary>Один пиксель кубической свёртки Catmull-Rom по 4 сэмплам (с clamping границ).</summary>
        private static void RgbaCubic(byte[] source, int baseIndex, Func<int, int> sampleOffset, int limit, double f, int dst, byte[] target)
        {
            double[] w = CubicWeights(f);
            double r = 0, g = 0, b = 0, a = 0, wa = 0;
            for (int i = 0; i < 4; i++)
            {
                // Зажимаем абсолютный индекс сэмпла (baseIndex + i - 1), а не относительный.
                int sampleIdx = Math.Clamp(baseIndex + i - 1, 0, limit - 1);
                int src = sampleOffset(sampleIdx);
                byte alpha = source[src + 3];
                // premultiplied alpha
                r += w[i] * source[src] * alpha;
                g += w[i] * source[src + 1] * alpha;
                b += w[i] * source[src + 2] * alpha;
                a += w[i] * alpha;
                wa += w[i];
            }
            // обратно к прямому альфа-каналу
            double alphaFinal = a / (wa != 0 ? wa : 1);
            double norm = alphaFinal > 0.5 ? 1.0 / alphaFinal : 0;
            target[dst] = ClampByte(r * norm);
            target[dst + 1] = ClampByte(g * norm);
            target[dst + 2] = ClampByte(b * norm);
            target[dst + 3] = ClampByte(a);
        }

        private static double[] CubicWeights(double f)
        {
            // Catmull-Rom (a = -0.5); сумма весов равна 1.
            double f2 = f * f;
            double f3 = f2 * f;
            return new[]
            {
                -0.5 * f3 + f2 - 0.5 * f,
                1.5 * f3 - 2.5 * f2 + 1.0,
                -1.5 * f3 + 2.0 * f2 + 0.5 * f,
                0.5 * f3 - 0.5 * f2
            };
        }

        private static byte ClampByte(double v) => v <= 0 ? (byte)0 : v >= 255 ? (byte)255 : (byte)Math.Round(v);

        /// <summary>Возвращает строку пикселей в формате BGRA (32bpp, top-down) для SetDIBitsToDevice.</summary>
        public byte[] ToBgraRows()
        {
            var bgra = new byte[Rgba.Length];
            for (int i = 0; i < Rgba.Length; i += 4)
            {
                bgra[i] = Rgba[i + 2];
                bgra[i + 1] = Rgba[i + 1];
                bgra[i + 2] = Rgba[i];
                bgra[i + 3] = Rgba[i + 3];
            }
            return bgra;
        }
    }
}
