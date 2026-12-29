using SkiaSharp;

namespace ChordGenius.Core.Practice;

/// <summary>A piece of a song in two rounds: how much of it went well then and now, 0 to 1.</summary>
public sealed record ComparedPiece(string Name, double Start, double End, double Then, double Now)
{
    public double Change => Now - Then;
}

public static class Comparison
{
    /// <summary>Every line of the words; empty when one of the rounds has no details.</summary>
    public static List<ComparedPiece> Lines(SungRound then, SungRound now, IReadOnlyList<LyricLine> words)
    {
        var before = then.Lines(words).ToDictionary(l => l.Line, l => l.Part);
        return now.Lines(words).Where(l => before.ContainsKey(l.Line)).Select(l => new ComparedPiece(l.Line.Text, l.Line.Start, l.Line.End, before[l.Line], l.Part)).ToList();
    }

    /// <summary>Every bar in which both rounds have something to play: the part of the notes that was hit.</summary>
    public static List<ComparedPiece> Bars(Take then, Take now, IReadOnlyList<double> bars)
    {
        const double justBefore = 0.02;
        var result = new List<ComparedPiece>();
        for (var b = 0; b < bars.Count; b++)
        {
            var (from, to) = (bars[b] - justBefore, b + 1 < bars.Count ? bars[b + 1] - justBefore : double.MaxValue);
            double? Hit(Take take)
            {
                var notes = take.Notes.Where(n => n.Start >= from && n.Start < to).ToList();
                return notes.Count == 0 ? null : notes.Count(n => n.Hit) / (double)notes.Count;
            }
            if (Hit(then) is { } before && Hit(now) is { } after) result.Add(new ComparedPiece($"bar {b + 1}", bars[b], b + 1 < bars.Count ? bars[b + 1] : Math.Max(then.Length, now.Length), before, after));
        }
        return result;
    }
}

/// <summary>What both histories share: the size of things, the mouse, and putting two rounds side by side.</summary>
public abstract class HistoryDrawing : Drawing
{
    protected static readonly SKColor Panel = new(0x16, 0x18, 0x21), PanelLight = new(0x22, 0x26, 0x33), Earlier = new(0xB9, 0x8C, 0xFF);
    protected float u; // one unit, about a pixel on a window 1000 high
    public SKPoint Mouse { get; set; } = new(-1, -1);

    /// <param name="facts">Name, then, now: for example ("in tune", "70%", "82%").</param>
    /// <param name="what">One piece: "line" or "bar".</param>
    /// <param name="clickable">Called for every place that leads to a moment in the song.</param>
    protected void DrawComparison(SKCanvas canvas, SKRect area, (string When, int Points) then, (string When, int Points) now, IReadOnlyList<(string Name, string Then, string Now)> facts, IReadOnlyList<ComparedPiece> pieces, string what, string click, double length, Action<SKRect, double> clickable)
    {
        Write(canvas, $"{now.Points:N0}", area.Left, area.Top + 48 * u, 58 * u, Text, SKTextAlign.Left, true);
        var gain = now.Points - then.Points;
        var after = area.Left + Font(true, 58 * u).MeasureText($"{now.Points:N0}") + 22 * u;
        var change = gain == 0 ? "the same" : $"{(gain > 0 ? "+" : "−")}{Math.Abs(gain):N0}";
        Write(canvas, change, after, area.Top + 48 * u, 38 * u, gain > 0 ? Good : gain < 0 ? Bad : Quiet, SKTextAlign.Left, true);
        Write(canvas, $"compared with {then.Points:N0}", after + Font(true, 38 * u).MeasureText(change) + 20 * u, area.Top + 48 * u, 22 * u, Earlier, SKTextAlign.Left);
        Write(canvas, string.Join("  ·  ", facts.Select(f => f.Then == f.Now ? $"{f.Name} {f.Now}" : $"{f.Name} {f.Then} → {f.Now}").Prepend($"{then.When} → {now.When}")), area.Left, area.Top + 80 * u, 18 * u, Quiet, SKTextAlign.Left);

        var top = area.Top + 106 * u;
        if (pieces.Count == 0)
        {
            var empty = new SKRect(area.Left, top, area.Right, top + 110 * u);
            Fill(canvas, empty, Panel, 12 * u);
            Write(canvas, "Only the scores can be compared", empty.Left + 22 * u, empty.Top + 46 * u, 21 * u, Text, SKTextAlign.Left, true);
            Write(canvas, "One of these rounds has no details, or they have nothing in common.", empty.Left + 22 * u, empty.Top + 76 * u, 17 * u, Quiet, SKTextAlign.Left);
            return;
        }

        const int most = 6;
        const double worthTelling = 0.05;
        var better = pieces.Where(p => p.Change > worthTelling).OrderByDescending(p => p.Change).ToList();
        var worse = pieces.Where(p => p.Change < -worthTelling).OrderBy(p => p.Change).ToList();
        string Count(List<ComparedPiece> some) => $"{some.Count} {what}{(some.Count == 1 ? "" : "s")}";
        var row = 44 * u;
        var height = 62 * u + Math.Clamp(Math.Max(better.Count, worse.Count), 1, most) * row;
        var half = (area.Width - 16 * u) / 2;
        DrawChanged(canvas, new SKRect(area.Left, top, area.Left + half, top + height), $"Better: {Count(better)}", better.Take(most), "nothing this time", Good, row, clickable);
        DrawChanged(canvas, new SKRect(area.Right - half, top, area.Right, top + height), $"Worse: {Count(worse)}", worse.Take(most), "nothing at all!", Bad, row, clickable);
        DrawChanges(canvas, new SKRect(area.Left, top + height + 16 * u, area.Right, area.Bottom), pieces, click, length, clickable);
    }

    private void DrawChanged(SKCanvas canvas, SKRect panel, string title, IEnumerable<ComparedPiece> pieces, string none, SKColor colour, float row, Action<SKRect, double> clickable)
    {
        Fill(canvas, panel, Panel, 12 * u);
        Write(canvas, title, panel.Left + 22 * u, panel.Top + 34 * u, 21 * u, Text, SKTextAlign.Left, true);
        var y = panel.Top + 50 * u;
        foreach (var piece in pieces)
        {
            var box = new SKRect(panel.Left + 12 * u, y, panel.Right - 12 * u, y + row);
            if (box.Contains(Mouse)) Fill(canvas, box, PanelLight, 8 * u);
            clickable(box, piece.Start);
            Write(canvas, $"{(piece.Change > 0 ? "+" : "−")}{Math.Abs(piece.Change) * 100:0}", box.Left + 58 * u, box.MidY + 7 * u, 20 * u, colour, SKTextAlign.Right, true);
            Write(canvas, $"{piece.Then * 100:0}% → {piece.Now * 100:0}%", box.Left + 74 * u, box.MidY + 6 * u, 16 * u, Quiet, SKTextAlign.Left);
            Write(canvas, Shorten(piece.Name, box.Right - box.Left - 214 * u, 19 * u), box.Left + 200 * u, box.MidY + 7 * u, 19 * u, Text, SKTextAlign.Left);
            y += row;
        }
        if (y == panel.Top + 50 * u) Write(canvas, none, panel.Left + 22 * u, y + row / 2 + 6 * u, 18 * u, Quiet, SKTextAlign.Left);
    }

    /// <summary>One bar for every piece: up = better than then, down = worse.</summary>
    private void DrawChanges(SKCanvas canvas, SKRect area, IReadOnlyList<ComparedPiece> pieces, string click, double length, Action<SKRect, double> clickable)
    {
        Fill(canvas, area, Panel, 12 * u);
        Write(canvas, "Through the song", area.Left + 22 * u, area.Top + 34 * u, 21 * u, Text, SKTextAlign.Left, true);
        Write(canvas, click, area.Right - 22 * u, area.Top + 34 * u, 16 * u, Quiet, SKTextAlign.Right);
        var inside = new SKRect(area.Left + 22 * u, area.Top + 54 * u, area.Right - 22 * u, area.Bottom - 22 * u);
        float X(double at) => inside.Left + (float)(Math.Clamp(at / Math.Max(1, length), 0, 1) * inside.Width);
        var largest = Math.Max(0.25, pieces.Max(p => Math.Abs(p.Change)));
        var reach = inside.Height / 2 - 4 * u;
        ComparedPiece? pointed = null;
        foreach (var piece in pieces)
        {
            var (left, right) = (X(piece.Start), Math.Max(X(piece.Start) + 3 * u, X(piece.End) - 2 * u));
            var column = new SKRect(left, inside.Top, right, inside.Bottom);
            if (column.Contains(Mouse)) { pointed = piece; Fill(canvas, column, PanelLight, 4 * u); }
            clickable(column, piece.Start);
            var tall = Math.Max(2 * u, (float)(Math.Abs(piece.Change) / largest) * reach);
            var colour = Math.Abs(piece.Change) < 0.01 ? Quiet.WithAlpha(120) : piece.Change > 0 ? Good : Bad;
            Fill(canvas, piece.Change >= 0 ? new SKRect(left, inside.MidY - tall, right, inside.MidY) : new SKRect(left, inside.MidY, right, inside.MidY + tall), colour, Math.Min(3 * u, (right - left) / 3));
        }
        Fill(canvas, new SKRect(inside.Left, inside.MidY - 0.5f * u, inside.Right, inside.MidY + 0.5f * u), Text.WithAlpha(70));
        Write(canvas, "better", inside.Left, inside.Top + 14 * u, 15 * u, Good.WithAlpha(170), SKTextAlign.Left);
        Write(canvas, "worse", inside.Left, inside.Bottom, 15 * u, Bad.WithAlpha(190), SKTextAlign.Left);
        if (pointed is null) return;
        var tip = $"{TimeSpan.FromSeconds(pointed.Start):m':'ss}  ·  {pointed.Name}  ·  {pointed.Then * 100:0}% → {pointed.Now * 100:0}%";
        var half = Font(true, 17 * u).MeasureText(tip) / 2 + 12 * u;
        var middle = Math.Clamp(Mouse.X, inside.Left + half, Math.Max(inside.Left + half, inside.Right - half));
        var bubble = Math.Max(inside.Top + 16 * u, Mouse.Y - 34 * u);
        Fill(canvas, new SKRect(middle - half, bubble - 15 * u, middle + half, bubble + 15 * u), Background.WithAlpha(240), 8 * u);
        Write(canvas, tip, middle, bubble + 6 * u, 17 * u, Text, SKTextAlign.Center, true);
    }

    private string Shorten(string text, float room, float size)
    {
        var font = Font(false, size);
        if (font.MeasureText(text) <= room) return text;
        var length = text.Length;
        while (length > 1 && font.MeasureText(text[..length].TrimEnd() + "…") > room) length--;
        return text[..length].TrimEnd() + "…";
    }
}
