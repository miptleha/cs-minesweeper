// Оверлейные «окна» (Records / About / NamePrompt / Controls), рисуемые SkiaSharp
// поверх главного окна. Модальных окон в SkiaSharp нет — это не GUI-библиотека,
// а графический движок; допустимый вариант по спецификации: рисуем окно поверх главного.
using SkiaSharp;

public enum OverlayKind
{
    None,
    Records,
    Controls,
    About,
    NamePrompt,
}

public sealed class Overlay
{
    // Активная вкладка Records и буфер имени NamePrompt.
    public int RecordsTab;
    public string NameBuffer = "Игрок";
    public bool IsNewRecord;

    private readonly MinesweeperCore.Abstractions.IRecordStore _records;
    private readonly Func<MinesweeperCore.Domain.DifficultyLevel, System.Collections.Generic.List<MinesweeperCore.Records.RecordEntry>> _load;

    // Шрифты (системные через SKTypeface.FromFamilyName).
    private static readonly SKFont TitleFont = new(SKTypeface.FromFamilyName(null, SKFontStyle.Bold), 18);
    private static readonly SKFont TextFont = new(SKTypeface.FromFamilyName(null), 12);
    private static readonly SKFont SmallFont = new(SKTypeface.FromFamilyName(null), 11);
    private static readonly SKFont TabFont = new(SKTypeface.FromFamilyName(null, SKFontStyle.Bold), 12);

    // Геометрия активного оверлея (для обработки кликов).
    public SKRect Bounds;
    public SKRect OkButton;
    public SKRect CancelButton;
    // Вкладки Records: три прямоугольника-заголовка.
    public SKRect[] TabBounds = Array.Empty<SKRect>();
    // Поле ввода имени NamePrompt.
    public SKRect NameField;

    private static readonly SKPaint TextPaint = new() { Color = SKColors.Black };
    private static readonly SKPaint LinkPaint = new() { Color = SKColors.Blue };
    private static readonly SKSamplingOptions Sampling = new(new SKCubicResampler(1f / 3f, 1f / 3f));
    private const float LinkWidth = 246;

    private const string ControlsHelpText =
        "ЛКМ — открыть клетку; повторный ЛКМ по открытой цифре —\nаккорд (открыть соседей).\n\n" +
        "ПКМ — метка: флаг → вопрос → пусто.\n\n" +
        "Ctrl+ЛКМ или долгое нажатие — то же, что ПКМ.";

    public Overlay(MinesweeperCore.Abstractions.IRecordStore records)
    {
        _records = records;
        _load = level => _records.LoadRecords(level).ToList();
    }

    /// <summary>Рисует активный оверлей; возвращает прямоугольники для хит-тестов.</summary>
    public void Draw(SKCanvas canvas, OverlayKind kind, int width, int height)
    {
        (var size, var title) = kind switch
        {
            OverlayKind.Records => (new SKSizeI(380, 300), "Лучшие результаты"),
            OverlayKind.Controls => (new SKSizeI(440, 220), "Управление"),
            OverlayKind.About => (new SKSizeI(400, 240), "О программе"),
            OverlayKind.NamePrompt => (new SKSizeI(320, 160), "Новый рекорд!"),
            _ => (new SKSizeI(300, 200), ""),
        };

        // Полупрозрачное затемнение фона — визуальная модальность.
        canvas.DrawRect(0, 0, width, height, new SKPaint { Color = new SKColor(0, 0, 0, 90) });

        var rect = new SKRect(
            (width - size.Width) / 2f,
            (height - size.Height) / 2f,
            (width + size.Width) / 2f,
            (height + size.Height) / 2f);
        Bounds = rect;

        // Тело окна: белая заливка + рамка + заголовок.
        canvas.DrawRect(rect, new SKPaint { Color = SKColors.White });
        canvas.DrawRect(rect, new SKPaint { Color = SKColors.Gray, Style = SKPaintStyle.Stroke, StrokeWidth = 1 });
        var header = new SKRect(rect.Left, rect.Top, rect.Right, rect.Top + 28);
        canvas.DrawRect(header, new SKPaint { Color = new SKColor(240, 240, 240) });
        canvas.DrawText(title, rect.Left + 10, rect.Top + 20, SKTextAlign.Left, TitleFont, TextPaint);

        switch (kind)
        {
            case OverlayKind.Records: DrawRecords(canvas, rect); break;
            case OverlayKind.Controls: DrawControls(canvas, rect); break;
            case OverlayKind.About: DrawAbout(canvas, rect); break;
            case OverlayKind.NamePrompt: DrawNamePrompt(canvas, rect); break;
        }
    }

    private void DrawRecords(SKCanvas canvas, SKRect rect)
    {
        string[] tabs = { "Новичок", "Любитель", "Профессионал" };
        TabBounds = new SKRect[3];

        float x = rect.Left + 10;
        for (int i = 0; i < 3; i++)
        {
            var w = 110f;
            var tabRect = new SKRect(x, rect.Top + 34, x + w, rect.Top + 58);
            TabBounds[i] = tabRect;

            bool selected = RecordsTab == i;
            canvas.DrawRect(tabRect, new SKPaint
            {
                Color = selected ? new SKColor(210, 228, 255) : new SKColor(240, 240, 240),
            });
            canvas.DrawRect(tabRect, new SKPaint { Color = SKColors.Gray, Style = SKPaintStyle.Stroke, StrokeWidth = 1 });
            DrawCenteredText(canvas, tabs[i], tabRect, TabFont);
            x += w + 6;
        }

        // Таблица: колонки #, Имя, Время.
        var table = new SKRect(rect.Left + 10, rect.Top + 64, rect.Right - 10, rect.Bottom - 50);
        canvas.DrawRect(table, new SKPaint { Color = SKColors.White });
        canvas.DrawRect(table, new SKPaint { Color = SKColors.Gray, Style = SKPaintStyle.Stroke, StrokeWidth = 1 });

        var level = (MinesweeperCore.Domain.DifficultyLevel)RecordsTab;
        var records = _load(level);

        var headerPaint = new SKPaint { Color = new SKColor(240, 240, 240) };
        canvas.DrawRect(table.Left, table.Top, table.Right, table.Top + 22, headerPaint);

        canvas.DrawText("#", table.Left + 8, table.Top + 16, SKTextAlign.Left, TextFont, TextPaint);
        canvas.DrawText("Имя", table.Left + 48, table.Top + 16, SKTextAlign.Left, TextFont, TextPaint);
        canvas.DrawText("Время", table.Right - 70, table.Top + 16, SKTextAlign.Left, TextFont, TextPaint);
        canvas.DrawLine(table.Left, table.Top + 22, table.Right, table.Top + 22,
            new SKPaint { Color = SKColors.Gray, StrokeWidth = 1 });

        float y = table.Top + 40;
        foreach (var (entry, i) in records.Select((r, i) => (r, i)))
        {
            string name = string.IsNullOrWhiteSpace(entry.PlayerName) ? "«Аноним»" : entry.PlayerName;
            canvas.DrawText((i + 1).ToString(), table.Left + 8, y, SKTextAlign.Left, TextFont, TextPaint);
            canvas.DrawText(name, table.Left + 48, y, SKTextAlign.Left, TextFont, TextPaint);
            canvas.DrawText(entry.TimeSeconds.ToString("F1") + " сек", table.Right - 70, y,
                SKTextAlign.Left, TextFont, TextPaint);
            y += 22;
        }

        DrawOkButton(canvas, rect);
    }

    private void DrawControls(SKCanvas canvas, SKRect rect)
    {
        float y = rect.Top + 50;
        foreach (var line in ControlsHelpText.Split('\n'))
        {
            canvas.DrawText(line, rect.Left + 14, y, SKTextAlign.Left, TextFont, TextPaint);
            y += 20;
        }
        DrawOkButton(canvas, rect);
    }

    private void DrawAbout(SKCanvas canvas, SKRect rect)
    {
        // Бомба 64×64 без ресемплинга + текст справа.
        using var bomb = Assets.GetPng("bomb");
        canvas.DrawBitmap(bomb, rect.Left + 16, rect.Top + 44, Sampling);

        float textX = rect.Left + 96;
        canvas.DrawText("Сапёр", textX, rect.Top + 66, SKTextAlign.Left, TitleFont, TextPaint);
        canvas.DrawText("Классическая игра «Сапёр».", textX, rect.Top + 92, SKTextAlign.Left, TextFont, TextPaint);
        canvas.DrawText("Автор: miptleha.", textX, rect.Top + 114, SKTextAlign.Left, TextFont, TextPaint);

        var link = new SKRect(rect.Left + 16, rect.Top + 150, rect.Left + 280, rect.Top + 170);
        canvas.DrawText("Скачать последнюю версию с GitHub", link.Left, link.Bottom - 5,
            SKTextAlign.Left, SmallFont, LinkPaint);
        canvas.DrawLine(link.Left, link.Bottom - 2, link.Left + LinkWidth, link.Bottom - 2,
            new SKPaint { Color = SKColors.Blue, StrokeWidth = 1 });
        _linkBounds = link;

        DrawOkButton(canvas, rect);
    }

    private SKRect _linkBounds;

    public bool IsLink(SKPoint p) => _linkBounds.Contains(p);

    private void DrawNamePrompt(SKCanvas canvas, SKRect rect)
    {
        canvas.DrawText("Введите ваше имя:", rect.Left + 14, rect.Top + 52, SKTextAlign.Left, TextFont, TextPaint);

        NameField = new SKRect(rect.Left + 14, rect.Top + 62, rect.Right - 14, rect.Top + 90);
        canvas.DrawRect(NameField, new SKPaint { Color = SKColors.White });
        canvas.DrawRect(NameField, new SKPaint { Color = SKColors.Gray, Style = SKPaintStyle.Stroke, StrokeWidth = 1 });
        canvas.DrawText(NameBuffer, NameField.Left + 6, NameField.Bottom - 8, SKTextAlign.Left, TextFont, TextPaint);

        // OK / Cancel.
        OkButton = new SKRect(rect.Right - 190, rect.Bottom - 42, rect.Right - 100, rect.Bottom - 12);
        DrawButton(canvas, OkButton, "OK");
        CancelButton = new SKRect(rect.Right - 90, rect.Bottom - 42, rect.Right - 10, rect.Bottom - 12);
        DrawButton(canvas, CancelButton, "Cancel");
    }

    private void DrawOkButton(SKCanvas canvas, SKRect rect)
    {
        OkButton = new SKRect(rect.Right - 90, rect.Bottom - 42, rect.Right - 10, rect.Bottom - 12);
        CancelButton = SKRect.Empty;
        DrawButton(canvas, OkButton, "OK");
    }

    private static void DrawButton(SKCanvas canvas, SKRect r, string text)
    {
        canvas.DrawRect(r, new SKPaint { Color = new SKColor(225, 225, 225) });
        canvas.DrawRect(r, new SKPaint { Color = SKColors.Gray, Style = SKPaintStyle.Stroke, StrokeWidth = 1 });
        DrawCenteredText(canvas, text, r, TextFont);
    }

    private static void DrawCenteredText(SKCanvas canvas, string text, SKRect bounds, SKFont font)
    {
        var w = font.MeasureText(text);
        canvas.DrawText(text, bounds.Left + (bounds.Width - w) / 2, bounds.Top + bounds.Height / 2 + 4,
            SKTextAlign.Left, font, TextPaint);
    }
}
