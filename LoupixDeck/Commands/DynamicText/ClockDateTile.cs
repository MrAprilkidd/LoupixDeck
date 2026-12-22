using System.Globalization;
using SkiaSharp;

namespace LoupixDeck.Commands.DynamicText;

/// <summary>Three-line clock and date drawn on a transparent tile.</summary>
public static class ClockDateTile
{
    public static string TimeLine(DateTime now) =>
        now.ToString("h:mm tt", CultureInfo.InvariantCulture);

    public static string MonthDayLine(DateTime now) =>
        now.ToString("MMM d", CultureInfo.InvariantCulture);

    public static string NumericDateLine(DateTime now) =>
        now.ToString("MM/dd/yyyy", CultureInfo.InvariantCulture);

    public static void Draw(SKCanvas canvas, int width, int height, DateTime now)
    {
        canvas.Clear(SKColors.Transparent);

        float pad = Math.Max(4f, Math.Min(width, height) * 0.08f);
        DrawFitted(canvas, TimeLine(now), pad, height * 0.08f, width - pad * 2, height * 0.34f,
            height * 0.28f, bold: true);
        DrawFitted(canvas, MonthDayLine(now), pad, height * 0.40f, width - pad * 2, height * 0.24f,
            height * 0.18f, bold: false);
        DrawFitted(canvas, NumericDateLine(now), pad, height * 0.66f, width - pad * 2, height * 0.24f,
            height * 0.14f, bold: false);
    }

    private static void DrawFitted(SKCanvas canvas, string text, float x, float y, float width, float height,
        float size, bool bold)
    {
        using var paint = new SKPaint { Color = SKColors.White, IsAntialias = true };
        using var font = new SKFont(SKTypeface.FromFamilyName(null, bold ? SKFontStyle.Bold : SKFontStyle.Normal), size)
        {
            Edging = SKFontEdging.Antialias,
            Subpixel = true
        };

        while (font.Size > 8f && font.MeasureText(text) > width)
            font.Size -= 0.5f;

        float baseline = y + (height + font.Size) / 2f - font.Size * 0.15f;
        canvas.DrawText(text, x + width / 2f, baseline, SKTextAlign.Center, font, paint);
    }
}
