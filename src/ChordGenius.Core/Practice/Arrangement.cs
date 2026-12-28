namespace ChordGenius.Core.Practice;

public readonly record struct KeyRange(int Low, int High)
{
    public int Count => High - Low + 1;
    public bool Contains(int key) => key >= Low && key <= High;

    public static KeyRange Of(string? keyboard) => keyboard switch
    {
        not null when keyboard.StartsWith("ROLI Piano M", StringComparison.OrdinalIgnoreCase) => new(48, 71),
        not null when keyboard.StartsWith("ROLI Piano", StringComparison.OrdinalIgnoreCase) => new(36, 84),
        not null when keyboard.Contains("MiniLab", StringComparison.OrdinalIgnoreCase) => new(48, 72),
        not null when keyboard.Contains("49") => new(36, 84),
        not null when keyboard.Contains("61") => new(36, 96),
        _ => new(21, 108),
    };
}

public enum TargetState { Waiting, Hit, Missed }

/// <summary>Something to press: one melody key, or the one to three keys of a chord.</summary>
public sealed class Target
{
    public required double Start { get; init; }
    public required double Length { get; init; }
    public required int[] Keys { get; init; }
    public required string Label { get; init; }
    public Chord? Chord { get; init; }
    public int Velocity { get; init; } = 90;
    public bool IsChord => Chord is not null;
    public double End => Start + Length;

    public TargetState State { get; set; }
    /// <summary>Song time at which it was hit; negative = not yet.</summary>
    public double HitAt { get; set; } = -1;
    /// <summary>Its place among everything the player has to play.</summary>
    public int Index { get; set; }
    /// <summary>What its points were multiplied by, and the speed at that moment.</summary>
    public int Multiplier { get; set; } = 1;
    public double Speed { get; set; } = 1;
    /// <summary>Seconds of the song it earned the hold bonus for.</summary>
    public double Held { get; set; }
    /// <summary>Song time until which it was held down after being hit; negative = not held.</summary>
    public double HeldUntil { get; set; } = -1;
}

/// <summary>A song laid out on a real keyboard: melody right of the split, one-finger chords left of it.</summary>
public sealed class Arrangement
{
    private static readonly string[] Letters = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "Bb", "B"];
    /// <summary>A full octave of roots, plus the three keys that a chord on the lowest root needs to its left.</summary>
    private const int ChordZone = 15;
    private const int SmallChordZone = 12;

    public Arrangement(Song song, int melodyTrack, KeyRange range, int preferredSplit, bool topNoteOnly = false, bool easy = false)
    {
        Song = song;
        Range = range;
        MelodyTrack = melodyTrack;
        TopNoteOnly = topNoteOnly;
        Easy = easy;
        var chords = song.ChordsOrGuess(melodyTrack);
        var notes = melodyTrack >= 0 ? song.Tracks[melodyTrack].Notes : [];
        var version = easy && melodyTrack >= 0 ? new EasyVersion(song, melodyTrack) : null;
        if (version is not null) (notes, chords) = (version.Melody, EasyVersion.Simplify(chords));
        else if (topNoteOnly) notes = notes.GroupBy(n => Math.Round(n.Start, 2)).Select(g => g.MaxBy(n => n.Pitch)!).ToList();

        var zone = chords.Count == 0 ? 0 : range.Count >= 37 ? ChordZone : SmallChordZone;
        var firstRight = range.Low + zone;
        // A split point made on another keyboard may lie outside this one
        if (!range.Contains(preferredSplit)) preferredSplit = range.Low + range.Count / 2 / 12 * 12;
        // Whole octaves up or down, so that as few notes as possible fall off the keyboard
        var shift = new[] { 0, 12, -12, 24, -24, 36, -36 }
            .MinBy(s => notes.Count(n => n.Pitch + s < firstRight || n.Pitch + s > range.High) * 100 + Math.Abs(s));
        OctaveShift = shift / 12;
        int Place(int pitch)
        {
            pitch += shift;
            while (pitch < firstRight) pitch += 12;
            while (pitch > range.High) pitch -= 12;
            return pitch;
        }
        var placed = notes.Select(n => n with { Pitch = Place(n.Pitch) }).ToList();
        var lowest = placed.Count > 0 ? placed.Min(n => n.Pitch) : preferredSplit;
        Split = chords.Count == 0 ? range.Low : Math.Clamp(Math.Min(preferredSplit, lowest), firstRight, range.High);

        var targets = placed.DistinctBy(n => (Math.Round(n.Start, 3), n.Pitch))
            .Select(n => new Target { Start = n.Start, Length = n.Length, Keys = [n.Pitch], Label = Letters[n.Pitch % 12], Velocity = n.Velocity }).ToList();
        foreach (var chord in chords) targets.Add(new Target { Start = chord.Start, Length = chord.Length, Keys = ChordKeys(chord.Chord), Label = chord.Label, Chord = chord.Chord });
        Targets = targets.OrderBy(t => t.Start).ThenBy(t => t.IsChord).ToList();
        Backing = song.Tracks.Select((track, i) => i == melodyTrack ? null : version?.Taken.Any(t => t.Track == i) != true ? track
            : track with { Notes = track.Notes.Where(n => !version.Taken.Any(t => t.Track == i && n.Start >= t.From - 0.05 && n.Start < t.To)).ToList() }).OfType<SongTrack>().ToList();
        Length = Math.Max(song.Length, Targets.Count > 0 ? Targets.Max(t => t.End) : 0);
    }

    public Song Song { get; }
    public KeyRange Range { get; }
    public int MelodyTrack { get; }
    public bool TopNoteOnly { get; }
    /// <summary>See <see cref="EasyVersion"/>.</summary>
    public bool Easy { get; }
    /// <summary>First key of the right hand, possibly lower than usual so the melody fits.</summary>
    public int Split { get; }
    public int OctaveShift { get; }
    public IReadOnlyList<Target> Targets { get; }
    public IReadOnlyList<SongTrack> Backing { get; }
    public double Length { get; }

    private int[] ChordKeys(Chord chord)
    {
        var root = Split - 1;
        while (root % 12 != chord.RootPitchClass) root--;
        int[] Keys(int r) => chord.Quality switch
        {
            ChordQuality.Minor => [Chord.NearestLeft(r, black: true), r],
            ChordQuality.Seventh => [Chord.NearestLeft(r, black: false), r],
            ChordQuality.MinorSeventh => [.. new[] { Chord.NearestLeft(r, black: true), Chord.NearestLeft(r, black: false) }.Order(), r],
            _ => [r],
        };
        return Keys(root).Where(Range.Contains).ToArray();
    }
}
