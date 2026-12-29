using SkiaSharp;

namespace ChordGenius.Core.Practice;

/// <summary>Draws a <see cref="PracticeSession"/>: notes fall towards a line, with the keyboard below it.</summary>
public sealed class PracticeView : Drawing
{
    private string notice = "";
    private long noticeAt = long.MinValue / 2;

    /// <summary>The words to show above the falling notes; empty for none.</summary>
    public IReadOnlyList<LyricLine> Words { get; set; } = [];
    /// <summary>The player has a Roli: name its own buttons, because that is where the hands are.</summary>
    public bool OnRoli { get; set; }
    /// <summary>The trouble spot that comes after this loop, for example "bars 3-4"; null when none are left.</summary>
    public string? NextLoop { get; set; }
    /// <summary>Shows a short message for a moment.</summary>
    public void Notice(string text) => (notice, noticeAt) = (text, Environment.TickCount64);

    /// <summary>The best score ever for this song, 0 if there is none.</summary>
    public int Record { get; set; }
    /// <summary>The round that just ended was the best one.</summary>
    public bool IsNewRecord { get; set; }
    /// <summary>Shown while a take is played back.</summary>
    public string ReplayTitle { get; set; } = "";

    /// <summary>Seconds of the song visible above the line.</summary>
    public double Ahead { get; set; } = 3;

    public void Draw(SKCanvas canvas, int width, int height, PracticeSession session, double now)
    {
        var song = session.Arrangement;
        var scale = Math.Clamp(height / 1000f, 0.55f, 1.8f);
        var layout = new Layout(song.Range, width);
        var keyboardTop = height - Math.Clamp(layout.WhiteWidth * 4.2f, 90 * scale, height * 0.24f);
        var pixelsPerSecond = keyboardTop / Ahead;
        float Y(double time) => (float)(keyboardTop - (time - session.PicturePosition) * pixelsPerSecond);
        canvas.Clear(Background);

        DrawLanes(canvas, song, layout, keyboardTop);
        DrawBars(canvas, song, session, width, keyboardTop, scale, Y);

        canvas.Save();
        canvas.ClipRect(new SKRect(0, 0, width, keyboardTop));
        var waiting = session.WaitingFor().ToHashSet();
        foreach (var target in song.Targets)
        {
            if (target.Start > session.PicturePosition + Ahead + 0.1) break;
            if (target.End < session.PicturePosition - 0.3 && !waiting.Contains(target)) continue;
            DrawTarget(canvas, target, layout, session, waiting.Contains(target), keyboardTop, scale, now, Y);
        }
        if (session.Replay is { } take) DrawPresses(canvas, take, layout, session, scale, Y);
        canvas.Restore();

        DrawLine(canvas, width, keyboardTop, scale, session.Frozen, now);
        DrawKeyboard(canvas, song, layout, session, keyboardTop, height, scale, now);
        DrawHits(canvas, song, layout, session, keyboardTop, scale);
        if (Words.Count > 0) DrawLyrics(canvas, Words, session.PicturePosition, session.Pace, width / 2f, width * 0.6f, 62 * scale, 36 * scale, panel: true);
        DrawHeader(canvas, session, width, keyboardTop, scale, waiting);
        const int noticeLasts = 1800;
        var left = noticeAt + noticeLasts - Environment.TickCount64;
        if (left > 0) Banner(canvas, notice, width, keyboardTop - 60 * scale, 26 * scale, (byte)Math.Min(255, left / 2));
    }

    public void DrawMessage(SKCanvas canvas, int width, int height, string title, string text)
    {
        var scale = Math.Clamp(height / 1000f, 0.55f, 1.8f);
        canvas.Clear(Background);
        Write(canvas, title, width / 2f, height * 0.45f, 40 * scale, Text, SKTextAlign.Center, true);
        Write(canvas, text, width / 2f, height * 0.45f + 44 * scale, 20 * scale, Quiet, SKTextAlign.Center);
    }

    private void DrawLanes(SKCanvas canvas, Arrangement song, Layout layout, float bottom)
    {
        for (var key = song.Range.Low; key <= song.Range.High; key++)
        {
            if (Chord.IsBlack(key)) continue;
            var r = layout.Key(key);
            Fill(canvas, new SKRect(r.Left + 0.5f, 0, r.Right - 0.5f, bottom), key < song.Split ? ChordLane : Lane);
        }
        for (var key = song.Range.Low; key <= song.Range.High; key++)
        {
            if (!Chord.IsBlack(key)) continue;
            var r = layout.Key(key);
            Fill(canvas, new SKRect(r.Left, 0, r.Right, bottom), Background.WithAlpha(150));
        }
        if (song.Split > song.Range.Low)
        {
            var x = layout.Key(song.Split).Left;
            Fill(canvas, new SKRect(x - 1, 0, x + 1, bottom), Left.WithAlpha(70));
        }
    }

    private void DrawBars(SKCanvas canvas, Arrangement song, PracticeSession session, int width, float bottom, float scale, Func<double, float> y)
    {
        if (session.Loop is { } loop)
            foreach (var edge in new[] { loop.From, loop.To })
                if (edge >= session.PicturePosition && edge <= session.PicturePosition + Ahead) Fill(canvas, new SKRect(0, y(edge) - 2 * scale, width, y(edge) + 2 * scale), Good.WithAlpha(150));
        for (var i = 0; i < song.Song.Bars.Count; i++)
        {
            var at = song.Song.Bars[i];
            if (at < session.PicturePosition || at > session.PicturePosition + Ahead) continue;
            Fill(canvas, new SKRect(0, y(at) - 0.5f, width, y(at) + 0.5f), Text.WithAlpha(34));
            Write(canvas, $"{i + 1}", width - 8 * scale, y(at) - 5 * scale, 13 * scale, Quiet.WithAlpha(150), SKTextAlign.Right);
        }
    }

    private void DrawTarget(SKCanvas canvas, Target target, Layout layout, PracticeSession session, bool isWaiting, float line, float scale, double now, Func<double, float> y)
    {
        var mine = session.IsMine(target);
        var bottom = y(target.Start);
        var top = Math.Min(y(target.End) + 3 * scale, bottom - 10 * scale);
        var radius = 6 * scale;
        var pulse = isWaiting ? 0.5f + 0.5f * (float)Math.Sin(now / 130) : 0;
        SKRect? all = null;
        foreach (var key in target.Keys)
        {
            var black = Chord.IsBlack(key);
            var r = layout.Key(key);
            var inset = black ? 1.5f : Math.Max(2, layout.WhiteWidth * 0.07f);
            var block = new SKRect(r.Left + inset, top, r.Right - inset, bottom);
            all = all is { } a ? SKRect.Union(a, block) : block;

            var colour = target.IsChord ? black ? LeftBlack : Left : black ? RightBlack : Right;
            if (target.State == TargetState.Missed) colour = Bad.WithAlpha(120);
            else if (!mine) colour = colour.WithAlpha(70);
            else if (session.IsHolding(target)) colour = Mix(colour, SKColors.White, 0.45f + 0.12f * (float)Math.Sin(now / 90));
            else if (target.State == TargetState.Hit) colour = target.HeldUntil > -1 && target.HeldUntil < target.End - 0.001 ? colour.WithAlpha(120) : Mix(colour, SKColors.White, 0.35f);
            Fill(canvas, block, colour, radius);
            if (session.IsHolding(target)) Outline(canvas, block, Good.WithAlpha(200), 2.5f * scale, radius);
            if (isWaiting) Outline(canvas, block, SKColors.White.WithAlpha((byte)(110 + 145 * pulse)), 3 * scale, radius);

            if (target.IsChord) continue;
            var size = Math.Min(layout.WhiteWidth * 0.52f, 24 * scale);
            if (Math.Min(bottom, line) - top > size * 1.1f)
                Write(canvas, target.Label, block.MidX, Math.Min(bottom, line) - size * 0.35f, black ? size * 0.8f : size, !mine ? Text.WithAlpha(120) : black ? SKColors.White : new SKColor(0x06, 0x12, 0x1C), SKTextAlign.Center, true);
        }
        if (target.IsChord && all is { } group)
        {
            // The name sits just above the keys and waits at the line as long as the chord lasts
            var size = 26 * scale;
            var font = Font(true, size);
            var half = font.MeasureText(target.Label) / 2 + 10 * scale;
            var middle = Math.Clamp(group.MidX, half + 2, layout.Width - half - 2);
            var baseline = Math.Max(Math.Min(bottom, line) - 14 * scale, top + size * 1.2f);
            Fill(canvas, new SKRect(middle - half, baseline - size * 0.95f, middle + half, baseline + size * 0.32f), Background.WithAlpha((byte)(mine ? 225 : 120)), 8 * scale);
            Write(canvas, target.Label, middle, baseline, size, target.State == TargetState.Missed ? Bad : Mix(Left, SKColors.White, 0.3f).WithAlpha((byte)(mine ? 255 : 110)), SKTextAlign.Center, true);
        }
    }

    private Take? pressesOf;
    private readonly List<(int Key, double From, double To, SKColor Colour)> presses = [];

    /// <summary>In a replay: narrow bars for the keys as they were really pressed, on top of the notes as they should have been.</summary>
    private void DrawPresses(SKCanvas canvas, Take take, Layout layout, PracticeSession session, float scale, Func<double, float> y)
    {
        if (pressesOf != take)
        {
            pressesOf = take;
            presses.Clear();
            var hits = take.Notes.Where(n => n.Hit && !n.IsChord).ToLookup(n => n.Key);
            var down = new Dictionary<int, TakeEvent>();
            void Add(TakeEvent press, double until)
            {
                var hit = press.Left ? null : hits[press.A].FirstOrDefault(n => Math.Abs(n.HitAt - press.At) < 0.001);
                presses.Add((press.A, press.At, until, press.Left ? SKColors.White : hit is null ? Bad : Math.Abs(hit.Late) > PracticeSession.Perfect ? Late : Good));
            }
            foreach (var e in take.Events.Where(e => e.Kind == TakeEventKind.Key))
            {
                if (down.Remove(e.A, out var before)) Add(before, e.At);
                if (e.Down) down[e.A] = e;
            }
            foreach (var press in down.Values) Add(press, take.Length);
        }
        foreach (var (key, from, to, colour) in presses)
        {
            if (from > session.PicturePosition + Ahead || to < session.PicturePosition || !session.Arrangement.Range.Contains(key)) continue;
            var r = layout.Key(key);
            var half = Math.Max(3, layout.WhiteWidth * 0.09f);
            var middle = r.Right - half * 1.9f; // beside the name of the note
            var bar = new SKRect(middle - half, y(to), middle + half, y(from));
            Fill(canvas, bar, colour, half);
            Outline(canvas, bar, Background.WithAlpha(230), 2 * scale, half);
        }
    }

    private void DrawLine(SKCanvas canvas, int width, float y, float scale, bool frozen, double now)
    {
        var glow = frozen ? (byte)(120 + 100 * Math.Sin(now / 130)) : (byte)60;
        Fill(canvas, new SKRect(0, y - 7 * scale, width, y), SKColors.White.WithAlpha((byte)(glow / 5)));
        Fill(canvas, new SKRect(0, y - 2.5f * scale, width, y), SKColors.White.WithAlpha((byte)(140 + glow / 3)));
    }

    private void DrawKeyboard(SKCanvas canvas, Arrangement song, Layout layout, PracticeSession session, float top, int height, float scale, double now)
    {
        Fill(canvas, new SKRect(0, top, layout.Width, height), SKColors.Black);
        var start = session.StartKeys();
        var next = start.Count > 0 ? start : session.Lights();
        var strength = start.Count > 0 ? 0.1f + 0.9f * (float)session.Pulse : 0.75f;
        var wrong = now - session.Wrong.At < 350 ? session.Wrong.Key : -1;
        foreach (var blackKeys in new[] { false, true })
            for (var key = song.Range.Low; key <= song.Range.High; key++)
            {
                if (Chord.IsBlack(key) != blackKeys) continue;
                var r = layout.Key(key);
                var rect = blackKeys ? new SKRect(r.Left, top, r.Right, top + (height - top) * 0.62f) : new SKRect(r.Left + 0.75f, top, r.Right - 0.75f, height - 1);
                var leftHand = key < song.Split;
                var accent = leftHand ? Left : Right;
                var colour = blackKeys ? new SKColor(0x1B, 0x1D, 0x26) : new SKColor(0xD9, 0xDB, 0xE2);
                if (next.Contains(key)) colour = Mix(colour, accent, start.Count > 0 || blackKeys ? strength : 0.55f);
                if (session.Pressed.Contains(key)) colour = key == wrong ? Bad : Mix(accent, SKColors.White, 0.25f);
                Fill(canvas, rect, colour, 5 * scale);
                if (blackKeys) Outline(canvas, rect, SKColors.Black, 1.5f, 5 * scale);
                if (blackKeys || layout.WhiteWidth < 14) continue;
                var isC = key % 12 == 0;
                var size = Math.Min(layout.WhiteWidth * 0.42f, 19 * scale);
                Write(canvas, isC ? $"C{key / 12 - 1}" : Letters[key % 12], rect.MidX, height - 9 * scale, size, new SKColor(0x30, 0x34, 0x40).WithAlpha((byte)(isC ? 255 : 120)), SKTextAlign.Center, isC);
            }
    }

    private void DrawHits(SKCanvas canvas, Arrangement song, Layout layout, PracticeSession session, float line, float scale)
    {
        const double lasts = 0.35;
        foreach (var target in song.Targets)
        {
            if (target.Start > session.Position + 1) break;
            var age = session.Position - target.HitAt;
            if (target.HitAt <= -1 || target.State != TargetState.Hit || age < 0 || age > lasts || !session.IsMine(target)) continue;
            var fade = 1 - (float)(age / lasts);
            foreach (var key in target.Keys)
            {
                var r = layout.Key(key);
                var grow = (1 - fade) * 26 * scale;
                Fill(canvas, new SKRect(r.Left - grow, line - 5 * scale - grow, r.Right + grow, line + 4 * scale), Good.WithAlpha((byte)(170 * fade)), 10 * scale);
            }
        }
        if (session.Replay is not null) DrawTimings(canvas, song, layout, session, line, scale);
    }

    private readonly Dictionary<Target, SKRect> timings = [];

    /// <summary>In a replay: how early or late each note was, next to the note and never on top of another one.</summary>
    private void DrawTimings(SKCanvas canvas, Arrangement song, Layout layout, PracticeSession session, float line, float scale)
    {
        const double lasts = 0.6;
        double Age(Target t) => session.Position - t.HitAt;
        foreach (var old in timings.Keys.Where(t => t.State != TargetState.Hit || Age(t) is < 0 or > lasts).ToList()) timings.Remove(old);
        foreach (var target in song.Targets)
        {
            if (target.Start > session.Position + 1) break;
            if (target.HitAt <= -1 || target.State != TargetState.Hit || Age(target) is < 0 or > lasts || !session.IsMine(target)) continue;
            var late = (target.HitAt - target.Start) / target.Speed;
            var perfect = Math.Abs(late) <= PracticeSession.Perfect;
            var says = perfect ? "perfect" : $"{Math.Abs(late) * 1000:0} ms {(late > 0 ? "late" : "early")}";
            var size = 19 * scale;
            if (!timings.TryGetValue(target, out var box))
                timings[target] = box = FreeSpot(target, Font(true, size).MeasureText(says) + 18 * scale);
            var alpha = (byte)(255 * Math.Min(1, (1 - Age(target) / lasts) * 2.5));
            Fill(canvas, box, Background.WithAlpha((byte)(alpha * 0.85)), 7 * scale);
            Write(canvas, says, box.MidX, box.MidY + size * 0.36f, size, (perfect ? Good : Late).WithAlpha(alpha), SKTextAlign.Center, true);
        }

        // Tries both sides, further and further away. Chords look to the left first, the melody to the right.
        SKRect FreeSpot(Target target, float width)
        {
            var (from, until) = (target.HitAt - 0.1, target.HitAt + lasts + 100 * scale / line * Ahead);
            var busy = song.Targets.Where(t => t.Start < until && t.End > from).SelectMany(t => t.Keys).Select(layout.Key).ToList();
            var (left, right) = (target.Keys.Min(k => layout.Key(k).Left), target.Keys.Max(k => layout.Key(k).Right));
            var bottom = line - 24 * scale;
            var gap = 8 * scale;
            SKRect Box(float x) => new(x, bottom - 32 * scale, x + width, bottom);
            for (var away = 0f; away < layout.Width; away += layout.WhiteWidth / 2)
                foreach (var toLeft in new[] { target.IsChord, !target.IsChord })
                {
                    var box = Box(toLeft ? left - gap - away - width : right + gap + away);
                    if (box.Left < 0 || box.Right > layout.Width) continue;
                    if (busy.Any(b => b.Left < box.Right && b.Right > box.Left) || timings.Values.Any(box.IntersectsWith)) continue;
                    return box;
                }
            return Box(Math.Clamp(right + gap, 0, layout.Width - width)); // no room anywhere
        }
    }

    private void DrawHeader(SKCanvas canvas, PracticeSession session, int width, float line, float scale, HashSet<Target> waiting)
    {
        var song = session.Arrangement;
        var done = (float)Math.Clamp(session.Position / Math.Max(1, song.Length), 0, 1);
        Fill(canvas, new SKRect(0, 0, width, 4 * scale), Text.WithAlpha(30));
        Fill(canvas, new SKRect(0, 0, width * done, 4 * scale), Right);
        Write(canvas, song.Song.Title, 18 * scale, 40 * scale, 24 * scale, Text.WithAlpha(220), SKTextAlign.Left, true);

        if (session.Loop is { } loop)
        {
            Write(canvas, $"{session.Speed * 100:0}%", width - 18 * scale, 58 * scale, 52 * scale, session.Speed >= 1 ? Good : Text, SKTextAlign.Right, true);
            Write(canvas, $"round {session.LoopNumber}  ·  {loop.Name(song.Song.Bars)}", width - 18 * scale, 86 * scale, 20 * scale, Quiet, SKTextAlign.Right, true);
            if (session.LastRound is { Total: > 0 } last)
                Write(canvas, $"last round {last.Good} of {last.Total}", width - 18 * scale, 112 * scale, 17 * scale, last.Good == last.Total ? Good : Quiet, SKTextAlign.Right);
            Write(canvas, session.LoopMastered && session.Paused ? OnRoli ? "<  and  >  together stop the loop" : "L  stops the loop" : OnRoli ? "<  stops the loop" : "L  stops the loop", width - 18 * scale, 138 * scale, 15 * scale, Quiet, SKTextAlign.Right);
        }
        else if (session.Mode == PracticeMode.Play)
        {
            Write(canvas, $"{session.Points:N0}", width - 18 * scale, 58 * scale, 52 * scale, Text, SKTextAlign.Right, true);
            var streak = session.Multiplier > 1 ? $"{session.Streak} in a row  ·  ×{session.Multiplier}" : $"{session.Streak} in a row";
            Write(canvas, streak, width - 18 * scale, 86 * scale, 20 * scale, session.Multiplier > 1 ? Good : Quiet, SKTextAlign.Right, true);
            Write(canvas, Record > 0 ? $"best {session.BestPoints:N0}  ·  record {Record:N0}" : $"best {session.BestPoints:N0}", width - 18 * scale, 112 * scale, 17 * scale, Quiet, SKTextAlign.Right);
            var lost = session.Position - session.LostStreakAt;
            if (lost is >= 0 and < 1.2) Write(canvas, "Streak lost!", width / 2f, 170 * scale, 40 * scale, Bad.WithAlpha((byte)(255 * (1 - lost / 1.2))), SKTextAlign.Center, true);
        }

        if (session.Replay is not null)
        {
            Write(canvas, $"Replay  ·  {ReplayTitle}", 18 * scale, 70 * scale, 20 * scale, Good, SKTextAlign.Left, true);
            Write(canvas, "The thin bars are what you pressed. Esc = back", 18 * scale, 96 * scale, 16 * scale, Quiet, SKTextAlign.Left);
        }

        string? message = null;
        if (session.Finished)
            message = session.Mode == PracticeMode.Play && session.Hits + session.Misses > 0
                ? $"{(IsNewRecord ? "New record!  " : "")}{session.BestPoints:N0} of {session.Card().Perfect:N0} points  ·  {100 * session.Hits / (session.Hits + session.Misses)}% hit  ·  {session.BestStreak} in a row"
                : "Well played!";
        else if (session is { Paused: true, LoopMastered: true }) message = $"Loop done!     {(OnRoli ? "<" : "Home")}  once more     {(OnRoli ? ">" : "Space")}  {(NextLoop is null ? "the whole song" : $"next: {NextLoop}")}";
        else if (session.Paused) message = OnRoli ? "Press  >  to play" : "Press space to play";
        else if (session.Loop is { } ahead && session.Position < ahead.From) message = $"{Math.Ceiling((ahead.From - session.Position) / session.Speed)}";
        else if (session.Position < 0) message = $"{Math.Ceiling(-session.Position / session.Speed)}";
        else if (waiting.Count > 0 && session.FrozenFor > 0.8) message = "Press " + string.Join(" + ", waiting.Select(t => t.Label).Distinct());
        if (message is null) return;
        Banner(canvas, message, width, line * 0.42f, 34 * scale, 255);
        if (session.Finished && Details(session) is { Length: > 0 } details) 
        {
            Banner(canvas, details, width, line * 0.42f + 62 * scale, 21 * scale, 220);
            Banner(canvas, "H = see where the points went, and play it back", width, line * 0.42f + 108 * scale, 17 * scale, 170);
        }
    }

    private static string Details(PracticeSession session)
    {
        if (session.Mode != PracticeMode.Play) return "";
        var parts = new List<string>();
        foreach (var (name, chords) in new[] { ("melody", false), ("chords", true) })
        {
            var all = session.Arrangement.Targets.Where(t => t.IsChord == chords && session.IsMine(t) && t.State != TargetState.Waiting && t.HitAt > -1).ToList();
            if (all.Count > 0) parts.Add($"{name} {100 * all.Count(t => t.State == TargetState.Hit) / all.Count}%");
        }
        if (session.AverageLate is { } late) parts.Add(Math.Abs(late) < 0.015 ? "timing spot on" : $"usually {Math.Abs(late) * 1000:0} ms {(late > 0 ? "late" : "early")}");
        return string.Join("  ·  ", parts);
    }

    /// <summary>Where each key is, from left to right.</summary>
    private sealed class Layout
    {
        private readonly KeyRange range;
        private readonly float[] left;

        public Layout(KeyRange range, float width)
        {
            this.range = range;
            Width = width;
            WhiteWidth = width / Enumerable.Range(range.Low, range.Count).Count(k => !Chord.IsBlack(k));
            left = new float[range.Count];
            float x = 0;
            for (var i = 0; i < left.Length; i++)
            {
                if (Chord.IsBlack(range.Low + i)) { left[i] = x - BlackWidth / 2; continue; }
                left[i] = x;
                x += WhiteWidth;
            }
        }

        public float Width { get; }
        public float WhiteWidth { get; }
        private float BlackWidth => WhiteWidth * 0.6f;
        public SKRect Key(int key) => new(left[key - range.Low], 0, left[key - range.Low] + (Chord.IsBlack(key) ? BlackWidth : WhiteWidth), 0);
    }
}
