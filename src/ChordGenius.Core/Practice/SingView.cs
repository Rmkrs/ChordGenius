using SkiaSharp;

namespace ChordGenius.Core.Practice;

/// <summary>Sing mode: the melody as bars that pass by, the voice on top of them, and every word at its own note.</summary>
public sealed class SingView : Drawing
{
    private const double SecondsAhead = 4.5;
    private const float NowAt = 0.3f;
    private string notice = "";
    private long noticeAt = long.MinValue / 2;

    public IReadOnlyList<LyricLine> Words { get; set; } = [];
    public bool OnRoli { get; set; }
    public int Record { get; set; }
    public bool IsNewRecord { get; set; }
    /// <summary>Why nobody is listening; null when the microphone is on.</summary>
    public string? NoMicrophone { get; set; }
    /// <summary>What to do right now, for example while the lines are being pointed out.</summary>
    public string? Task { get; set; }

    public void Notice(string text) => (notice, noticeAt) = (text, Environment.TickCount64);

    public void Draw(SKCanvas canvas, int width, int height, PracticeSession session, SingJudge judge)
    {
        var scale = Math.Clamp(height / 1000f, 0.55f, 1.8f);
        canvas.Clear(Background);
        var area = new SKRect(0, 150 * scale, width, height - 20 * scale);
        var now = session.PicturePosition;
        var line = width * NowAt;
        var perSecond = (width - line) / (float)SecondsAhead;
        float X(double at) => line + (float)(at - now) * perSecond;
        var (low, high) = judge.Notes.Count > 0 ? (judge.Notes.Min(n => n.Note.Pitch) - 3, judge.Notes.Max(n => n.Note.Pitch) + 3) : (55, 75);
        var row = area.Height / Math.Max(16, high - low);
        var middle = (low + high) / 2.0;
        float Y(double pitch) => Math.Clamp(area.MidY - (float)(pitch - middle) * row, area.Top + 4, area.Bottom - 4);

        Fill(canvas, area, Lane);
        for (var pitch = low - 12; pitch <= high + 12; pitch++)
            if (Math.Abs(pitch - middle) * row < area.Height / 2) Fill(canvas, new SKRect(0, Y(pitch) - 0.5f, width, Y(pitch) + 0.5f), Text.WithAlpha((byte)(pitch % 12 == 0 ? 40 : 12)));
        foreach (var bar in session.Arrangement.Song.Bars)
            if (bar > now - 2 && bar < now + SecondsAhead) Fill(canvas, new SKRect(X(bar) - 0.5f, area.Top, X(bar) + 0.5f, area.Bottom), Text.WithAlpha(26));

        var thick = Math.Clamp(row * 1.1f, 12 * scale, 30 * scale);
        var freeAbove = float.MinValue;
        foreach (var note in judge.Notes)
        {
            if (note.Note.End < now - 2.5 || note.Note.Start > now + SecondsAhead) continue;
            var y = Y(note.Note.Pitch);
            var box = new SKRect(X(note.Note.Start) + 1, y - thick / 2, X(note.Note.End) - 1, y + thick / 2);
            var gone = note.Note.End < now;
            Fill(canvas, box, gone ? Quiet.WithAlpha(note.Counts ? (byte)60 : (byte)25) : Right.WithAlpha(note.Counts ? (byte)110 : (byte)38), thick / 2);
            if (note.Part > 0 && note.Counts)
            {
                // As long as it goes well it is good; what it was worth in the end colours all of it
                var outlook = judge.Outlook(note);
                var until = gone ? box.Right : Math.Clamp(line, Math.Min(box.Right, box.Left + thick), box.Right);
                Fill(canvas, new SKRect(box.Left, box.Top, until, box.Bottom), (outlook > SungRound.InTune ? Good : outlook > SungRound.Nearly ? Late : Bad).WithAlpha(150), thick / 2);
            }
            if (gone && note.Counts && note.TooSoft && box.Left > freeAbove)
            {
                const string soft = "too soft";
                Write(canvas, soft, box.Left, box.Top - 8 * scale, 17 * scale, Late, SKTextAlign.Left, true);
                freeAbove = box.Left + Font(true, 17 * scale).MeasureText(soft) + 12 * scale;
            }
            if (!gone && note.Counts && note.Note.Start <= now) Outline(canvas, box, SKColors.White.WithAlpha(200), 2 * scale, thick / 2);
        }
        Fill(canvas, new SKRect(line - 1.5f * scale, area.Top, line + 1.5f * scale, area.Bottom), SKColors.White.WithAlpha(150));

        var dot = Math.Max(3 * scale, perSecond * 0.012f);
        SKColor Of(SingJudge.Heard h) => double.IsNaN(h.Off) ? Quiet : Math.Abs(h.Off) <= SingJudge.Right ? Good : Math.Abs(h.Off) <= SingJudge.Near ? Late : Bad;
        foreach (var heard in judge.Trace)
        {
            var x = X(heard.At);
            if (x < 0) continue;
            Fill(canvas, new SKRect(x - dot / 2, Y(heard.Pitch) - 3.5f * scale, x + dot, Y(heard.Pitch) + 3.5f * scale), Of(heard), 3 * scale);
        }
        if (judge.Trace.Count > 0 && judge.Trace[^1] is var latest && now - latest.At < 0.2)
        {
            var r = 11 * scale;
            var at = new SKRect(line - r, Y(latest.Pitch) - r, line + r, Y(latest.Pitch) + r);
            Fill(canvas, at, Of(latest), r);
            Outline(canvas, at, SKColors.White, 2.5f * scale, r);
        }

        if (Words.Count > 0) DrawWords(canvas, judge, now, scale, perSecond, thick, area, X, Y);
        else if (Task is null) Write(canvas, "No words for this song yet: menu Lyrics, Paste the words", width / 2f, area.Bottom - 24 * scale, 22 * scale, Quiet, SKTextAlign.Center);
        DrawHeader(canvas, width, area, scale, session, judge);
        meter = default;
        if (NoMicrophone is null) DrawLevel(canvas, new SKRect(22 * scale, height - 215 * scale, 38 * scale, height - 30 * scale), judge.Level, judge.Threshold, scale);
        const int noticeLasts = 1800;
        var left = noticeAt + noticeLasts - Environment.TickCount64;
        if (left > 0) Banner(canvas, notice, width, area.Bottom - 30 * scale, 26 * scale, (byte)Math.Min(255, left / 2));
    }

    /// <summary>Every syllable right under its note, so there is only one place to look at.</summary>
    private void DrawWords(SKCanvas canvas, SingJudge judge, double now, float scale, float perSecond, float thick, SKRect area, Func<double, float> x, Func<double, float> y)
    {
        const double behind = 2.5, sameMoment = 0.15;
        const float space = 0.28f;
        var next = 0;
        foreach (var line in Words)
        {
            if (line.End < now - behind) continue;
            if (line.Start > now + SecondsAhead) break;
            var syllables = line.Syllables;
            string Shown(int i) => syllables[i].Text + (i + 1 < syllables.Count && !syllables[i + 1].NewWord ? "-" : "");
            // One size for the whole line: as large as the quickest syllable has room for
            var size = 44 * scale;
            for (var i = 0; i + 1 < syllables.Count; i++)
                size = Math.Min(size, (float)(syllables[i + 1].Start - syllables[i].Start) * perSecond / (Font(true, 100).MeasureText(Shown(i)) / 100 + space));
            size = Math.Max(size, 22 * scale);
            var free = float.MinValue;
            for (var i = 0; i < syllables.Count; i++)
            {
                var syllable = syllables[i];
                if (judge.Notes.Count == 0) return;
                double Away(int note) => Math.Abs(judge.Notes[note].Note.Start - syllable.Start);
                while (next + 1 < judge.Notes.Count && judge.Notes[next + 1].Note.Start <= syllable.Start + sameMoment && Away(next + 1) < Away(next)) next++;
                var text = Shown(i);
                // Too quick for its length: a little later rather than on top of the previous one
                var left = Math.Max(x(syllable.Start) + 2 * scale, free);
                var wide = Font(true, size).MeasureText(text);
                free = left + wide + size * space;
                var bottom = Math.Min(y(judge.Notes[next].Note.Pitch) + thick / 2 + size * 0.92f, area.Bottom - size * 0.25f);
                if (free < 0) continue;
                var sung = Math.Clamp((now - syllable.Start) / Math.Max(0.05, syllable.End - syllable.Start), 0, 1);
                Write(canvas, text, left, bottom, size, sung >= 1 ? Quiet : Text, SKTextAlign.Left, true);
                if (sung is <= 0 or >= 1) continue;
                canvas.Save();
                canvas.ClipRect(new SKRect(left - 2, bottom - size * 1.2f, left + wide * (float)sung, bottom + size * 0.4f));
                Write(canvas, text, left, bottom, size, Right, SKTextAlign.Left, true);
                canvas.Restore();
            }
        }
    }

    private const double Softest = -60;
    private SKRect meter;
    private double peak;
    private long peakAt;

    /// <summary>The player has hold of the line on the level meter.</summary>
    public bool MovesThreshold { get; set; }

    /// <summary>On or near the level meter: easy to grab.</summary>
    public bool OnMeter(float x, float y) => !meter.IsEmpty && SKRect.Inflate(meter, meter.Width * 2, meter.Width).Contains(x, y);

    /// <summary>The level (dB) at this height of the meter.</summary>
    public int LevelAt(float y) => (int)Math.Round(Softest * Math.Clamp((y - meter.Top) / meter.Height, 0, 1));

    private void DrawLevel(SKCanvas canvas, SKRect box, double level, double threshold, float scale)
    {
        const int keepPeak = 3000;
        meter = box;
        static double Db(double loud) => Math.Log10(Math.Max(loud, 1e-6)) * 20;
        float Y(double loud) => box.Bottom - box.Height * (float)Math.Clamp(1 - Db(loud) / Softest, 0, 1);
        if (level >= peak || Environment.TickCount64 - peakAt > keepPeak) (peak, peakAt) = (level, Environment.TickCount64);
        Fill(canvas, new SKRect(0, box.Top - 14 * scale, box.Right + 62 * scale, box.Bottom + 10 * scale), Background.WithAlpha(240), 8 * scale);
        Fill(canvas, box, Lane, 5);
        Fill(canvas, new SKRect(box.Left, Y(level), box.Right, box.Bottom), Db(level) > -3 ? Bad : level < threshold ? Quiet : Good, 5);
        // The loudest of the last seconds
        Fill(canvas, new SKRect(box.Left, Y(peak) - scale, box.Right, Y(peak) + scale), peak < threshold ? Quiet : Good);
        // Louder than this line counts
        var limit = Y(threshold);
        var thick = (MovesThreshold ? 2.5f : 1.5f) * scale;
        Fill(canvas, new SKRect(box.Left - 7 * scale, limit - thick, box.Right + 7 * scale, limit + thick), Text, thick);
        Write(canvas, MovesThreshold ? $"{Db(threshold):0} dB: only louder counts" : $"{Db(threshold):0} dB", box.Right + 13 * scale, limit + 5 * scale, 15 * scale, MovesThreshold ? Text : Quiet, SKTextAlign.Left, MovesThreshold);
    }

    private void DrawHeader(SKCanvas canvas, int width, SKRect area, float scale, PracticeSession session, SingJudge judge)
    {
        var done = (float)Math.Clamp(session.Position / Math.Max(1, session.Arrangement.Length), 0, 1);
        Fill(canvas, new SKRect(0, 0, width, 4 * scale), Text.WithAlpha(30));
        Fill(canvas, new SKRect(0, 0, width * done, 4 * scale), Right);
        Write(canvas, session.Arrangement.Song.Title, 18 * scale, 40 * scale, 24 * scale, Text.WithAlpha(220), SKTextAlign.Left, true);
        if (NoMicrophone is { } why) Write(canvas, why, 18 * scale, 70 * scale, 18 * scale, Late, SKTextAlign.Left);
        else
        {
            Write(canvas, $"{judge.Points:N0}", width - 18 * scale, 58 * scale, 52 * scale, Text, SKTextAlign.Right, true);
            Write(canvas, judge.GoodPhrases > 1 ? $"{judge.Percent:0}% in tune  ·  {judge.GoodPhrases} good lines in a row" : $"{judge.Percent:0}% in tune", width - 18 * scale, 86 * scale, 20 * scale, judge.GoodPhrases > 1 ? Good : Quiet, SKTextAlign.Right, true);
            if (Record > 0) Write(canvas, $"record {Record:N0}", width - 18 * scale, 112 * scale, 17 * scale, Quiet, SKTextAlign.Right);
            var (text, part, at) = judge.LastPhrase;
            var age = (session.Position - at) / 1.6;
            if (age is >= 0 and < 1 && text.Length > 0)
                Write(canvas, text, width * NowAt, 125 * scale, 48 * scale, (part > 0.78 ? Good : part > 0.6 ? Right : Late).WithAlpha((byte)(255 * (1 - age))), SKTextAlign.Center, true);
        }

        string? message = null;
        if (Task is not null) message = Task;
        else if (session.Finished) message = NoMicrophone is null && judge.WholeSong ? $"{(IsNewRecord ? "New record!  " : "")}{judge.Points:N0} of {SingJudge.Best:N0} points  ·  {judge.Percent:0}% in tune" : "Well done!";
        else if (session.Paused) message = OnRoli ? "Press  >  to sing" : "Press space to sing";
        else if (session.Position < 0) message = $"{Math.Ceiling(-session.Position / session.Speed)}";
        if (message is not null) Banner(canvas, message, width, Task is null ? area.MidY : area.Top + 60 * scale, 34 * scale, 255);
    }
}
