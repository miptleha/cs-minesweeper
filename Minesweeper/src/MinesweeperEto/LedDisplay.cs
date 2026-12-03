using Eto.Drawing;
using Eto.Forms;

namespace MinesweeperEto
{
    /// <summary>
    /// LED-экран из трёх цифр (счётчик мин / таймер) на Eto.Drawable.
    /// Цифры — ассеты timer_N / minus, растянутые в слоты 24×32 (×масштаб).
    /// </summary>
    internal sealed class LedDisplay : Drawable
    {
        private readonly EtoAssets _assets;
        private readonly Func<float> _scale;
        private string _text = "000";

        public LedDisplay(EtoAssets assets, Func<float> scale)
        {
            _assets = assets;
            _scale = scale;
            Size = new Size(72, 32);
        }

        public void SetText(string text)
        {
            _text = text;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.Clear(Colors.Black);

            // Логические пиксели (Eto сам масштабирует под DPI): слот цифры 24×32.
            int digitW = 24;
            int digitH = 32;

            for (int i = 0; i < _text.Length && i < 3; i++)
            {
                string name = _text[i] == '-' ? "minus" : $"timer_{_text[i]}";
                var bmp = _assets.Get(name, digitW, digitH);
                g.DrawImage(bmp, i * digitW, 0, digitW, digitH);
            }
        }
    }
}
