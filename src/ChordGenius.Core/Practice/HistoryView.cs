using System.Globalization;
using SkiaSharp;

namespace ChordGenius.Core.Practice;

public enum HistoryAction { Select, Replay, Remove, RemoveAll, Close, Compare }

/// <summary>Draws everything about earlier rounds of a song: the list, where the points went, and where in the song that was.</summary>
public sealed class HistoryView : HistoryDrawing
{
    private static readonly SKColor Purple = new(0xB9, 0x8C, 0xFF), Gold = new(0xFF, 0xD2, 0x4A);
    private readonly List<(SKRect Area, HistoryAction Action, Take? Take, double At)> buttons = [];
    private SKRect song;
    private float scroll, longest;

    /// <summary>The round that the selected one is compared with, if any.</summary>
    public Take? ComparedWith { get; set; }

    private float? dragFrom;
    private Take? shown;
    private IReadOnlyList<double> bars = [];
    /// <summary>The mouse has moved far enough to mean a piece of the song, and not a click.</summary>
    public bool Dragging => dragFrom is { } from && Math.Abs(Mouse.X - from) > 10 * u;

    public void StartDrag(float x, float y) => dragFrom = song.Contains(x, y) ? x : null;

    /// <summary>The bars that were dragged over, if any.</summary>
    public LoopRange? EndDrag()
    {
        var range = Dragging ? Dragged() : null;
        dragFrom = null;
        return range;
    }

    private LoopRange? Dragged()
    {
        if (dragFrom is not { } from || shown is null) return null;
        double At(float x) => Math.Clamp((x - song.Left) / song.Width, 0, 1) * shown.Length;
        return LoopRange.Bars(bars, At(Math.Min(from, Mouse.X)), At(Math.Max(from, Mouse.X)), shown.Length);
    }

    public void Scroll(int steps) => scroll -= steps * 70 * u;
    /// <summary>Back to the top of the list.</summary>
    public void Open() => scroll = 0;

    /// <summary>What is under the mouse. For a replay with the time in the song to start at.</summary>
    public (HistoryAction Action, Take? Take, double At)? At(float x, float y)
    {
        for (var i = buttons.Count - 1; i >= 0; i--)
        {
            var (area, action, take, at) = buttons[i];
            if (!area.Contains(x, y)) continue;
            if (area == song && take is not null) at = Math.Max(-1, (x - area.Left) / area.Width * take.Length - 1.5);
            return (action, take, at);
        }
        return null;
    }

    public static string When(DateTime at, DateTime now)
    {
        var day = at.Date == now.Date ? "Today" : at.Date == now.Date.AddDays(-1) ? "Yesterday" : at.ToString(at.Year == now.Year ? "d MMM" : "d MMM yyyy", CultureInfo.InvariantCulture);
        return $"{day} {at:HH':'mm}";
    }

    public static string SpeedOf(Take take) => take.SpeedChanged ? "mixed speed" : $"{take.Speed * 100:0}%";

    public void Draw(SKCanvas canvas, int width, int height, string title, IReadOnlyList<Take> takes, Take? selected, DateTime now, IReadOnlyList<double> songBars)
    {
        (bars, shown) = (songBars, selected);
        u = Math.Clamp(Math.Min(height / 1000f, width / 1500f), 0.5f, 2f);
        buttons.Clear();
        song = default;
        canvas.Clear(Background);
        var margin = 28 * u;
        Write(canvas, title, margin, 52 * u, 32 * u, Text, SKTextAlign.Left, true);
        var record = takes.MaxBy(t => t.Card.Score);
        if (ComparedWith is not null) Write(canvas, "Click the round to compare with", margin, 82 * u, 18 * u, Earlier, SKTextAlign.Left);
        else Write(canvas, record is null ? "" : $"Played {takes.Count} time{(takes.Count == 1 ? "" : "s")}  ·  record {record.Card.Score:N0}, {When(record.At, now)}", margin, 82 * u, 18 * u, Quiet, SKTextAlign.Left);
        var x = Button(canvas, "Back", width - margin, 30 * u, HistoryAction.Close, null, PanelLight);
        if (takes.Count > 0) Button(canvas, "Remove all...", x - 10 * u, 30 * u, HistoryAction.RemoveAll, null, PanelLight);

        if (selected is null || record is null)
        {
            Write(canvas, "Nothing here yet", width / 2f, height * 0.45f, 34 * u, Text, SKTextAlign.Center, true);
            Write(canvas, "Play this song to the end in Play mode, and the round appears here.", width / 2f, height * 0.45f + 38 * u, 19 * u, Quiet, SKTextAlign.Center);
            return;
        }
        var top = 108 * u;
        var listWidth = Math.Clamp(width * 0.29f, 330 * u, 520 * u);
        DrawList(canvas, new SKRect(margin, top, margin + listWidth, height - margin), takes, selected, record, now);
        var detail = new SKRect(margin * 2 + listWidth, top, width - margin, height - margin);
        if (ComparedWith is null)
        {
            DrawTake(canvas, detail, selected, takes.Count > 1, now);
            return;
        }
        var (earlier, later) = ComparedWith.At < selected.At ? (ComparedWith, selected) : (selected, ComparedWith);
        DrawComparison(canvas, detail, (When(earlier.At, now), earlier.Card.Score), (When(later.At, now), later.Card.Score),
            [("speed", SpeedOf(earlier), SpeedOf(later)), ("hit", $"{earlier.HitPercent()}%", $"{later.HitPercent()}%"), ("best streak", $"{earlier.BestStreak}", $"{later.BestStreak}"),
             ("off by", $"{Math.Abs(earlier.AverageLate) * 1000:0} ms", $"{Math.Abs(later.AverageLate) * 1000:0} ms")],
            Comparison.Bars(earlier, later, songBars), "bar", "click = play the newer round back from there", later.Length, (area, at) => buttons.Add((area, HistoryAction.Replay, later, Math.Max(0.01, at - 1.5))));
        Button(canvas, "Stop comparing", detail.Right, detail.Top + 6 * u, HistoryAction.Compare, null, PanelLight);
    }

    private void DrawList(SKCanvas canvas, SKRect area, IReadOnlyList<Take> takes, Take selected, Take record, DateTime now)
    {
        if (takes.Count > 1) area.Top = DrawProgress(canvas, new SKRect(area.Left, area.Top, area.Right, area.Top + 120 * u), takes, selected) + 14 * u;
        var row = 74 * u;
        longest = Math.Max(0, takes.Count * row - area.Height);
        scroll = Math.Clamp(scroll, 0, longest);
        canvas.Save();
        canvas.ClipRect(area);
        for (var i = 0; i < takes.Count; i++)
        {
            var take = takes[i];
            var box = new SKRect(area.Left, area.Top + i * row - scroll, area.Right, area.Top + (i + 1) * row - scroll - 8 * u);
            if (box.Bottom < area.Top || box.Top > area.Bottom) continue;
            var hover = box.Contains(Mouse) && area.Contains(Mouse);
            Fill(canvas, box, take == selected ? PanelLight : hover ? Mix(Panel, PanelLight, 0.5f) : Panel, 10 * u);
            if (take == selected) Fill(canvas, new SKRect(box.Left, box.Top + 12 * u, box.Left + 4 * u, box.Bottom - 12 * u), Right, 2 * u);
            if (take == ComparedWith) Outline(canvas, box, Earlier, 2 * u, 10 * u);
            var visible = SKRect.Intersect(box, area);
            buttons.Add((visible, HistoryAction.Select, take, 0));

            Write(canvas, When(take.At, now), box.Left + 18 * u, box.Top + 28 * u, 19 * u, Text, SKTextAlign.Left, true);
            var hands = take is { RightIsMine: true, LeftIsMine: true } ? "" : take.RightIsMine ? "  ·  right hand" : "  ·  left hand";
            Write(canvas, $"{SpeedOf(take)}  ·  {take.HitPercent()}% hit{hands}", box.Left + 18 * u, box.Top + 51 * u, 16 * u, Quiet, SKTextAlign.Left);
            var right = box.Right - 18 * u;
            if (hover)
            {
                var cross = new SKRect(box.Right - 44 * u, box.Top + 8 * u, box.Right - 8 * u, box.Bottom - 8 * u);
                Fill(canvas, cross, cross.Contains(Mouse) ? Bad : Background.WithAlpha(120), 8 * u);
                Write(canvas, "×", cross.MidX, cross.MidY + 9 * u, 26 * u, Text, SKTextAlign.Center, true);
                buttons.Add((SKRect.Intersect(cross, area), HistoryAction.Remove, take, 0));
                right = cross.Left - 12 * u;
            }
            Write(canvas, $"{take.Card.Score:N0}", right, box.Top + 30 * u, 23 * u, take == record ? Gold : Text, SKTextAlign.Right, true);
            Write(canvas, take == record ? $"record  ·  {take.Part * 100:0}%" : $"{take.Part * 100:0}%", right, box.Top + 51 * u, 16 * u, take == record ? Gold : Quiet, SKTextAlign.Right);
        }
        canvas.Restore();
        if (longest > 0)
        {
            var size = area.Height * area.Height / (takes.Count * row);
            var y = area.Top + scroll / longest * (area.Height - size);
            Fill(canvas, new SKRect(area.Right + 6 * u, y, area.Right + 10 * u, y + size), PanelLight, 2 * u);
        }
    }

    /// <summary>One bar per round, oldest first. Returns where it ends.</summary>
    private float DrawProgress(SKCanvas canvas, SKRect area, IReadOnlyList<Take> takes, Take selected)
    {
        Fill(canvas, area, Panel, 10 * u);
        Write(canvas, "Your progress", area.Left + 18 * u, area.Top + 25 * u, 16 * u, Quiet, SKTextAlign.Left);
        const int most = 40;
        var shown = takes.Take(most).Reverse().ToList();
        var chart = new SKRect(area.Left + 18 * u, area.Top + 36 * u, area.Right - 18 * u, area.Bottom - 14 * u);
        var step = Math.Min(chart.Width / shown.Count, 34 * u);
        var highest = shown.Max(t => t.Card.Score);
        for (var i = 0; i < shown.Count; i++)
        {
            var size = Math.Max(3 * u, chart.Height * shown[i].Card.Score / Math.Max(1, highest));
            var bar = new SKRect(chart.Left + i * step, chart.Bottom - size, chart.Left + (i + 1) * step - Math.Min(4 * u, step * 0.25f), chart.Bottom);
            var hit = new SKRect(bar.Left, chart.Top, bar.Right, chart.Bottom);
            Fill(canvas, bar, shown[i] == selected ? Right : shown[i] == ComparedWith ? Earlier : hit.Contains(Mouse) ? Mix(Right, Panel, 0.3f) : Mix(Right, Panel, 0.6f), 3 * u);
            buttons.Add((hit, HistoryAction.Select, shown[i], 0));
        }
        return area.Bottom;
    }

    private void DrawTake(SKCanvas canvas, SKRect area, Take take, bool more, DateTime now)
    {
        var card = take.Card;
        Write(canvas, $"{card.Score:N0}", area.Left, area.Top + 48 * u, 58 * u, Text, SKTextAlign.Left, true);
        var after = area.Left + Font(true, 58 * u).MeasureText($"{card.Score:N0}") + 16 * u;
        Write(canvas, $"of {card.Perfect:N0} points", after, area.Top + 48 * u, 24 * u, Quiet, SKTextAlign.Left);
        var facts = new List<string> { When(take.At, now), SpeedOf(take) };
        if (take.HitPercent(false) is { } melody) facts.Add($"melody {melody}%");
        if (take.HitPercent(true) is { } chords) facts.Add($"chords {chords}%");
        facts.Add($"{take.BestStreak} in a row");
        facts.Add(Math.Abs(take.AverageLate) < 0.015 ? "timing spot on" : $"usually {Math.Abs(take.AverageLate) * 1000:0} ms {(take.AverageLate > 0 ? "late" : "early")}");
        Write(canvas, string.Join("  ·  ", facts), area.Left, area.Top + 80 * u, 18 * u, Quiet, SKTextAlign.Left);
        var left = Button(canvas, "Play it back", area.Right, area.Top + 6 * u, HistoryAction.Replay, take, Mix(Right, Background, 0.35f), -3);
        if (more) Button(canvas, "Compare...", left - 10 * u, area.Top + 6 * u, HistoryAction.Compare, null, PanelLight);

        var y = area.Top + 106 * u;
        y = DrawLosses(canvas, new SKRect(area.Left, y, area.Right, y + 206 * u), take) + 16 * u;
        DrawSong(canvas, new SKRect(area.Left, y, area.Right, area.Bottom), take);
    }

    private float DrawLosses(SKCanvas canvas, SKRect area, Take take)
    {
        var card = take.Card;
        Fill(canvas, area, Panel, 12 * u);
        Write(canvas, "Where the points went", area.Left + 22 * u, area.Top + 34 * u, 21 * u, Text, SKTextAlign.Left, true);
        var hits = take.Notes.Where(n => n.Hit).ToList();
        var offTime = hits.Count(n => Math.Abs(n.Late) > PracticeSession.Perfect);
        var letGo = hits.Count(n => n.Held < 0.99);
        var missed = take.Notes.Count - hits.Count;
        (string Name, string Why, int Points, SKColor Colour)[] parts =
        [
            ("Yours", $"{card.Score * 100.0 / Math.Max(1, card.Perfect):0}% of perfect", card.Score, Right),
            ("Timing", $"{Count(offTime, "note")} early or late", card.Timing, Late),
            ("Holding", $"{Count(letGo, "note")} not held long enough", card.Holding, Left),
            ("Missed", Count(missed, "note"), card.Missed, Bad),
            ("Broken streaks", missed == 0 ? "none" : "a miss starts you at 0 again", card.Streaks, Purple),
        ];
        var bar = new SKRect(area.Left + 22 * u, area.Top + 52 * u, area.Right - 22 * u, area.Top + 92 * u);
        canvas.Save();
        canvas.ClipRoundRect(new SKRoundRect(bar, 8 * u), antialias: true);
        Fill(canvas, bar, PanelLight);
        var x = bar.Left;
        var total = Math.Max(1, parts.Sum(p => p.Points));
        foreach (var part in parts)
        {
            var wide = bar.Width * part.Points / total;
            if (wide > 0) Fill(canvas, new SKRect(x, bar.Top, Math.Max(x + 1, x + wide - 2 * u), bar.Bottom), part.Colour);
            x += wide;
        }
        canvas.Restore();

        var column = bar.Width / parts.Length;
        for (var i = 0; i < parts.Length; i++)
        {
            var (name, why, points, colour) = parts[i];
            if (points == 0) colour = Mix(colour, Panel, 0.6f);
            var left = bar.Left + i * column;
            Fill(canvas, new SKRect(left, bar.Bottom + 21 * u, left + 12 * u, bar.Bottom + 33 * u), colour, 3 * u);
            Write(canvas, name, left + 20 * u, bar.Bottom + 33 * u, 17 * u, Text, SKTextAlign.Left, true);
            Write(canvas, i == 0 ? $"{points:N0}" : points == 0 ? "0" : $"−{points:N0}", left, bar.Bottom + 67 * u, 27 * u, colour, SKTextAlign.Left, true);
            Write(canvas, why, left, bar.Bottom + 91 * u, 14.5f * u, Quiet, SKTextAlign.Left);
        }
        return area.Bottom;
    }

    private static string Count(int number, string what) => $"{number} {what}{(number == 1 ? "" : "s")}";

    private Take? perfectOf;
    private List<CurvePoint> perfect = [];

    /// <summary>How the points of a perfect round grow: some when a note is hit, the rest while it is held.</summary>
    public static List<CurvePoint> PerfectCurve(Take take)
    {
        var notes = take.Notes.Select((n, i) => (n.Start, Held: n.Length >= PracticeSession.WorthHolding ? n.Length : 0, Times: PracticeSession.MultiplierAt(i + 1))).ToList();
        double At(double time, bool including) => notes.Sum(n => n.Times * 100 * ((including ? n.Start <= time : n.Start < time) ? 1 + Math.Clamp(time - n.Start, 0, n.Held) : 0));
        var all = Math.Max(1, notes.Sum(n => n.Times * 100 * (1 + n.Held)));
        var curve = new List<CurvePoint>();
        foreach (var time in notes.SelectMany(n => new[] { n.Start, n.Start + n.Held }).Append(take.Length).Distinct().Order())
            foreach (var including in new[] { false, true }) curve.Add(new CurvePoint(time, (int)Math.Round(At(time, including) / all * take.Card.Perfect)));
        return curve;
    }

    /// <summary>The points as they grew through the song, against a perfect round, with every note below it.</summary>
    private void DrawSong(SKCanvas canvas, SKRect area, Take take)
    {
        Fill(canvas, area, Panel, 12 * u);
        Write(canvas, "Through the song", area.Left + 22 * u, area.Top + 34 * u, 21 * u, Text, SKTextAlign.Left, true);
        Write(canvas, "click = play it back from there  ·  drag over a piece = practise it", area.Right - 22 * u, area.Top + 34 * u, 16 * u, Quiet, SKTextAlign.Right);
        var inside = new SKRect(area.Left + 22 * u, area.Top + 54 * u, area.Right - 22 * u, area.Bottom - 40 * u);
        song = inside;
        buttons.Add((song, HistoryAction.Replay, take, 0));
        var lane = Math.Clamp(inside.Height * 0.13f, 18 * u, 46 * u);
        var chart = new SKRect(inside.Left, inside.Top, inside.Right, inside.Bottom - 2 * lane - 22 * u);
        float X(double at) => inside.Left + (float)(Math.Clamp(at / Math.Max(1, take.Length), 0, 1) * inside.Width);

        if (perfectOf != take) (perfectOf, perfect) = (take, PerfectCurve(take));
        var notes = take.Notes.OrderBy(n => n.Start).ToList();
        var highest = Math.Max(1, Math.Max(take.Card.Perfect, take.Card.Score));
        float Y(int points) => chart.Bottom - points / (float)highest * (chart.Height - 8 * u);

        Curve(canvas, perfect, X, Y, chart.Bottom, Text.WithAlpha(12), Quiet.WithAlpha(130), 1.5f * u);
        Curve(canvas, take.Curve, X, Y, chart.Bottom, Right.WithAlpha(70), Right, 2.5f * u);
        Fill(canvas, new SKRect(chart.Left, chart.Bottom, chart.Right, chart.Bottom + 1), Text.WithAlpha(50));
        Write(canvas, "perfect", X(take.Length * 0.78) - 10 * u, Y(perfect.LastOrDefault(p => p.At <= take.Length * 0.78).Points) - 8 * u, 15 * u, Quiet, SKTextAlign.Right);

        // What each lost streak was worth
        var free = float.MinValue;
        for (var i = 1; i < take.Curve.Count; i++)
        {
            var (before, dropped) = (take.Curve[i - 1], take.Curve[i]);
            if (dropped.Points != 0 || before.Points < take.Card.Perfect * 0.01) continue;
            var x = X(before.At);
            var text = $"−{before.Points:N0}";
            var half = Font(true, 16 * u).MeasureText(text) / 2;
            Fill(canvas, new SKRect(x - 4 * u, Y(before.Points) - 4 * u, x + 4 * u, Y(before.Points) + 4 * u), Bad, 4 * u);
            if (x - half < free) continue;
            Write(canvas, text, Math.Clamp(x, chart.Left + half, chart.Right - half), Math.Max(chart.Top + 14 * u, Y(before.Points) - 11 * u), 16 * u, Bad, SKTextAlign.Center, true);
            free = x + half + 6 * u;
        }

        TakeNote? pointed = null;
        foreach (var (chords, index) in new[] { (false, 0), (true, 1) })
        {
            var top = chart.Bottom + 12 * u + index * (lane + 6 * u);
            foreach (var note in notes.Where(n => n.IsChord == chords))
            {
                var box = new SKRect(X(note.Start), top, Math.Max(X(note.Start) + 2, X(note.Start + note.Length) - 1.5f * u), top + lane);
                var colour = !note.Hit ? Bad : Math.Abs(note.Late) > PracticeSession.Perfect ? Late : Good;
                Fill(canvas, box, colour.WithAlpha(60), 3 * u);
                // Filled as far as it was held
                if (note.Hit) Fill(canvas, new SKRect(box.Left, box.Top, box.Left + Math.Max(2, box.Width * (float)note.Held), box.Bottom), colour, 3 * u);
                else Outline(canvas, box, Bad, 1.5f * u, 3 * u);
                var size = Math.Min(17 * u, lane * 0.6f);
                if (box.Width > Font(true, size).MeasureText(note.Label) + 6 * u)
                    Write(canvas, note.Label, box.Left + 4 * u, box.MidY + size * 0.36f, size, note.Hit ? new SKColor(0x08, 0x14, 0x10) : Bad, SKTextAlign.Left, true);
                if (box.Contains(Mouse)) pointed = note;
            }
        }

        var y = area.Bottom - 14 * u;
        var at = inside.Left;
        foreach (var (name, colour) in new[] { ("perfect timing", Good), ("early or late", Late), ("missed", Bad) })
        {
            Fill(canvas, new SKRect(at, y - 11 * u, at + 12 * u, y + 1 * u), colour, 3 * u);
            Write(canvas, name, at + 19 * u, y, 15 * u, Quiet, SKTextAlign.Left);
            at += Font(false, 15 * u).MeasureText(name) + 46 * u;
        }
        Write(canvas, "filled as far as you held it  ·  melody above, chords below", inside.Right, y, 15 * u, Quiet, SKTextAlign.Right);

        if (Dragging && Dragged() is { } loop)
        {
            var piece = new SKRect(X(loop.From), inside.Top, X(loop.To), inside.Bottom);
            Fill(canvas, piece, Good.WithAlpha(45), 4 * u);
            Outline(canvas, piece, Good, 2 * u, 4 * u);
            var name = $"practise {loop.Name(bars)}";
            var half = Font(true, 18 * u).MeasureText(name) / 2 + 12 * u;
            var x = Math.Clamp(piece.MidX, inside.Left + half, inside.Right - half);
            Fill(canvas, new SKRect(x - half, inside.Top + 8 * u, x + half, inside.Top + 40 * u), Background.WithAlpha(240), 8 * u);
            Write(canvas, name, x, inside.Top + 30 * u, 18 * u, Good, SKTextAlign.Center, true);
            return;
        }
        if (!inside.Contains(Mouse)) return;
        Fill(canvas, new SKRect(Mouse.X, inside.Top, Mouse.X + 1.5f * u, inside.Bottom), Text.WithAlpha(120));
        var time = TimeSpan.FromSeconds((Mouse.X - inside.Left) / inside.Width * take.Length);
        var tip = $"{time:m':'ss}";
        if (pointed is not null)
        {
            var timing = Math.Abs(pointed.Late) <= PracticeSession.Perfect ? "perfect timing" : $"{Math.Abs(pointed.Late) * 1000:0} ms {(pointed.Late > 0 ? "late" : "early")}";
            tip += $"  ·  {pointed.Label}  ·  " + (!pointed.Hit ? "missed" : timing + (pointed.Held < 0.99 ? $"  ·  held {pointed.Held * 100:0}%" : ""));
        }
        var wideness = Font(true, 17 * u).MeasureText(tip) / 2 + 12 * u;
        var middle = Math.Clamp(Mouse.X, inside.Left + wideness, inside.Right - wideness);
        var bubble = Math.Max(inside.Top + 16 * u, Mouse.Y - 34 * u);
        Fill(canvas, new SKRect(middle - wideness, bubble - 15 * u, middle + wideness, bubble + 15 * u), Background.WithAlpha(240), 8 * u);
        Write(canvas, tip, middle, bubble + 6 * u, 17 * u, Text, SKTextAlign.Center, true);
    }

    private static void Curve(SKCanvas canvas, IReadOnlyList<CurvePoint> points, Func<double, float> x, Func<int, float> y, float bottom, SKColor fill, SKColor line, float thickness)
    {
        if (points.Count == 0) return;
        using var builder = new SKPath();
        builder.MoveTo(x(points[0].At), y(points[0].Points));
        foreach (var point in points.Skip(1)) builder.LineTo(x(point.At), y(point.Points));
        using var area = new SKPath(builder);
        area.LineTo(x(points[^1].At), bottom);
        area.LineTo(x(points[0].At), bottom);
        area.Close();
        using var brush = new SKPaint { IsAntialias = true, Color = fill };
        canvas.DrawPath(area, brush);
        brush.Style = SKPaintStyle.Stroke;
        brush.StrokeWidth = thickness;
        brush.StrokeJoin = SKStrokeJoin.Round;
        brush.Color = line;
        canvas.DrawPath(builder, brush);
    }

    /// <summary>Draws a button that ends at <paramref name="right"/>. Returns where it starts.</summary>
    private float Button(SKCanvas canvas, string text, float right, float top, HistoryAction action, Take? take, SKColor colour, double at = 0)
    {
        var size = 18 * u;
        var box = new SKRect(right - Font(true, size).MeasureText(text) - 36 * u, top, right, top + 42 * u);
        Fill(canvas, box, box.Contains(Mouse) ? Mix(colour, SKColors.White, 0.18f) : colour, 9 * u);
        Write(canvas, text, box.MidX, box.MidY + size * 0.36f, size, Text, SKTextAlign.Center, true);
        buttons.Add((box, action, take, at));
        return box.Left;
    }
}
