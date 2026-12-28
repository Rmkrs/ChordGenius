// End-to-end test through real Windows MIDI ports: a pretend keyboard plays into ChordService and we
// listen where Ableton would. Uses its own temporary ports, so it never makes a sound.
using System.Collections.Concurrent;
using System.Diagnostics;
using ChordGenius.Core;

var keyboard = Guid.NewGuid();
var output = Guid.NewGuid();
Require(LoopbackPort.Create(keyboard, "CGTest keys", "CGTest keys in", "CGTESTK"));
Require(LoopbackPort.Create(output, "CGTest out", "CGTest listen", "CGTESTO"));
var failed = false;
try
{
    for (var i = 0; i < 50 && !(WinMidi.Inputs().Contains("CGTest listen") && WinMidi.Inputs().Contains("CGTest keys in")); i++) Thread.Sleep(100);

    var heard = new ConcurrentQueue<(int Note, bool On, long Ticks)>();
    using var listen = new MidiInput("CGTest listen", m => heard.Enqueue(((m >> 8) & 0x7F, (m & 0xF0) == 0x90 && (m >> 16) > 0, Stopwatch.GetTimestamp())));
    using var keys = new MidiOutput("CGTest keys");
    using var service = new ChordService();
    service.OpenOutput("CGTest out");
    service.OpenInput("CGTest keys in");
    Thread.Sleep(300);

    long On(int n) { var t = Stopwatch.GetTimestamp(); keys.Send(0x90 | (n << 8) | (100 << 16)); return t; }
    void Off(int n) => keys.Send(0x80 | (n << 8));

    // Right hand: pure transport time through two cables and our program
    Measure("melody note", 60, () => On(72), () => Off(72));
    // Left hand: includes the deliberate 20 ms wait for the other fingers
    Measure("chord (20 ms wait)", 60, () => On(48), () => Off(48));

    heard.Clear();
    On(55); Thread.Sleep(5); On(54); Thread.Sleep(5); On(53);
    Thread.Sleep(80);
    var notes = heard.Where(h => h.On).Select(h => h.Note).Order().ToArray();
    Check("Gm7 from three fingers", notes.SequenceEqual([43, 50, 53, 55, 58]), string.Join(' ', notes));
    Off(53); Off(55); Off(54);
    Thread.Sleep(200);
    Check("silent afterwards", heard.Count(h => h.On) == heard.Count(h => !h.On), $"{heard.Count(h => h.On)} on, {heard.Count(h => !h.On)} off");

    void Measure(string name, int count, Func<long> press, Action release)
    {
        var times = new List<double>();
        for (var i = 0; i < count; i++)
        {
            heard.Clear();
            var start = press();
            Thread.Sleep(45);
            if (heard.FirstOrDefault(h => h.On) is { Ticks: > 0 } first) times.Add(Stopwatch.GetElapsedTime(start, first.Ticks).TotalMilliseconds);
            release();
            Thread.Sleep(25);
        }
        times.Sort();
        Check(name, times.Count == count, times.Count == 0 ? "nothing arrived" : $"{times.Count}/{count} arrived, median {times[times.Count / 2]:0.00} ms, slowest {times[^1]:0.00} ms");
    }
}
finally
{
    LoopbackPort.Remove(keyboard);
    LoopbackPort.Remove(output);
}
return failed ? 1 : 0;

void Check(string name, bool ok, string detail)
{
    failed |= !ok;
    Console.WriteLine($"{(ok ? "ok    " : "FAILED")} {name}: {detail}");
}

static void Require(string answer)
{
    if (!LoopbackPort.Succeeded(answer)) throw new InvalidOperationException(answer);
}
