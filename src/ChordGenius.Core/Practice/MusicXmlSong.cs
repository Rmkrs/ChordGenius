using System.Globalization;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;

namespace ChordGenius.Core.Practice;

/// <summary>Sheet music as exported by MuseScore and most music sites. Repeats with first and second endings are played out.</summary>
public static class MusicXmlSong
{
    private static readonly int[] Steps = [9, 11, 0, 2, 4, 5, 7]; // A..G

    public static Song Read(byte[] data, string title)
    {
        var root = Parse(data).Root ?? throw new InvalidDataException("This file is empty.");
        if (root.Name.LocalName != "score-partwise") throw new InvalidDataException("This is not a MusicXML score I can read.");
        var written = (string?)root.Element("work")?.Element("work-title") ?? (string?)root.Element("movement-title");
        if (!string.IsNullOrWhiteSpace(written)) title = written.Trim();
        var names = root.Element("part-list")?.Elements("score-part").ToDictionary(p => (string?)p.Attribute("id") ?? "", p => ((string?)p.Element("part-name") ?? "").Trim()) ?? [];

        var parts = root.Elements("part").Select(p => (Name: names.GetValueOrDefault((string?)p.Attribute("id") ?? "", ""), Measures: p.Elements("measure").Select(m => new Measure()).ToList(), Xml: p)).ToList();
        foreach (var part in parts) ReadPart(part.Xml, part.Measures);
        if (parts.Count == 0 || parts.All(p => p.Measures.All(m => m.Notes.Count == 0))) throw new InvalidDataException("There are no notes in this score.");

        var count = parts.Max(p => p.Measures.Count);
        var lengths = Enumerable.Range(0, count).Select(i => parts.Where(p => i < p.Measures.Count).Max(p => p.Measures[i].Length)).ToList();
        var order = PlayOrder(parts[0].Xml.Elements("measure").ToList());

        var starts = new List<(int Measure, double At)>();
        double at = 0;
        foreach (var m in order) { starts.Add((m, at)); at += lengths[m]; }

        var tempos = new List<(double, double)> { (0, 0.5) };
        foreach (var (m, start) in starts)
            foreach (var part in parts.Where(p => m < p.Measures.Count))
                tempos.AddRange(part.Measures[m].Tempos.Select(t => (start + t.At, 60 / t.Bpm)));
        var time = new TempoMap(tempos.Select((t, i) => (t.Item1, t.Item2, i)).GroupBy(t => t.Item1).Select(g => g.MaxBy(t => t.i)).Select(t => (t.Item1, t.Item2)));

        var tracks = new List<SongTrack>();
        foreach (var part in parts)
        {
            var staves = part.Measures.SelectMany(m => m.Notes).Select(n => n.Staff).Distinct().Order().ToList();
            foreach (var staff in staves)
            {
                var notes = new List<(double Start, double End, int Pitch)>();
                foreach (var (m, start) in starts.Where(s => s.Measure < part.Measures.Count))
                    foreach (var n in part.Measures[m].Notes.Where(n => n.Staff == staff))
                    {
                        var tied = n.TieStop ? notes.FindLastIndex(p => p.Pitch == n.Pitch && Math.Abs(p.End - (start + n.At)) < 0.01) : -1;
                        if (tied >= 0) notes[tied] = notes[tied] with { End = start + n.At + n.Length };
                        else notes.Add((start + n.At, start + n.At + n.Length, n.Pitch));
                    }
                var suffix = staves.Count < 2 ? "" : staff == staves[0] ? " (right hand)" : " (left hand)";
                tracks.Add(new SongTrack((part.Name.Length > 0 ? part.Name : $"Part {tracks.Count + 1}") + suffix, Math.Min(tracks.Count, 8), 0,
                    notes.OrderBy(n => n.Start).ThenBy(n => n.Pitch).Select(n => new SongNote(time.Seconds(n.Start), time.Seconds(n.End) - time.Seconds(n.Start), n.Pitch)).ToList()));
            }
        }

        var harmonies = starts.SelectMany(s => parts.Where(p => s.Measure < p.Measures.Count).SelectMany(p => p.Measures[s.Measure].Harmonies).Select(h => (At: s.At + h.At, h.Chord, h.Label)))
            .OrderBy(h => h.At).DistinctBy(h => Math.Round(h.At, 3)).ToList();
        var chords = new List<ChordMark>();
        for (var i = 0; i < harmonies.Count; i++)
        {
            if (harmonies[i].Chord is not { } chord) continue;
            var next = i + 1;
            while (next < harmonies.Count && harmonies[next].Chord == chord && harmonies[next].Label == harmonies[i].Label) next++;
            var start = time.Seconds(harmonies[i].At);
            chords.Add(new ChordMark(start, time.Seconds(next < harmonies.Count ? harmonies[next].At : at) - start, chord, harmonies[i].Label));
            i = next - 1;
        }

        var beats = new List<double>();
        foreach (var (m, start) in starts)
            for (var q = 0.0; q < lengths[m] - 0.01; q += parts[0].Measures.ElementAtOrDefault(m)?.Beat ?? 1) beats.Add(time.Seconds(start + q));
        return new Song(title, tracks, chords, starts.Select(s => time.Seconds(s.At)).ToList(), beats) { Lyrics = LyricReader.AutoLines(Syllables(parts.Select(p => p.Measures).ToList(), starts, time)) };
    }

    /// <summary>The words of the first part that has any. When bars are repeated, the second time gets the second verse if there is one.</summary>
    private static List<Syllable> Syllables(List<List<Measure>> parts, List<(int Measure, double At)> starts, TempoMap time)
    {
        var result = new List<Syllable>();
        if (parts.FirstOrDefault(p => p.Any(m => m.Notes.Any(n => n.Words.Count > 0))) is not { } sung) return result;
        var played = new Dictionary<int, int>();
        foreach (var (m, start) in starts.Where(s => s.Measure < sung.Count))
        {
            var verse = played[m] = played.GetValueOrDefault(m) + 1;
            foreach (var n in sung[m].Notes.OrderBy(n => n.At))
            {
                var (from, to) = (time.Seconds(start + n.At), time.Seconds(start + n.At + n.Length));
                if (n.Words.Count == 0)
                {
                    // A note without words goes on with the last ones
                    if (result.Count > 0 && from - result[^1].End < 0.05 && to > result[^1].End) result[^1] = result[^1] with { End = to };
                    continue;
                }
                var (_, text, newWord) = n.Words[Math.Min(verse, n.Words.Count) - 1];
                result.Add(new Syllable(from, to, text, newWord));
            }
        }
        return result;
    }

    private static List<(string Verse, string Text, bool NewWord)> ReadWords(XElement note) => note.Elements("lyric")
        .Select(l => ((string?)l.Attribute("number") ?? "1", string.Concat(l.Elements("text").Select(t => t.Value)).Trim(), (string?)l.Element("syllabic") is not ("middle" or "end")))
        .Where(l => l.Item2.Length > 0).OrderBy(l => l.Item1, StringComparer.Ordinal).ToList();

    private static void ReadPart(XElement part, List<Measure> measures)
    {
        double divisions = 1, beat = 1;
        var transpose = 0;
        var index = 0;
        foreach (var xml in part.Elements("measure"))
        {
            var measure = measures[index++];
            double position = 0, previous = 0, end = 0;
            foreach (var e in xml.Elements())
            {
                double Duration() => Number(e.Element("duration")) / divisions;
                switch (e.Name.LocalName)
                {
                    case "attributes":
                        if (e.Element("divisions") is { } d) divisions = Math.Max(1, Number(d));
                        if (e.Element("transpose") is { } t) transpose = (int)Number(t.Element("chromatic")) + 12 * (int)Number(t.Element("octave-change"));
                        if (e.Element("time") is { } signature && int.TryParse((string?)signature.Element("beats"), out var beats) && int.TryParse((string?)signature.Element("beat-type"), out var unit) && unit > 0)
                            beat = unit >= 8 && beats % 3 == 0 ? 1.5 : 4.0 / unit;
                        break;
                    case "backup":
                        position = Math.Max(0, position - Duration());
                        break;
                    case "forward":
                        position += Duration();
                        break;
                    case "note" when e.Element("grace") is null && e.Element("cue") is null:
                        var length = Duration();
                        var start = e.Element("chord") is null ? position : previous;
                        if (e.Element("pitch") is { } pitch)
                            measure.Notes.Add(new Note(start, length, Pitch(pitch, "step", "alter") + 12 * ((int)Number(pitch.Element("octave")) + 1) + transpose,
                                Math.Max(1, (int)Number(e.Element("staff"))), e.Elements("tie").Any(x => (string?)x.Attribute("type") == "stop"), ReadWords(e)));
                        if (e.Element("chord") is null) { previous = position; position += length; }
                        break;
                    case "harmony":
                        if (ReadHarmony(e, transpose) is { } harmony) measure.Harmonies.Add((position + Number(e.Element("offset")) / divisions, harmony.Chord, harmony.Label));
                        break;
                }
                foreach (var sound in e.Name.LocalName == "sound" ? [e] : e.Name.LocalName == "direction" ? e.Elements("sound") : [])
                    if (sound.Attribute("tempo") is { } tempo && double.TryParse(tempo.Value, CultureInfo.InvariantCulture, out var bpm) && bpm > 0)
                        measure.Tempos.Add((position, bpm));
                end = Math.Max(end, position);
            }
            measure.Length = end;
            measure.Beat = beat;
        }
    }

    private static (Chord? Chord, string Label)? ReadHarmony(XElement harmony, int transpose)
    {
        var kind = harmony.Element("kind");
        if (kind?.Value == "none") return (null, "N.C.");
        if (harmony.Element("root") is not { } root) return null;
        var pitch = ((Pitch(root, "root-step", "root-alter") + transpose) % 12 + 12) % 12;
        var name = kind?.Value ?? "major";
        var (quality, suffix) = name switch
        {
            "major" => (ChordQuality.Major, ""),
            "minor" => (ChordQuality.Minor, "m"),
            "dominant" => (ChordQuality.Seventh, "7"),
            "minor-seventh" => (ChordQuality.MinorSeventh, "m7"),
            "major-seventh" => (ChordQuality.Major, "maj7"),
            "major-sixth" => (ChordQuality.Major, "6"),
            "minor-sixth" => (ChordQuality.Minor, "m6"),
            "suspended-fourth" => (ChordQuality.Major, "sus4"),
            "suspended-second" => (ChordQuality.Major, "sus2"),
            "diminished" => (ChordQuality.Minor, "dim"),
            "diminished-seventh" => (ChordQuality.Minor, "dim7"),
            "half-diminished" => (ChordQuality.MinorSeventh, "m7b5"),
            "augmented" => (ChordQuality.Major, "+"),
            "major-minor" => (ChordQuality.Minor, "m(maj7)"),
            "power" => (ChordQuality.Major, "5"),
            _ when name.StartsWith("dominant", StringComparison.Ordinal) || name == "augmented-seventh" => (ChordQuality.Seventh, name.Contains("ninth") ? "9" : "7"),
            _ when name.StartsWith("minor", StringComparison.Ordinal) => (ChordQuality.MinorSeventh, name.Contains("ninth") ? "m9" : "m7"),
            _ => (ChordQuality.Major, ""),
        };
        var label = new Chord(pitch, ChordQuality.Major).Name + suffix;
        if (harmony.Element("bass") is { } bass) label += "/" + new Chord(((Pitch(bass, "bass-step", "bass-alter") + transpose) % 12 + 12) % 12, ChordQuality.Major).Name;
        return (new Chord(pitch, quality), label);
    }

    /// <summary>Measure numbers in the order they are played.</summary>
    private static List<int> PlayOrder(List<XElement> measures)
    {
        var endings = new HashSet<string>?[measures.Count];
        HashSet<string>? current = null;
        for (var i = 0; i < measures.Count; i++)
        {
            var marks = measures[i].Elements("barline").Elements("ending").ToList();
            if (marks.FirstOrDefault(e => (string?)e.Attribute("type") == "start") is { } start)
                current = [.. ((string?)start.Attribute("number") ?? "1").Split(',', ' ', StringSplitOptions.RemoveEmptyEntries)];
            endings[i] = current;
            if (marks.Any(e => (string?)e.Attribute("type") is "stop" or "discontinue")) current = null;
        }

        var order = new List<int>();
        int begin = 0, pass = 1;
        for (var i = 0; i < measures.Count && order.Count < 5000; i++)
        {
            var repeats = measures[i].Elements("barline").Elements("repeat").ToList();
            if (repeats.Any(r => (string?)r.Attribute("direction") == "forward") && begin != i) { begin = i; pass = 1; }
            if (endings[i] is { } allowed && !allowed.Contains(pass.ToString(CultureInfo.InvariantCulture))) continue;
            order.Add(i);
            if (repeats.FirstOrDefault(r => (string?)r.Attribute("direction") == "backward") is { } back)
            {
                var times = int.TryParse((string?)back.Attribute("times"), out var t) ? t : 2;
                if (pass < times) { pass++; i = begin - 1; }
                else { pass = 1; begin = i + 1; }
            }
        }
        return order;
    }

    private static int Pitch(XElement e, string step, string alter) =>
        Steps[Math.Clamp(((string?)e.Element(step) ?? "C").Trim()[0] - 'A', 0, 6)] + (int)Number(e.Element(alter));

    private static double Number(XElement? e) => e is not null && double.TryParse(e.Value, CultureInfo.InvariantCulture, out var v) ? v : 0;

    private static XDocument Parse(byte[] data)
    {
        if (data.Length > 2 && data[0] == 'P' && data[1] == 'K') // .mxl is a zip file
        {
            using var zip = new ZipArchive(new MemoryStream(data));
            var entry = zip.Entries.FirstOrDefault(e => !e.FullName.StartsWith("META-INF", StringComparison.OrdinalIgnoreCase)
                && (e.Name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) || e.Name.EndsWith(".musicxml", StringComparison.OrdinalIgnoreCase)))
                ?? throw new InvalidDataException("There is no score inside this .mxl file.");
            using var stream = entry.Open();
            return Load(stream);
        }
        return Load(new MemoryStream(data));

        static XDocument Load(Stream stream)
        {
            // Scores refer to a DTD on the internet; never fetch it
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
            try { return XDocument.Load(reader); }
            catch (XmlException e) { throw new InvalidDataException("This is not a valid MusicXML file.", e); }
        }
    }

    private sealed record Note(double At, double Length, int Pitch, int Staff, bool TieStop, List<(string Verse, string Text, bool NewWord)> Words);

    /// <summary>Positions in quarter notes from the start of the measure.</summary>
    private sealed class Measure
    {
        public double Length { get; set; }
        public double Beat { get; set; } = 1;
        public List<Note> Notes { get; } = [];
        public List<(double At, Chord? Chord, string Label)> Harmonies { get; } = [];
        public List<(double At, double Bpm)> Tempos { get; } = [];
    }
}
