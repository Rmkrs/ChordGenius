// Draws a few moments of the practice window to PNG files, to look at the design without playing.
using System.Diagnostics;
using ChordGenius.Core;
using ChordGenius.Core.Practice;
using SkiaSharp;

var folder = args.Length > 0 ? args[0] : "artifacts";
Directory.CreateDirectory(folder);
var elise = new Arrangement(BuiltInSongs.All[1], 0, KeyRange.Of("ROLI Piano"), 60);
var joy = new Arrangement(BuiltInSongs.All[0], 0, KeyRange.Of("ROLI Piano"), 60);
using var view = new PracticeView();

PracticeSession Start(Arrangement song, PracticeMode mode)
{
    var session = new PracticeSession(song, _ => { });
    session.Configure(mode, true, true);
    session.Restart();
    session.SetPaused(false, 0);
    return session;
}
void Save(string name, PracticeSession session, double now, int width = 1600, int height = 900)
{
    using var surface = SKSurface.Create(new SKImageInfo(width, height));
    var watch = Stopwatch.StartNew();
    view.Draw(surface.Canvas, width, height, session, now);
    Console.WriteLine($"{name}: {watch.Elapsed.TotalMilliseconds:0.0} ms");
    using var image = surface.Snapshot();
    using var data = image.Encode(SKEncodedImageFormat.Png, 90);
    File.WriteAllBytes(Path.Combine(folder, name + ".png"), data.ToArray());
}
// Plays perfectly up to a point in the song, skipping what "miss" says
double PlayUntil(PracticeSession session, double position, Func<Target, bool>? miss = null)
{
    double now = 0;
    var down = new List<(int Key, double Until)>();
    while (session.Position < position && now < 200_000)
    {
        now += 4;
        session.Update(now);
        foreach (var key in down.Where(k => k.Until < now).ToList()) { session.Key(key.Key, false, false, now); down.Remove(key); }
        foreach (var target in session.Arrangement.Targets.Where(t => t.State == TargetState.Waiting && t.Start <= session.Position && t.Start > session.Position - 0.02).ToList())
        {
            if (miss?.Invoke(target) == true) continue;
            if (target.IsChord) { session.ChordPlayed(null, now); session.ChordPlayed(target.Chord, now); }
            foreach (var key in target.Keys) { session.Key(key, true, target.IsChord, now); down.Add((key, now + target.Length * 900)); }
        }
    }
    return now;
}

// A few rounds by someone who gets better at it
var takes = new List<Take>();
var random = new Random(4);
foreach (var (sloppy, speed) in new[] { (0.16, 1.0), (0.10, 0.7), (0.06, 0.7), (0.05, 1.0), (0.03, 0.85), (0.045, 1.0) })
{
    var round = new PracticeSession(joy, _ => { });
    round.Configure(PracticeMode.Play, true, true);
    round.Speed = speed;
    round.TakeFinished += t => takes.Insert(0, t with { At = DateTime.Now.AddMinutes(-9 * (12 - takes.Count) - (takes.Count < 2 ? 1500 : 0)) });
    round.SetPaused(false, 0);
    var plan = new List<(double At, Action<double> Do)>();
    foreach (var t in joy.Targets)
    {
        if (random.NextDouble() < sloppy) continue;
        var start = t.Start + (random.NextDouble() * 0.2 - 0.13) * speed;
        var end = t.Start + t.Length * (random.NextDouble() < 0.15 ? 0.6 : 0.97);
        if (t.IsChord) plan.Add((start, n => round.ChordPlayed(t.Chord, n)));
        foreach (var key in t.Keys) { plan.Add((start, n => round.Key(key, true, t.IsChord, n))); plan.Add((end, n => round.Key(key, false, t.IsChord, n))); }
    }
    double n = 0;
    foreach (var (at, act) in plan.OrderBy(p => p.At)) { while (round.Position < at) round.Update(n += 2); act(n); }
    while (!round.Finished) round.Update(n += 2);
    if (takes.Count == 6) { view.Record = 9000; view.IsNewRecord = true; Save("5-finished", round, n, 2560, 1390); }
}
using (var historyView = new HistoryView())
    foreach (var (name, w, h, mouse) in new[] { ("6-history", 2560, 1390, new SKPoint(1500, 1190)), ("7-history-small", 1100, 640, new SKPoint(150, 330)), ("8-history-empty", 1500, 860, default) })
    {
        using var surface = SKSurface.Create(new SKImageInfo(w, h));
        historyView.Mouse = mouse;
        historyView.Draw(surface.Canvas, w, h, joy.Song.Title, name.EndsWith("empty") ? [] : takes, name.EndsWith("empty") ? null : takes[0], DateTime.Now, joy.Song.Bars);
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 90);
        File.WriteAllBytes(Path.Combine(folder, name + ".png"), data.ToArray());
    }
var again = new PracticeSession(takes[0].Arrange(joy.Song), _ => { });
again.StartReplay(takes[0]);
again.Seek(17);
again.SetPaused(false, 0);
for (var n = 0; n < 900; n += 4) again.Update(n);
view.ReplayTitle = "Today 21:02  ·  100%  ·  12,345 points";
Save("9-replay", again, 900, 2560, 1390);
using (var historyView = new HistoryView())
{
    using var surface = SKSurface.Create(new SKImageInfo(2560, 1390));
    void Paint() => historyView.Draw(surface.Canvas, 2560, 1390, joy.Song.Title, takes, takes[0], DateTime.Now, joy.Song.Bars);
    Paint();
    historyView.StartDrag(1330, 1000);
    historyView.Mouse = new SKPoint(1520, 1000);
    Paint();
    using var image = surface.Snapshot();
    using var data = image.Encode(SKEncodedImageFormat.Png, 90);
    File.WriteAllBytes(Path.Combine(folder, "11-drag.png"), data.ToArray());
    Console.WriteLine($"dragged {historyView.EndDrag()}");
}
var looped = new PracticeSession(joy, _ => { });
looped.Configure(PracticeMode.Play, true, true);
looped.SetLoop(new LoopRange(joy.Song.Bars[3], joy.Song.Bars[5]), 0.7);
looped.SetPaused(false, 0);
for (var n = 0; n < 1500; n += 4) looped.Update(n);
Save("12-loop", looped, 1500, 2560, 1390);
var mastered = new PracticeSession(joy, _ => { });
mastered.Configure(PracticeMode.Play, true, false);
mastered.SetLoop(new LoopRange(joy.Song.Bars[3], joy.Song.Bars[5]), 1);
mastered.SetPaused(false, 0);
var todo = new Queue<Target>(joy.Targets.Where(mastered.IsMine));
for (var n = 0; n < 60000 && !mastered.LoopMastered; n += 2)
{
    mastered.Update(n);
    if (!todo.TryPeek(out var target) || mastered.Position < target.Start) continue;
    todo.Dequeue();
    mastered.Key(target.Keys[0], true, false, n);
    mastered.Key(target.Keys[0], false, false, n);
}
(view.OnRoli, view.NextLoop) = (true, "bars 35-36");
Save("13-mastered", mastered, 60000, 2560, 1390);
var ready = new PracticeSession(joy, _ => { });
ready.Configure(PracticeMode.Play, true, true);
ready.Update(650);
Save("10-ready", ready, 650, 2560, 1390);
view.Record = 0;
view.IsNewRecord = false;

var s1 = Start(elise, PracticeMode.Play);
Save("1-elise-play", s1, PlayUntil(s1, 5.4));
var s2 = Start(joy, PracticeMode.Learn);
var now2 = PlayUntil(s2, 7.2);
for (var i = 0; i < 600; i++) s2.Update(now2 += 4);
Save("2-joy-learn-waiting", s2, now2);
var s3 = Start(joy, PracticeMode.Play);
Save("3-joy-play-missed", s3, PlayUntil(s3, 10, t => !t.IsChord && t.Start is > 8.9 and < 9.3), 1100, 640);
var small = Start(new Arrangement(BuiltInSongs.All[0], 0, KeyRange.Of("Arturia MiniLab mkII"), 60), PracticeMode.Learn);
Save("4-joy-minilab", small, PlayUntil(small, 1.1), 1200, 700);
