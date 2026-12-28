using System.Globalization;

namespace ChordGenius.Core.Practice;

/// <summary>
/// Small text format for writing a song by hand:
/// <code>
/// title: Example
/// tempo: 120          (quarter notes per minute)
/// time: 4/4
/// unit: 1/8           (length of a note without a number)
/// melody: E4 D4:2 -:1 | C4:4
/// chords: C:8 | G7:8
/// </code>
/// "-" is a rest, "|" is only for reading, and lines may be repeated to continue them.
/// </summary>
public static class TextSong
{
    public static Song Read(string text)
    {
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in text.Split('\n'))
        {
            var colon = line.IndexOf(':');
            if (colon <= 0 || line.TrimStart().StartsWith('#')) continue;
            var key = line[..colon].Trim();
            var value = line[(colon + 1)..].Trim();
            fields[key] = key is "melody" or "chords" && fields.TryGetValue(key, out var before) ? $"{before} {value}" : value;
        }
        (int, int) Fraction(string key, string standard)
        {
            var parts = fields.GetValueOrDefault(key, standard).Split('/');
            return (int.Parse(parts[0], CultureInfo.InvariantCulture), int.Parse(parts[1], CultureInfo.InvariantCulture));
        }
        var perQuarter = 60 / double.Parse(fields.GetValueOrDefault("tempo", "120"), CultureInfo.InvariantCulture);
        var (count, beatUnit) = Fraction("time", "4/4");
        var (top, bottom) = Fraction("unit", "1/8");
        var unit = 4.0 * top / bottom * perQuarter;
        var pickup = double.Parse(fields.GetValueOrDefault("pickup", "0"), CultureInfo.InvariantCulture) * unit;

        List<(double Start, double Length, string Name)> Items(string key)
        {
            var items = new List<(double, double, string)>();
            double at = 0;
            foreach (var token in fields.GetValueOrDefault(key, "").Split([' ', '|', '\t', '\r'], StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = token.Split(':');
                var length = (parts.Length > 1 ? double.Parse(parts[1], CultureInfo.InvariantCulture) : 1) * unit;
                if (parts[0] != "-") items.Add((at, length, parts[0]));
                at += length;
            }
            return items;
        }

        var melody = Items("melody").Select(m => new SongNote(m.Start, m.Length, NotePitch(m.Name))).ToList();
        if (melody.Count == 0) throw new InvalidDataException("This text file has no melody line.");
        var chords = Items("chords").Select(c => new ChordMark(c.Start, c.Length, ReadChord(c.Name), c.Name)).ToList();
        var end = melody[^1].End;
        var bar = count * 4.0 / beatUnit * perQuarter;
        var bars = new List<double>();
        for (var b = pickup; b < end - 0.001; b += bar) bars.Add(b);
        var inBar = beatUnit >= 8 && count % 3 == 0 && count > 3 ? count / 3 : count; // 6/8 is felt in two
        var beats = bars.SelectMany(b => Enumerable.Range(0, inBar).Select(i => b + i * bar / inBar)).Where(b => b < end - 0.001).ToList();
        return new Song(fields.GetValueOrDefault("title", "Untitled"), [new SongTrack("Melody", 0, 0, melody)], chords, bars, beats);
    }

    public static int NotePitch(string name)
    {
        var octave = name.Length - 1;
        return 12 * (int.Parse(name[octave..], CultureInfo.InvariantCulture) + 1) + PitchClass(name[..octave]);
    }

    private static Chord ReadChord(string name)
    {
        var rootLength = name.Length > 1 && name[1] is '#' or 'b' ? 2 : 1;
        var quality = name[rootLength..] switch
        {
            "" => ChordQuality.Major,
            "m" => ChordQuality.Minor,
            "7" => ChordQuality.Seventh,
            "m7" => ChordQuality.MinorSeventh,
            _ => throw new InvalidDataException($"I don't know the chord '{name}'. Use for example G, Gm, G7 or Gm7."),
        };
        return new Chord((PitchClass(name[..rootLength]) + 12) % 12, quality);
    }

    private static int PitchClass(string name)
    {
        var index = name.Length > 0 ? "CDEFGAB".IndexOf(char.ToUpperInvariant(name[0])) : -1;
        if (index < 0) throw new InvalidDataException($"I don't know the note '{name}'.");
        return new[] { 0, 2, 4, 5, 7, 9, 11 }[index] + (name.Length > 1 ? name[1] == '#' ? 1 : -1 : 0);
    }
}

/// <summary>Old, free music to start with.</summary>
public static class BuiltInSongs
{
    public static IReadOnlyList<Song> All { get; } =
    [
        TextSong.Read("""
            title: Ode to Joy (easy start)
            tempo: 100
            time: 4/4
            unit: 1/4
            melody: E4 E4 F4 G4 | G4 F4 E4 D4 | C4 C4 D4 E4 | E4:1.5 D4:0.5 D4:2
            melody: E4 E4 F4 G4 | G4 F4 E4 D4 | C4 C4 D4 E4 | D4:1.5 C4:0.5 C4:2
            melody: D4 D4 E4 C4 | D4 E4:0.5 F4:0.5 E4 C4 | D4 E4:0.5 F4:0.5 E4 D4 | C4 D4 G4:2
            melody: E4 E4 F4 G4 | G4 F4 E4 D4 | C4 C4 D4 E4 | D4:1.5 C4:0.5 C4:2
            chords: C:4 | G7:4 | C:4 | G7:4 | C:4 | G7:4 | C:4 | G7:2 C:2
            chords: G7:2 C:2 | G7:2 C:2 | G7:2 E7:2 | Am:2 G:2 | C:4 | G7:4 | C:4 | G7:2 C:2
            """),
        TextSong.Read("""
            title: Für Elise (first part)
            tempo: 66
            time: 3/8
            unit: 1/16
            pickup: 2
            melody: E5 D#5 | E5 D#5 E5 B4 D5 C5 | A4:2 - C4 E4 A4 | B4:2 - E4 G#4 B4 | C5:2 - E4 E5 D#5
            melody: E5 D#5 E5 B4 D5 C5 | A4:2 - C4 E4 A4 | B4:2 - E4 C5 B4 | A4:4 E5 D#5
            melody: E5 D#5 E5 B4 D5 C5 | A4:2 - C4 E4 A4 | B4:2 - E4 G#4 B4 | C5:2 - E4 E5 D#5
            melody: E5 D#5 E5 B4 D5 C5 | A4:2 - C4 E4 A4 | B4:2 - E4 C5 B4 | A4:2 - B4 C5 D5
            melody: E5:3 G4 F5 E5 | D5:3 F4 E5 D5 | C5:3 E4 D5 C5 | B4:4 E5 D#5
            melody: E5 D#5 E5 B4 D5 C5 | A4:2 - C4 E4 A4 | B4:2 - E4 G#4 B4 | C5:2 - E4 E5 D#5
            melody: E5 D#5 E5 B4 D5 C5 | A4:2 - C4 E4 A4 | B4:2 - E4 C5 B4 | A4:6
            chords: -:2 | -:6 | Am:6 | E:6 | Am:6 | -:6 | Am:6 | E:6 | Am:6 | -:6 | Am:6 | E:6 | Am:6 | -:6 | Am:6 | E:6 | Am:6
            chords: C:6 | G:6 | Am:6 | E:6 | -:6 | Am:6 | E:6 | Am:6 | -:6 | Am:6 | E:6 | Am:6
            """),
    ];
}
