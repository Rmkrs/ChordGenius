namespace ChordGenius.Core;

public enum ChordQuality { Major, Minor, Seventh, MinorSeventh }

/// <summary>A chord as fingered with the Yamaha "Single Finger" rules.</summary>
public readonly record struct Chord(int RootPitchClass, ChordQuality Quality)
{
    private static readonly string[] Names = ["C", "C#", "D", "Eb", "E", "F", "F#", "G", "Ab", "A", "Bb", "B"];

    /// <summary>All chord tones are folded into this octave (C3..B3), so changing chords moves the notes as little as possible.</summary>
    private const int ChordWindowLow = 48;
    private const int BassWindowLow = 36;

    public string Name => Names[RootPitchClass] + Quality switch
    {
        ChordQuality.Minor => "m",
        ChordQuality.Seventh => "7",
        ChordQuality.MinorSeventh => "m7",
        _ => "",
    };

    public IReadOnlySet<int> Notes(bool withBass)
    {
        int[] intervals = Quality switch
        {
            ChordQuality.Minor => [0, 3, 7],
            ChordQuality.Seventh => [0, 4, 7, 10],
            ChordQuality.MinorSeventh => [0, 3, 7, 10],
            _ => [0, 4, 7],
        };
        var root = RootPitchClass;
        var notes = intervals.Select(i => ChordWindowLow + (root + i) % 12).ToHashSet();
        if (withBass) notes.Add(BassWindowLow + root);
        return notes;
    }

    public static bool IsBlack(int note) => (note % 12) is 1 or 3 or 6 or 8 or 10;

    /// <summary>The nearest white (or black) key to the left of a key.</summary>
    public static int NearestLeft(int note, bool black)
    {
        var n = note - 1;
        while (IsBlack(n) != black) n--;
        return n;
    }

    /// <summary>Root alone = major, + white key left = 7, + black key left = m, + both = m7.</summary>
    public static Chord FromKeys(int root, Func<int, bool> isHeld)
    {
        var white = isHeld(NearestLeft(root, black: false));
        var black = isHeld(NearestLeft(root, black: true));
        return new Chord(root % 12, (white, black) switch
        {
            (true, true) => ChordQuality.MinorSeventh,
            (true, false) => ChordQuality.Seventh,
            (false, true) => ChordQuality.Minor,
            _ => ChordQuality.Major,
        });
    }
}
