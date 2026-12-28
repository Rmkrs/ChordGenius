using SkiaSharp;

namespace ChordGenius.Core.Practice;

/// <summary>The colours and basic shapes that everything in the practice window shares.</summary>
public abstract class Drawing : IDisposable
{
    protected static readonly SKColor Background = new(0x0D, 0x0E, 0x13), Lane = new(0x15, 0x17, 0x1F), ChordLane = new(0x1C, 0x17, 0x14);
    protected static readonly SKColor Right = new(0x3D, 0xB8, 0xFF), RightBlack = new(0x1F, 0x86, 0xCC);
    protected static readonly SKColor Left = new(0xFF, 0xA0, 0x3C), LeftBlack = new(0xD2, 0x75, 0x18);
    protected static readonly SKColor Good = new(0x6D, 0xF2, 0x9C), Bad = new(0xFF, 0x4D, 0x5E), Text = new(0xF2, 0xF3, 0xF7), Quiet = new(0x8A, 0x90, 0xA2), Late = new(0xFF, 0xD2, 0x4A);
    protected static readonly string[] Letters = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "Bb", "B"];

    private readonly SKTypeface bold = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold);
    private readonly SKTypeface regular = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Normal);
    private readonly SKPaint paint = new() { IsAntialias = true };
    private readonly Dictionary<(bool Bold, int Size), SKFont> fonts = [];

    protected void Banner(SKCanvas canvas, string text, int width, float y, float size, byte alpha)
    {
        var half = Font(true, size).MeasureText(text) / 2 + size * 0.7f;
        Fill(canvas, new SKRect(width / 2f - half, y - size * 1.15f, width / 2f + half, y + size * 0.55f), Background.WithAlpha((byte)(alpha * 0.88)), size * 0.4f);
        Write(canvas, text, width / 2f, y, size, Text.WithAlpha(alpha), SKTextAlign.Center, true);
    }

    protected void Fill(SKCanvas canvas, SKRect rect, SKColor colour, float radius = 0)
    {
        paint.Style = SKPaintStyle.Fill;
        paint.Color = colour;
        if (radius > 0) canvas.DrawRoundRect(rect, radius, radius, paint); else canvas.DrawRect(rect, paint);
    }

    protected void Outline(SKCanvas canvas, SKRect rect, SKColor colour, float thickness, float radius)
    {
        paint.Style = SKPaintStyle.Stroke;
        paint.StrokeWidth = thickness;
        paint.Color = colour;
        canvas.DrawRoundRect(rect, radius, radius, paint);
    }

    protected void Write(SKCanvas canvas, string text, float x, float y, float size, SKColor colour, SKTextAlign align, bool isBold = false)
    {
        paint.Style = SKPaintStyle.Fill;
        paint.Color = colour;
        canvas.DrawText(text, x, y, align, Font(isBold, size), paint);
    }

    protected SKFont Font(bool isBold, float size)
    {
        var key = (isBold, (int)Math.Round(Math.Max(6, size)));
        if (!fonts.TryGetValue(key, out var font)) fonts[key] = font = new SKFont(isBold ? bold : regular, key.Item2) { Subpixel = true };
        return font;
    }

    protected static SKColor Mix(SKColor a, SKColor b, float part) => new(
        (byte)(a.Red + (b.Red - a.Red) * part), (byte)(a.Green + (b.Green - a.Green) * part), (byte)(a.Blue + (b.Blue - a.Blue) * part), a.Alpha);

    public void Dispose()
    {
        foreach (var font in fonts.Values) font.Dispose();
        paint.Dispose();
        bold.Dispose();
        regular.Dispose();
    }
}
