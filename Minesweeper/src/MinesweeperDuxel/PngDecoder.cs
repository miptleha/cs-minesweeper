using System.IO.Compression;

namespace MinesweeperDuxel
{
    /// <summary>
    /// Минимальный PNG-декодер (8-бит RGBA/RGB/Palette/Gray, без интерлейса)
    /// и качественный бикубический ресемплинг. Duxel читает картинки из файлов
    /// (WIC-бэкенд), а ассеты встроены в сборку — декодируем сами и отдаём
    /// RGBA-пиксели в UiImageTexture. Ресемплинг 64→24 (×масштаб) кэшируется.
    /// </summary>
    internal sealed class PngDecoder
    {
        public int Width { get; }
        public int Height { get; }
        public byte[] Rgba { get; }

        private PngDecoder(int width, int height, byte[] rgba)
        {
            Width = width;
            Height = height;
            Rgba = rgba;
        }

        /// <summary>Декодирует PNG в RGBA8 (цветовые типы 0/2/3/6, глубина 8, без интерлейса).</summary>
        public static PngDecoder Decode(byte[] png)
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
                0 => 1,
                2 => 3,
                3 => 1,
                4 => 2,
                6 => 4,
                _ => throw new InvalidDataException($"Неподдерживаемый цветовой тип {colorType}")
            };

            idat.Position = 0;
            // IDAT — это zlib-поток (заголовок 2 байта + deflate + adler32),
            // поэтому нужен ZLibStream, а не «сырой» DeflateStream:
            // DeflateStream на zlib-обёртке падает с InvalidDataException
            // («unsupported compression method») — именно это ломало запуск.
            using var zlib = new ZLibStream(idat, CompressionMode.Decompress, leaveOpen: true);
            using var raw = new MemoryStream();
            zlib.CopyTo(raw);
            var scanlines = raw.ToArray();

            int stride = width * bpp;
            if (scanlines.Length < (stride + 1) * height)
                throw new InvalidDataException("Данные IDAT короче ожидаемого");

            var lines = new byte[stride * height];
            byte[] prev = new byte[stride];
            for (int y = 0; y < height; y++)
            {
                int filter = scanlines[y * (stride + 1)];
                Buffer.BlockCopy(scanlines, y * (stride + 1) + 1, lines, y * stride, stride);
                UnfilterRow(lines, y * stride, stride, bpp, filter, prev);
                Buffer.BlockCopy(lines, y * stride, prev, 0, stride);
            }

            var rgba = new byte[width * height * 4];
            for (int i = 0; i < width * height; i++)
            {
                int src = i * bpp;
                int dst = i * 4;
                switch (colorType)
                {
                    case 0:
                        rgba[dst] = rgba[dst + 1] = rgba[dst + 2] = lines[src];
                        rgba[dst + 3] = 255;
                        break;
                    case 2:
                        rgba[dst] = lines[src];
                        rgba[dst + 1] = lines[src + 1];
                        rgba[dst + 2] = lines[src + 2];
                        rgba[dst + 3] = 255;
                        break;
                    case 3:
                        int idx = lines[src];
                        if (palette == null || idx * 3 + 2 >= palette.Length)
                            throw new InvalidDataException("Индекс вне палитры");
                        rgba[dst] = palette[idx * 3];
                        rgba[dst + 1] = palette[idx * 3 + 1];
                        rgba[dst + 2] = palette[idx * 3 + 2];
                        rgba[dst + 3] = (paletteAlpha != null && idx < paletteAlpha.Length) ? paletteAlpha[idx] : (byte)255;
                        break;
                    case 4:
                        rgba[dst] = rgba[dst + 1] = rgba[dst + 2] = lines[src];
                        rgba[dst + 3] = lines[src + 1];
                        break;
                    case 6:
                        rgba[dst] = lines[src];
                        rgba[dst + 1] = lines[src + 1];
                        rgba[dst + 2] = lines[src + 2];
                        rgba[dst + 3] = lines[src + 3];
                        break;
                }
            }

            return new PngDecoder(width, height, rgba);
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

        /// <summary>Бикубическая интерполяция (Catmull-Rom), premultiplied alpha — качественный ресемплинг.</summary>
        public PngDecoder Resize(int newWidth, int newHeight)
        {
            var horizontal = new byte[newWidth * Height * 4];
            double scaleX = (double)Width / newWidth;
            for (int y = 0; y < Height; y++)
                for (int x = 0; x < newWidth; x++)
                {
                    double center = (x + 0.5) * scaleX - 0.5;
                    int x0 = (int)Math.Floor(center);
                    double fx = center - x0;
                    int dst = (y * newWidth + x) * 4;
                    // Клампим сэмпл в границы изображения внутри лямбды: RgbaCubic
                    // гарантирует лишь 0 <= sampleIdx < limit, а x0 + sampleIdx на
                    // последнем столбце даёт index >= Width → выход за массив.
                    RgbaCubic(Rgba, v => (y * Width + Math.Clamp(x0 + v, 0, Width - 1)) * 4, Width, fx, dst, horizontal);
                }

            var result = new byte[newWidth * newHeight * 4];
            double scaleY = (double)Height / newHeight;
            for (int y = 0; y < newHeight; y++)
                for (int x = 0; x < newWidth; x++)
                {
                    double center = (y + 0.5) * scaleY - 0.5;
                    int y0 = (int)Math.Floor(center);
                    double fy = center - y0;
                    int dst = (y * newWidth + x) * 4;
                    RgbaCubic(horizontal, v => (Math.Clamp(y0 + v, 0, Height - 1) * newWidth + x) * 4, Height, fy, dst, result);
                }

            return new PngDecoder(newWidth, newHeight, result);
        }

        private static void RgbaCubic(byte[] source, Func<int, int> sampleOffset, int limit, double f, int dst, byte[] target)
        {
            double[] w = CubicWeights(f);
            double r = 0, g = 0, b = 0, a = 0, wa = 0;
            for (int i = 0; i < 4; i++)
            {
                int index = i - 1;
                int sampleIdx = index < 0 ? 0 : (index >= limit ? limit - 1 : index);
                int src = sampleOffset(sampleIdx);
                byte alpha = source[src + 3];
                r += w[i] * source[src] * alpha;
                g += w[i] * source[src + 1] * alpha;
                b += w[i] * source[src + 2] * alpha;
                a += w[i] * alpha;
                wa += w[i];
            }
            double alphaFinal = a / (wa != 0 ? wa : 1);
            double norm = alphaFinal > 0.5 ? 1.0 / alphaFinal : 0;
            target[dst] = ClampByte(r * norm);
            target[dst + 1] = ClampByte(g * norm);
            target[dst + 2] = ClampByte(b * norm);
            target[dst + 3] = ClampByte(a);
        }

        private static double[] CubicWeights(double f)
        {
            double f2 = f * f;
            return new[]
            {
                (-0.5 * f2 + 1.0) * f - 0.5 * f2,
                (1.5 * f2 - 2.5) * f + 1.0,
                (-1.5 * f2 + 2.0) * f + 0.5 * f2,
                (0.5 * f2 - 0.5) * f
            };
        }

        private static byte ClampByte(double v) => v <= 0 ? (byte)0 : v >= 255 ? (byte)255 : (byte)Math.Round(v);
    }
}
