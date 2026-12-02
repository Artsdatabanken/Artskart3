using SkiaSharp;

namespace Artskart3.Infrastructure.Services;

/// <summary>
/// Målestokken og kildehenvisningen i kartbildene, tegnet som OpenLayers-kontrollene i hovedkartet.
/// Målene er hovedkartets CSS-piksler ganget med <see cref="Factor"/>, fordi bildet vises
/// forminsket i detaljpanelet.
/// </summary>
public static class ObservationMapControls
{
    public const float Factor = 1.5f;
    private const float Offset = 8 * Factor;
    private const float CornerRadius = 4 * Factor;
    private const float ScaleLineMinimumWidth = 64 * Factor;
    private const float ScaleLinePadding = 2 * Factor;
    private const float ScaleLineMargin = 1 * Factor;
    private const float ScaleLineBorderWidth = 1 * Factor;
    private const float ScaleLineFontSize = 10 * Factor;
    private const float ScaleLineLineHeight = 15.5f * Factor;
    private const float AttributionFontSize = 12 * Factor;
    private const float AttributionLineHeight = 18.6f * Factor;
    private const float AttributionPaddingX = 6 * Factor;
    private const float AttributionPaddingY = 1 * Factor;
    // Bredere tekst brytes mellom kildene, så boksen ikke dekker sørkysten i oversiktskartet.
    private const float AttributionMaximumShare = 0.4f;
    private const string FontResource = "Artskart3.Infrastructure.Fonts.Chivo-Regular.ttf";
    private static readonly int[] LeadingDigits = [1, 2, 5];
    private static readonly SKColor Background = SKColors.White.WithAlpha(191);
    private static readonly SKColor BorderColor = new(0x66, 0x66, 0x66);
    private static readonly SKColor TextColor = new(0x33, 0x33, 0x33);
    private static readonly SKTypeface Typeface = LoadTypeface();

    /// <summary>Den korteste lengden på formen 1, 2 eller 5 × 10ⁿ som blir minst minimumsbredden.</summary>
    public static ScaleLineLength MeasureScaleLine(double metersPerPixel)
    {
        if (!double.IsFinite(metersPerPixel) || metersPerPixel <= 0)
            throw new ArgumentOutOfRangeException(nameof(metersPerPixel), metersPerPixel, "Must be a positive number.");
        for (var exponent = (int)Math.Floor(Math.Log10(ScaleLineMinimumWidth * metersPerPixel)); ; exponent++)
        {
            foreach (var digit in LeadingDigits)
            {
                var meters = digit * Math.Pow(10, exponent);
                var width = meters / metersPerPixel;
                if (width >= ScaleLineMinimumWidth)
                    return new(meters >= 1000 ? FormattableString.Invariant($"{meters / 1000:0.###} km") : FormattableString.Invariant($"{meters:0.###} m"), (float)width);
            }
        }
    }

    /// <summary>Nederst til venstre.</summary>
    public static void DrawScaleLine(SKCanvas canvas, int imageHeight, double metersPerPixel)
    {
        var length = MeasureScaleLine(metersPerPixel);
        var inset = ScaleLinePadding + ScaleLineMargin;
        var box = SKRect.Create(
            Offset, imageHeight - Offset - ScaleLineLineHeight - ScaleLineBorderWidth - 2 * inset,
            length.Width + 2 * (ScaleLineBorderWidth + inset), ScaleLineLineHeight + ScaleLineBorderWidth + 2 * inset);
        using var paint = new SKPaint { Color = Background, IsAntialias = true };
        canvas.DrawRoundRect(box, CornerRadius, CornerRadius, paint);

        // Strekene ligger midt i CSS-rammen: venstre, bunn og høyre, ingen topp.
        var left = box.Left + inset + ScaleLineBorderWidth / 2;
        var right = left + length.Width + ScaleLineBorderWidth;
        var top = box.Top + inset;
        var bottom = top + ScaleLineLineHeight + ScaleLineBorderWidth / 2;
        using var builder = new SKPathBuilder();
        builder.MoveTo(left, top);
        builder.LineTo(left, bottom);
        builder.LineTo(right, bottom);
        builder.LineTo(right, top);
        using var path = builder.Detach();
        paint.Color = BorderColor;
        paint.Style = SKPaintStyle.Stroke;
        paint.StrokeWidth = ScaleLineBorderWidth;
        canvas.DrawPath(path, paint);

        using var font = new SKFont(Typeface, ScaleLineFontSize);
        DrawLine(canvas, length.Label, (left + right) / 2, top, ScaleLineLineHeight, SKTextAlign.Center, font);
    }

    /// <summary>«© Kildene», brutt mellom kildene når en linje blir bredere enn <paramref name="maximumWidth"/>.</summary>
    public static IReadOnlyList<string> WrapAttribution(IReadOnlyList<string> credits, float maximumWidth)
    {
        using var font = new SKFont(Typeface, AttributionFontSize);
        var lines = new List<string> { "© " + credits[0] };
        foreach (var credit in credits.Skip(1))
        {
            var joined = $"{lines[^1]}, {credit}";
            if (font.MeasureText(joined) <= maximumWidth) lines[^1] = joined;
            else
            {
                lines[^1] += ",";
                lines.Add(credit);
            }
        }
        return lines;
    }

    /// <summary>Nederst til høyre.</summary>
    public static void DrawAttribution(SKCanvas canvas, int imageWidth, int imageHeight, IReadOnlyList<string> credits)
    {
        using var font = new SKFont(Typeface, AttributionFontSize);
        var lines = WrapAttribution(credits, imageWidth * AttributionMaximumShare);
        var width = lines.Max(line => font.MeasureText(line)) + 2 * AttributionPaddingX;
        var height = lines.Count * AttributionLineHeight + 2 * AttributionPaddingY;
        var box = SKRect.Create(imageWidth - Offset - width, imageHeight - Offset - height, width, height);
        using (var paint = new SKPaint { Color = Background, IsAntialias = true })
            canvas.DrawRoundRect(box, CornerRadius, CornerRadius, paint);
        for (var i = 0; i < lines.Count; i++)
            DrawLine(canvas, lines[i], box.Right - AttributionPaddingX, box.Top + AttributionPaddingY + i * AttributionLineHeight,
                AttributionLineHeight, SKTextAlign.Right, font);
    }

    // Som CSS: teksten står midt i linjehøyden.
    private static void DrawLine(SKCanvas canvas, string text, float x, float top, float lineHeight, SKTextAlign align, SKFont font)
    {
        var metrics = font.Metrics;
        var baseline = top + (lineHeight - metrics.Descent + metrics.Ascent) / 2 - metrics.Ascent;
        using var paint = new SKPaint { Color = TextColor, IsAntialias = true };
        canvas.DrawText(text, x, baseline, align, font, paint);
    }

    private static SKTypeface LoadTypeface()
    {
        using var stream = typeof(ObservationMapControls).Assembly.GetManifestResourceStream(FontResource)
            ?? throw new InvalidOperationException($"Embedded font {FontResource} is missing");
        using var data = SKData.Create(stream);
        return SKTypeface.FromData(data) ?? throw new InvalidOperationException($"Embedded font {FontResource} cannot be read");
    }
}

/// <param name="Label">Lengden med enhet, for eksempel «2 km».</param>
/// <param name="Width">Lengden i piksler.</param>
public sealed record ScaleLineLength(string Label, float Width);
