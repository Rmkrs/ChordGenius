using SkiaSharp;

namespace ChordGenius.Core.Practice;

public enum SungAction { Select, SingFrom, Remove, Close, Compare }

/// <summary>Draws the earlier rounds of a song that was sung: the list, the lines that went least well, and every note of the song.</summary>
public sealed class SungHistoryView : HistoryDrawing
{
    private readonly List<(SKRect Area, SungAction Action, SungRound? Round, double At)> buttons = [];
    private float scroll;

    /// <summary>The round that the selected one is compared with, if any.</summary>
    public SungRound? ComparedWith { get; set; }
    /// <summary>The round that was sung a moment ago, and the record until then (0 = none): the screen is its result.</summary>
    public (SungRound Round, int RecordBefore)? Result { get; set; }
    public bool OnRoli { get; set; }
    public void Scroll(int steps) => scroll -= steps * 70 * u;
    /// <summary>Back to the top of the list.</summary>
    public void Open() => scroll = 0;

    /// <summary>What is under the mouse; for singing with the time in the song to start at.</summary>
    public (SungAction Action, SungRound? Round, double At)? At(float x, float y)
    {
        for (var i = buttons.Count - 1; i >= 0; i--)
            if (buttons[i].Area.Contains(x, y)) return (buttons[i].Action, buttons[i].Round, buttons[i].At);
        return null;
    }

    private static SKColor Colour(double part) => part > SungRound.InTune ? Good : part > SungRound.Nearly ? Late : part > 0 ? Bad : Quiet.WithAlpha(110);

    /// <param name="rounds">Newest first.</param>
    public void Draw(SKCanvas canvas, int width, int height, string title, IReadOnlyList<SungRound> rounds, SungRound? selected, IReadOnlyList<LyricLine> words, double length, DateTime now)
    {
        u = Math.Clamp(Math.Min(height / 1000f, width / 1500f), 0.5f, 2f);
        buttons.Clear();
        canvas.Clear(Background);
        var margin = 28 * u;
        Write(canvas, title, margin, 52 * u, 32 * u, Text, SKTextAlign.Left, true);
        Button(canvas, "Back", width - margin, 30 * u, SungAction.Close);
        if (Result is not null) Write(canvas, OnRoli ? ">  or space = sing it again" : "space = sing it again", width - margin - 125 * u, 57 * u, 18 * u, Quiet, SKTextAlign.Right);
        if (rounds.MaxBy(r => r.Points) is not { } record || selected is null)
        {
            Write(canvas, "Nothing here yet", width / 2f, height * 0.45f, 34 * u, Text, SKTextAlign.Center, true);
            Write(canvas, "Sing this song from beginning to end, and the round appears here.", width / 2f, height * 0.45f + 38 * u, 19 * u, Quiet, SKTextAlign.Center);
            return;
        }
        if (ComparedWith is not null) Write(canvas, "Click the round to compare with", margin, 82 * u, 18 * u, Earlier, SKTextAlign.Left);
        else Write(canvas, $"Sung {rounds.Count} time{(rounds.Count == 1 ? "" : "s")}  ·  record {record.Points:N0}, {HistoryView.When(record.At, now)}", margin, 82 * u, 18 * u, Quiet, SKTextAlign.Left);
        var top = 108 * u;
        var listWidth = Math.Clamp(width * 0.29f, 330 * u, 520 * u);
        DrawList(canvas, new SKRect(margin, top, margin + listWidth, height - margin), rounds, selected, record, now);
        var detail = new SKRect(margin * 2 + listWidth, top, width - margin, height - margin);
        if (ComparedWith is null)
        {
            DrawRound(canvas, detail, selected, words, length, now);
            if (rounds.Count > 1) Button(canvas, "Compare...", detail.Right, detail.Top + 6 * u, SungAction.Compare);
            return;
        }
        var (earlier, later) = ComparedWith.At < selected.At ? (ComparedWith, selected) : (selected, ComparedWith);
        var facts = new List<(string, string, string)> { ("speed", $"{earlier.Speed * 100:0}%", $"{later.Speed * 100:0}%"), ("in tune", $"{earlier.Percent:0}%", $"{later.Percent:0}%") };
        var (linesThen, linesNow) = (earlier.Lines(words), later.Lines(words));
        if (linesThen.Count > 0 && linesNow.Count > 0) facts.Add(("good lines", $"{linesThen.Count(l => l.Part > SungRound.GoodLine)}", $"{linesNow.Count(l => l.Part > SungRound.GoodLine)} of {linesNow.Count}"));
        DrawComparison(canvas, detail, (HistoryView.When(earlier.At, now), earlier.Points), (HistoryView.When(later.At, now), later.Points), facts,
            Comparison.Lines(earlier, later, words), "line", "click = sing it from there", length, (area, at) => buttons.Add((area, SungAction.SingFrom, later, at)));
        Button(canvas, "Stop comparing", detail.Right, detail.Top + 6 * u, SungAction.Compare);
    }

    private void DrawList(SKCanvas canvas, SKRect area, IReadOnlyList<SungRound> rounds, SungRound selected, SungRound record, DateTime now)
    {
        if (rounds.Count > 1)
        {
            DrawProgress(canvas, new SKRect(area.Left, area.Top, area.Right, area.Top + 120 * u), rounds, selected);
            area.Top += 134 * u;
        }
        var row = 74 * u;
        scroll = Math.Clamp(scroll, 0, Math.Max(0, rounds.Count * row - area.Height));
        canvas.Save();
        canvas.ClipRect(area);
        for (var i = 0; i < rounds.Count; i++)
        {
            var round = rounds[i];
            var box = new SKRect(area.Left, area.Top + i * row - scroll, area.Right, area.Top + (i + 1) * row - scroll - 8 * u);
            if (box.Bottom < area.Top || box.Top > area.Bottom) continue;
            var (hover, chosen, best) = (box.Contains(Mouse) && area.Contains(Mouse), ReferenceEquals(round, selected), ReferenceEquals(round, record));
            Fill(canvas, box, chosen ? PanelLight : hover ? Mix(Panel, PanelLight, 0.5f) : Panel, 10 * u);
            if (chosen) Fill(canvas, new SKRect(box.Left, box.Top + 12 * u, box.Left + 4 * u, box.Bottom - 12 * u), Right, 2 * u);
            if (ReferenceEquals(round, ComparedWith)) Outline(canvas, box, Earlier, 2 * u, 10 * u);
            buttons.Add((SKRect.Intersect(box, area), SungAction.Select, round, 0));
            Write(canvas, HistoryView.When(round.At, now), box.Left + 18 * u, box.Top + 28 * u, 19 * u, Text, SKTextAlign.Left, true);
            Write(canvas, $"{round.Speed * 100:0}%  ·  {round.Percent:0}% in tune", box.Left + 18 * u, box.Top + 51 * u, 16 * u, Quiet, SKTextAlign.Left);
            var right = box.Right - 18 * u;
            if (hover)
            {
                var cross = new SKRect(box.Right - 44 * u, box.Top + 8 * u, box.Right - 8 * u, box.Bottom - 8 * u);
                Fill(canvas, cross, cross.Contains(Mouse) ? Bad : Background.WithAlpha(120), 8 * u);
                Write(canvas, "×", cross.MidX, cross.MidY + 9 * u, 26 * u, Text, SKTextAlign.Center, true);
                buttons.Add((SKRect.Intersect(cross, area), SungAction.Remove, round, 0));
                right = cross.Left - 12 * u;
            }
            Write(canvas, $"{round.Points:N0}", right, box.Top + 30 * u, 23 * u, best ? Late : Text, SKTextAlign.Right, true);
            if (best) Write(canvas, "record", right, box.Top + 51 * u, 16 * u, Late, SKTextAlign.Right);
        }
        canvas.Restore();
    }

    /// <summary>One bar per round, oldest first.</summary>
    private void DrawProgress(SKCanvas canvas, SKRect area, IReadOnlyList<SungRound> rounds, SungRound selected)
    {
        const int most = 40;
        Fill(canvas, area, Panel, 10 * u);
        Write(canvas, "Your progress", area.Left + 18 * u, area.Top + 25 * u, 16 * u, Quiet, SKTextAlign.Left);
        var shown = rounds.Take(most).Reverse().ToList();
        var chart = new SKRect(area.Left + 18 * u, area.Top + 36 * u, area.Right - 18 * u, area.Bottom - 14 * u);
        var step = Math.Min(chart.Width / shown.Count, 34 * u);
        var highest = Math.Max(1, shown.Max(r => r.Points));
        for (var i = 0; i < shown.Count; i++)
        {
            var left = chart.Left + i * step;
            var hit = new SKRect(left, chart.Top, left + step - Math.Min(4 * u, step * 0.25f), chart.Bottom);
            var bar = new SKRect(hit.Left, chart.Bottom - Math.Max(3 * u, chart.Height * shown[i].Points / highest), hit.Right, chart.Bottom);
            Fill(canvas, bar, ReferenceEquals(shown[i], selected) ? Right : ReferenceEquals(shown[i], ComparedWith) ? Earlier : Mix(Right, Panel, hit.Contains(Mouse) ? 0.3f : 0.6f), 3 * u);
            buttons.Add((hit, SungAction.Select, shown[i], 0));
        }
    }

    private void DrawRound(SKCanvas canvas, SKRect area, SungRound round, IReadOnlyList<LyricLine> words, double length, DateTime now)
    {
        Write(canvas, $"{round.Points:N0}", area.Left, area.Top + 48 * u, 58 * u, Text, SKTextAlign.Left, true);
        var after = area.Left + Font(true, 58 * u).MeasureText($"{round.Points:N0}") + 16 * u;
        var most = $"of {SingJudge.Best:N0} points";
        Write(canvas, most, after, area.Top + 48 * u, 24 * u, Quiet, SKTextAlign.Left);
        if (Result is { } result && ReferenceEquals(result.Round, round) && result.RecordBefore > 0)
        {
            var more = round.Points - result.RecordBefore;
            Write(canvas, more > 0 ? $"New record!  +{more:N0}" : $"{-more:N0} below your record", after + Font(false, 24 * u).MeasureText(most) + 34 * u, area.Top + 48 * u, (more > 0 ? 34 : 24) * u, more > 0 ? Late : Quiet, SKTextAlign.Left, more > 0);
        }
        var lines = round.Lines(words);
        var facts = new List<string> { HistoryView.When(round.At, now), $"{round.Speed * 100:0}%", $"{round.Percent:0}% in tune" };
        if (lines.Count > 0) facts.Add($"{lines.Count(l => l.Part > SungRound.GoodLine)} of {lines.Count} lines good");
        Write(canvas, string.Join("  ·  ", facts), area.Left, area.Top + 80 * u, 18 * u, Quiet, SKTextAlign.Left);
        var top = area.Top + 106 * u;
        if (round.Notes is not { Count: > 0 } notes)
        {
            var empty = new SKRect(area.Left, top, area.Right, top + 110 * u);
            Fill(canvas, empty, Panel, 12 * u);
            Write(canvas, "Only the score of this round was kept", empty.Left + 22 * u, empty.Top + 46 * u, 21 * u, Text, SKTextAlign.Left, true);
            Write(canvas, "Rounds from now on also show every line and every note.", empty.Left + 22 * u, empty.Top + 76 * u, 17 * u, Quiet, SKTextAlign.Left);
            return;
        }

        const int atMost = 6;
        var weakest = lines.Where(l => l.Part <= SungRound.InTune).OrderBy(l => l.Part).Take(atMost).OrderBy(l => l.Line.Start).ToList();
        if (lines.Count > 0)
        {
            var row = 46 * u;
            var panel = new SKRect(area.Left, top, area.Right, top + 62 * u + Math.Max(1, weakest.Count) * row);
            Fill(canvas, panel, Panel, 12 * u);
            Write(canvas, weakest.Count == 0 ? "Every line went well!" : "Lines to work on", panel.Left + 22 * u, panel.Top + 34 * u, 21 * u, Text, SKTextAlign.Left, true);
            if (weakest.Count > 0) Write(canvas, "click = sing it from there", panel.Right - 22 * u, panel.Top + 34 * u, 16 * u, Quiet, SKTextAlign.Right);
            for (var i = 0; i < weakest.Count; i++)
            {
                var (line, part) = weakest[i];
                var box = new SKRect(panel.Left + 12 * u, panel.Top + 50 * u + i * row, panel.Right - 12 * u, panel.Top + 50 * u + (i + 1) * row);
                if (box.Contains(Mouse)) Fill(canvas, box, PanelLight, 8 * u);
                buttons.Add((box, SungAction.SingFrom, round, line.Start));
                Write(canvas, $"{TimeSpan.FromSeconds(line.Start):m':'ss}", box.Left + 10 * u, box.MidY + 6 * u, 16 * u, Quiet, SKTextAlign.Left);
                Write(canvas, $"{part * 100:0}%", box.Left + 130 * u, box.MidY + 7 * u, 20 * u, Colour(part), SKTextAlign.Right, true);
                var gauge = new SKRect(box.Left + 146 * u, box.MidY - 5 * u, box.Left + 266 * u, box.MidY + 5 * u);
                Fill(canvas, gauge, Lane, 5 * u);
                if (part > 0) Fill(canvas, new SKRect(gauge.Left, gauge.Top, gauge.Left + Math.Max(10 * u, gauge.Width * (float)part), gauge.Bottom), Colour(part), 5 * u);
                Write(canvas, line.Text, box.Left + 288 * u, box.MidY + 7 * u, 20 * u, Text, SKTextAlign.Left);
                var lost = notes.Where(n => n.Start >= line.Start - 0.05 && n.Start < line.End - 0.01 && n.Part <= SungRound.Nearly).ToList();
                if (lost.Count > 0 && lost.Count(n => n.TooSoft) * 2 >= lost.Count) Write(canvas, "right pitch, too soft", box.Right - 10 * u, box.MidY + 6 * u, 16 * u, Late, SKTextAlign.Right);
            }
            top = panel.Bottom + 16 * u;
        }
        DrawSong(canvas, new SKRect(area.Left, top, area.Right, area.Bottom), round, notes, lines, Math.Max(length, notes[^1].Start + notes[^1].Length));
    }

    /// <summary>The melody from beginning to end, every note in the colour of how it was sung.</summary>
    private void DrawSong(SKCanvas canvas, SKRect area, SungRound round, IReadOnlyList<SungMark> notes, IReadOnlyList<(LyricLine Line, double Part)> lines, double length)
    {
        Fill(canvas, area, Panel, 12 * u);
        Write(canvas, "Through the song", area.Left + 22 * u, area.Top + 34 * u, 21 * u, Text, SKTextAlign.Left, true);
        Write(canvas, "click = sing it from there", area.Right - 22 * u, area.Top + 34 * u, 16 * u, Quiet, SKTextAlign.Right);
        var inside = new SKRect(area.Left + 22 * u, area.Top + 54 * u, area.Right - 22 * u, area.Bottom - 44 * u);
        float X(double at) => inside.Left + (float)(Math.Clamp(at / length, 0, 1) * inside.Width);
        var (low, high) = (notes.Min(n => n.Pitch), notes.Max(n => n.Pitch));
        var row = inside.Height / (high - low + 3);
        var thick = Math.Clamp(row * 0.8f, 5 * u, 18 * u);
        var hover = inside.Contains(Mouse);
        var time = (Mouse.X - inside.Left) / inside.Width * length;
        var pointed = hover ? lines.FirstOrDefault(l => l.Line.Start - 0.3 <= time && l.Line.End + 0.3 >= time) : default;
        if (pointed.Line is { } at) Fill(canvas, new SKRect(X(at.Start) - 3 * u, inside.Top, X(at.End) + 3 * u, inside.Bottom), PanelLight, 6 * u);
        foreach (var note in notes)
        {
            var y = inside.Bottom - (note.Pitch - low + 1.5f) * row;
            Fill(canvas, new SKRect(X(note.Start), y - thick / 2, Math.Max(X(note.Start) + 2 * u, X(note.Start + note.Length) - u), y + thick / 2), Colour(note.Part), Math.Min(thick / 2, 3 * u));
        }

        var legend = inside.Left;
        var bottom = area.Bottom - 15 * u;
        foreach (var (name, part, count) in new[]
        {
            ("in tune", 1.0, notes.Count(n => n.Part > SungRound.InTune)), ("partly", 0.6, notes.Count(n => n.Part is > SungRound.Nearly and <= SungRound.InTune)),
            ("mostly off", 0.1, notes.Count(n => n.Part is > 0 and <= SungRound.Nearly)), ("missed", 0, notes.Count(n => n.Part <= 0)),
        })
        {
            Fill(canvas, new SKRect(legend, bottom - 11 * u, legend + 12 * u, bottom + u), Colour(part), 3 * u);
            Write(canvas, $"{count} {name}", legend + 19 * u, bottom, 16 * u, Quiet, SKTextAlign.Left);
            legend += Font(false, 16 * u).MeasureText($"{count} {name}") + 46 * u;
        }
        // From the beginning of a line, not from the middle of a word
        buttons.Add((inside, SungAction.SingFrom, round, pointed.Line?.Start ?? time));
        if (!hover) return;
        Fill(canvas, new SKRect(Mouse.X, inside.Top, Mouse.X + 1.5f * u, inside.Bottom), Text.WithAlpha(120));
        var tip = $"{TimeSpan.FromSeconds(time):m':'ss}" + (pointed.Line is null ? "" : $"  ·  {pointed.Line.Text}  ·  {pointed.Part * 100:0}%");
        var half = Font(true, 17 * u).MeasureText(tip) / 2 + 12 * u;
        var middle = Math.Clamp(Mouse.X, inside.Left + half, Math.Max(inside.Left + half, inside.Right - half));
        var bubble = Math.Max(inside.Top + 16 * u, Mouse.Y - 34 * u);
        Fill(canvas, new SKRect(middle - half, bubble - 15 * u, middle + half, bubble + 15 * u), Background.WithAlpha(240), 8 * u);
        Write(canvas, tip, middle, bubble + 6 * u, 17 * u, Text, SKTextAlign.Center, true);
    }

    private void Button(SKCanvas canvas, string text, float right, float top, SungAction action)
    {
        var size = 18 * u;
        var box = new SKRect(right - Font(true, size).MeasureText(text) - 36 * u, top, right, top + 42 * u);
        Fill(canvas, box, box.Contains(Mouse) ? Mix(PanelLight, SKColors.White, 0.18f) : PanelLight, 9 * u);
        Write(canvas, text, box.MidX, box.MidY + size * 0.36f, size, Text, SKTextAlign.Center, true);
        buttons.Add((box, action, null, 0));
    }
}
