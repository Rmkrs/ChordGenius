namespace ChordGenius.Core.Practice;

/// <summary>
/// A song the way a teacher would write it out for a beginner: one note at a time without the quick ornaments, chords of two fingers
/// at most, and where the melody is silent for long (an intro, a solo) the other lead instrument, simplified even more.
/// </summary>
public sealed class EasyVersion
{
    private const double SameMoment = 0.03;
    private static readonly string[] Accompaniment = ["back", "bass", "pad", "chord", "rhythm", "string", "accomp", "begeleid"];

    /// <summary>What the player took over from another track, so the band should not play it too.</summary>
    public readonly record struct Borrowed(int Track, double From, double To);

    public IReadOnlyList<SongNote> Melody { get; }
    public IReadOnlyList<Borrowed> Taken { get; }

    public EasyVersion(Song song, int melody)
    {
        var beat = Typical(song.Beats, 0.5);
        var bar = Typical(song.Bars, beat * 4);
        // Sixteenths are the quickest notes to keep, or eighths in what is borrowed from an instrument
        var line = Thin(TopLine(song.Tracks[melody].Notes), Math.Clamp(beat / 4 * 0.9, 0.12, 0.25));
        var taken = new List<Borrowed>();
        var second = SecondLead(song, melody);
        if (second >= 0 && line.Count > 0)
        {
            var other = Thin(TopLine(song.Tracks[second].Notes), Math.Clamp(beat / 2 * 0.9, 0.2, 0.5));
            var usual = line.Average(n => n.Pitch);
            var edges = line.Select(n => (n.Start, n.End)).Prepend((0, 0)).Append((song.Length, song.Length)).ToList();
            var added = new List<SongNote>();
            for (var i = 1; i < edges.Count; i++)
            {
                var (from, to) = (edges[i - 1].Item2, edges[i].Item1);
                if (to - from < bar * 1.75) continue;
                if (i > 1) from += beat / 2; // a moment to move the hand
                if (i < edges.Count - 1) to -= beat / 2;
                var part = other.Where(n => n.Start >= from - 0.001 && n.Start < to - beat / 4).ToList();
                if (part.Count == 0) continue;
                var octaves = (int)Math.Round((usual - part.Average(n => n.Pitch)) / 12) * 12;
                added.AddRange(part.Select(n => n with { Pitch = n.Pitch + octaves, Length = Math.Min(n.End, to) - n.Start }));
                taken.Add(new Borrowed(second, from, to));
            }
            line = line.Concat(added).OrderBy(n => n.Start).ToList();
        }
        (Melody, Taken) = (line, taken);
    }

    /// <summary>Minor sevenths take three fingers and hardly sound different from plain minor.</summary>
    public static List<ChordMark> Simplify(IReadOnlyList<ChordMark> chords)
    {
        var result = new List<ChordMark>();
        foreach (var mark in chords)
        {
            var easy = mark.Chord.Quality == ChordQuality.MinorSeventh ? mark with { Chord = mark.Chord with { Quality = ChordQuality.Minor }, Label = mark.Chord.Name[..^1] } : mark;
            if (easy != mark && result.Count > 0 && result[^1] is var last && last.Chord == easy.Chord && easy.Start - (last.Start + last.Length) < SameMoment)
                result[^1] = last with { Length = easy.Start + easy.Length - last.Start };
            else result.Add(easy);
        }
        return result;
    }

    /// <summary>The highest note at every moment, each ending where the next begins.</summary>
    internal static List<SongNote> TopLine(IReadOnlyList<SongNote> notes)
    {
        var line = new List<SongNote>();
        foreach (var note in notes.OrderBy(n => n.Start).ThenByDescending(n => n.Pitch))
        {
            if (line.Count > 0)
            {
                var last = line[^1];
                if (note.Start - last.Start < SameMoment)
                {
                    if (note.Pitch > last.Pitch) line[^1] = note;
                    continue;
                }
                if (note.Pitch < last.Pitch && note.End <= last.End) continue; // moves underneath a held note
                if (last.End > note.Start) line[^1] = last with { Length = note.Start - last.Start };
            }
            line.Add(note);
        }
        return line;
    }

    /// <summary>Of notes that follow each other too quickly only the longer one stays.</summary>
    private static List<SongNote> Thin(List<SongNote> line, double quickest)
    {
        var result = new List<SongNote>();
        foreach (var note in line)
        {
            if (result.Count == 0 || note.Start - result[^1].Start >= quickest) { result.Add(note); continue; }
            var last = result[^1];
            // The one that stays takes the place of both
            result[^1] = (note.Length > last.Length ? last with { Pitch = note.Pitch, Velocity = note.Velocity } : last) with { Length = Math.Max(last.End, note.End) - last.Start };
        }
        return result;
    }

    private static int SecondLead(Song song, int melody)
    {
        var candidates = Enumerable.Range(0, song.Tracks.Count).Where(i => i != melody && song.Tracks[i] is { IsDrums: false, Volume: > 0, Notes.Count: > 0 } track
            && !Accompaniment.Any(w => track.Name.Contains(w, StringComparison.OrdinalIgnoreCase)) && track.Notes.Average(n => n.Pitch) >= 58).ToList();
        return candidates.Count == 0 ? -1 : candidates.MaxBy(i => song.MelodyScore(i));
    }

    private static double Typical(IReadOnlyList<double> times, double otherwise)
    {
        var steps = times.Zip(times.Skip(1), (a, b) => b - a).Where(d => d > 0.05).Order().ToList();
        return steps.Count == 0 ? otherwise : steps[steps.Count / 2];
    }
}
