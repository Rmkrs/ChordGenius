using System.Text;

namespace ChordGenius.Core.Practice;

/// <summary>Standard MIDI files, format 0 and 1. Every channel of every track becomes a separate <see cref="SongTrack"/>.</summary>
public static class MidiSong
{
    public static Song Read(byte[] data, string title)
    {
        var reader = new Reader(data);
        if (reader.Text(4) != "MThd") throw new InvalidDataException("This is not a MIDI file.");
        var headerEnd = reader.Int(4) + reader.Position;
        reader.Int(2);
        var trackCount = reader.Int(2);
        var division = reader.Int(2);
        if ((division & 0x8000) != 0) throw new InvalidDataException("This MIDI file uses film time codes, which I can't read.");
        reader.Position = headerEnd;

        var tempos = new SortedDictionary<long, double> { [0] = 0.5 }; // tick -> seconds per quarter note
        var signatures = new SortedDictionary<long, (int Count, int Unit)> { [0] = (4, 4) };
        var tracks = new List<RawTrack>();
        // Many files set the instruments of all channels in one separate track
        var programs = new Dictionary<int, (long Tick, int Program)>();
        var volumes = new Dictionary<int, int>();
        long lastTick = 0;
        var words = new Dictionary<(int Track, int Kind), List<(long Tick, string Text)>>();

        for (var t = 0; t < trackCount && reader.Position + 8 <= data.Length; t++)
        {
            var type = reader.Text(4);
            var end = Math.Min(data.Length, reader.Int(4) + reader.Position);
            if (type != "MTrk") { reader.Position = end; t--; continue; }
            var name = "";
            var channels = new Dictionary<int, RawTrack>();
            var open = new Dictionary<int, Queue<(long Tick, int Velocity)>>();
            long tick = 0;
            var running = 0; // a status byte may be left out when it repeats
            while (reader.Position < end)
            {
                tick += reader.VarInt();
                var status = data[reader.Position] >= 0x80 ? reader.Byte() : running;
                if (status < 0x80) throw new InvalidDataException("This MIDI file is damaged.");
                if (status == 0xFF)
                {
                    var meta = reader.Byte();
                    var length = reader.VarInt();
                    var next = reader.Position + length;
                    if (meta == 0x03 && name.Length == 0) name = reader.Text(length).Trim();
                    else if (meta is 0x01 or 0x05) // karaoke files use ordinary text for the words
                    {
                        if (!words.TryGetValue((t, meta), out var list)) words[(t, meta)] = list = [];
                        list.Add((tick, reader.Words(length)));
                    }
                    else if (meta == 0x51 && length == 3) tempos[tick] = reader.Int(3) / 1_000_000.0;
                    else if (meta == 0x58 && length >= 2)
                    {
                        var count = reader.Byte();
                        signatures[tick] = (Math.Max(1, count), 1 << Math.Min(6, reader.Byte()));
                    }
                    reader.Position = next;
                    if (meta == 0x2F) break;
                    continue;
                }
                if (status is 0xF0 or 0xF7) { var length = reader.VarInt(); reader.Position += length; continue; }

                running = status;
                var channel = status & 0x0F;
                var first = reader.Byte();
                var second = (status & 0xF0) is 0xC0 or 0xD0 ? 0 : reader.Byte();
                if (!channels.TryGetValue(channel, out var raw)) channels[channel] = raw = new RawTrack(channel);
                var key = (channel << 7) | first;
                switch (status & 0xF0)
                {
                    case 0xC0:
                        if (raw.Notes.Count == 0) raw.Program = first;
                        if (!programs.TryGetValue(channel, out var earlier) || tick < earlier.Tick) programs[channel] = (tick, first);
                        break;
                    case 0xB0 when first == 7: // the loudest it ever gets: some start at 0 to fade in
                        volumes[channel] = Math.Max(second, volumes.GetValueOrDefault(channel));
                        break;
                    case 0x90 when second > 0:
                        if (!open.TryGetValue(key, out var queue)) open[key] = queue = new();
                        queue.Enqueue((tick, second));
                        break;
                    case 0x80 or 0x90:
                        if (open.TryGetValue(key, out var started) && started.TryDequeue(out var on))
                            raw.Notes.Add((on.Tick, Math.Max(1, tick - on.Tick), first, on.Velocity));
                        break;
                }
            }
            reader.Position = end;
            lastTick = Math.Max(lastTick, tick);
            foreach (var raw in channels.Values.Where(c => c.Notes.Count > 0))
            {
                raw.Name = name;
                tracks.Add(raw);
            }
        }
        if (tracks.Count == 0) throw new InvalidDataException("There are no notes in this MIDI file.");

        var time = new TempoMap(tempos.Select(x => (x.Key / (double)division, x.Value)));
        var endTick = tracks.Max(t => t.Notes.Max(n => n.Start + n.Length));
        var (bars, beats) = Grid(signatures.Select(s => (s.Key / (double)division, s.Value.Count, s.Value.Unit)).ToList(), endTick / (double)division, time);
        return new Song(title,
            tracks.Select((t, i) => new SongTrack(t.Name.Length > 0 ? t.Name : $"Track {i + 1}", t.Channel,
                t.Program ?? (programs.TryGetValue(t.Channel, out var shared) ? shared.Program : 0),
                t.Notes.OrderBy(n => n.Start).ThenBy(n => n.Pitch).Select(n =>
                {
                    var start = time.Seconds(n.Start / (double)division);
                    return new SongNote(start, time.Seconds((n.Start + n.Length) / (double)division) - start, n.Pitch, n.Velocity);
                }).ToList(), volumes.GetValueOrDefault(t.Channel, 100))).ToList(),
            [], bars, beats)
        {
            Lyrics = LyricReader.FromEvents(FindWords(words.Values).Select(w => (time.Seconds(w.Tick / (double)division), w.Text))),
        };
    }

    /// <summary>The real words, and not a few remarks such as who made the file.</summary>
    private static List<(long Tick, string Text)> FindWords(IEnumerable<List<(long Tick, string Text)>> found)
    {
        const int fewest = 8;
        return found.Where(w => w.Select(x => x.Tick).Distinct().Count() >= fewest).MaxBy(w => w.Count) ?? [];
    }

    /// <summary>Bar and beat times. Compound time (6/8, 12/8) and 3/8 count the bar in dotted quarters.</summary>
    internal static (List<double> Bars, List<double> Beats) Grid(IReadOnlyList<(double At, int Count, int Unit)> signatures, double end, TempoMap time)
    {
        var bars = new List<double>();
        var beats = new List<double>();
        for (var s = 0; s < signatures.Count; s++)
        {
            var (at, count, unit) = signatures[s];
            var stop = s + 1 < signatures.Count ? signatures[s + 1].At : end + 0.001;
            var bar = count * 4.0 / unit;
            var beat = unit >= 8 && count % 3 == 0 ? 1.5 : 4.0 / unit;
            for (var b = at; b < stop - 0.001; b += bar)
            {
                bars.Add(time.Seconds(b));
                for (var q = b; q < Math.Min(b + bar, stop) - 0.001; q += beat) beats.Add(time.Seconds(q));
            }
        }
        return (bars, beats);
    }

    private sealed class RawTrack(int channel)
    {
        public int Channel { get; } = channel;
        public int? Program { get; set; }
        public string Name { get; set; } = "";
        public List<(long Start, long Length, int Pitch, int Velocity)> Notes { get; } = [];
    }

    private sealed class Reader(byte[] data)
    {
        public int Position { get; set; }
        public int Byte() => Position < data.Length ? data[Position++] : throw new InvalidDataException("This MIDI file is incomplete.");
        public int Int(int bytes) { var v = 0; for (var i = 0; i < bytes; i++) v = (v << 8) | Byte(); return v; }
        public int VarInt()
        {
            var value = 0;
            for (var i = 0; i < 4; i++)
            {
                var b = Byte();
                value = (value << 7) | (b & 0x7F);
                if (b < 0x80) break;
            }
            return value;
        }
        /// <summary>Newer files have UTF-8, older ones one byte for each letter.</summary>
        public string Words(int length)
        {
            var bytes = data.AsSpan(Position, Math.Min(length, data.Length - Position));
            try { return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes); }
            catch (DecoderFallbackException) { return Encoding.Latin1.GetString(bytes); }
        }
        public string Text(int length)
        {
            length = Math.Min(length, data.Length - Position);
            var text = Encoding.Latin1.GetString(data, Position, length);
            Position += length;
            return text;
        }
    }
}

/// <summary>Converts quarter notes to seconds.</summary>
internal sealed class TempoMap
{
    private readonly List<(double Quarter, double Seconds, double PerQuarter)> points = [];

    public TempoMap(IEnumerable<(double Quarter, double SecondsPerQuarter)> tempos)
    {
        foreach (var (quarter, perQuarter) in tempos.OrderBy(t => t.Quarter))
        {
            var seconds = points.Count == 0 ? quarter * perQuarter : Seconds(quarter);
            if (points.Count > 0 && points[^1].Quarter == quarter) points.RemoveAt(points.Count - 1);
            points.Add((quarter, seconds, perQuarter));
        }
        if (points.Count == 0) points.Add((0, 0, 0.5));
    }

    public double Seconds(double quarter)
    {
        var i = points.FindLastIndex(p => p.Quarter <= quarter);
        var point = points[Math.Max(0, i)];
        return point.Seconds + (quarter - point.Quarter) * point.PerQuarter;
    }
}
