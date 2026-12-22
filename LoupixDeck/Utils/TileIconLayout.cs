using LoupixDeck.Models.Layers;
using SkiaSharp;

namespace LoupixDeck.Utils;

/// <summary>
/// Layout helpers for 90×90 (and other) touch tiles: keep icons inside a label
/// safe-zone, and fit / fill / stretch pictures without stretching glyphs to the
/// tile edges.
/// </summary>
public static class TileIconLayout
{
    public const double DefaultIconShare = 0.62;
    public const float LabelBandShare = 0.28f;
    public const float OversizedShare = 0.85f;

    public enum ImageFit
    {
        Fit,
        Fill,
        Stretch
    }

    /// <summary>
    /// Content area left after reserving a band for a visible caption. Bottom
    /// captions (the usual look) keep the upper area; top captions keep the lower.
    /// </summary>
    public static SKRect ContentRect(int width, int height, IEnumerable<LayerBase> layers)
    {
        float top = 0;
        float bottom = height;
        if (layers == null)
            return new SKRect(0, 0, width, height);

        foreach (LayerBase layer in layers)
        {
            if (layer is not TextLayer text || !text.Visible)
                continue;

            if (text.PositionY >= 8)
                bottom = Math.Min(bottom, height * (1f - LabelBandShare));
            else if (text.PositionY <= -8)
                top = Math.Max(top, height * LabelBandShare);
        }

        if (bottom - top < height * 0.4f)
            return new SKRect(0, 0, width, height);

        return new SKRect(0, top, width, bottom);
    }

    public static bool HasCaption(IEnumerable<LayerBase> layers) =>
        layers?.Any(layer => layer is TextLayer { Visible: true }) == true;

    /// <summary>
    /// Shrinks and shifts an oversized icon so it sits in <paramref name="content"/>
    /// instead of covering the caption. Icons already inside the content area stay put.
    /// </summary>
    public static SKRect FitIntoContent(SKRect icon, SKRect content, int tileWidth, int tileHeight)
    {
        if (icon.Width <= 0 || icon.Height <= 0)
            return icon;

        bool oversized = icon.Width >= tileWidth * OversizedShare || icon.Height >= tileHeight * OversizedShare;
        bool overlaps = icon.Bottom > content.Bottom + 0.5f || icon.Top < content.Top - 0.5f;
        if (!oversized && !overlaps)
            return icon;

        float maxW = content.Width * (float)DefaultIconShare / 0.62f * 0.92f;
        float maxH = content.Height * 0.92f;
        float scale = Math.Min(1f, Math.Min(maxW / icon.Width, maxH / icon.Height));
        if (oversized)
            scale = Math.Min(scale, (tileWidth * (float)DefaultIconShare) / Math.Max(icon.Width, icon.Height));

        float w = icon.Width * scale;
        float h = icon.Height * scale;
        float cx = content.MidX;
        float cy = content.MidY;
        return new SKRect(cx - w / 2f, cy - h / 2f, cx + w / 2f, cy + h / 2f);
    }

    public static SKRect Destination(float sourceW, float sourceH, SKRect box, ImageFit fit)
    {
        if (sourceW <= 0 || sourceH <= 0 || box.Width <= 0 || box.Height <= 0)
            return box;

        if (fit == ImageFit.Stretch)
            return box;

        float scale = fit == ImageFit.Fill
            ? Math.Max(box.Width / sourceW, box.Height / sourceH)
            : Math.Min(box.Width / sourceW, box.Height / sourceH);

        float w = sourceW * scale;
        float h = sourceH * scale;
        return new SKRect(box.MidX - w / 2f, box.MidY - h / 2f, box.MidX + w / 2f, box.MidY + h / 2f);
    }

    public static SKRect ContainGlyph(SKRect box, float glyphW, float glyphH)
    {
        if (glyphW <= 0 || glyphH <= 0)
            return box;

        float scale = Math.Min(box.Width / glyphW, box.Height / glyphH);
        float w = glyphW * scale;
        float h = glyphH * scale;
        return new SKRect(box.MidX - w / 2f, box.MidY - h / 2f, box.MidX + w / 2f, box.MidY + h / 2f);
    }
}
