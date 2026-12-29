namespace ChordGenius.Core.Practice;

/// <summary>
/// One file has three quiet instruments, another has twelve at full volume. Estimates from the notes how loud the band will be, so
/// that every song can be played equally loud.
/// </summary>
public static class BandLevel
{
    /// <summary>Loudness (RMS) of one note at full strength and volume, measured with real songs and an ordinary General MIDI SoundFont.</summary>
    private const double OneNote = 0.055;
    /// <summary>What the louder parts of a song should be: about as loud as two notes of the player.</summary>
    private const double Wanted = 0.12;

    /// <summary>What to multiply the sound of the band with.</summary>
    public static double Gain(IReadOnlyList<SongTrack> band)
    {
        const double window = 0.4, drumLasts = 0.12, smallest = 0.15, largest = 4;
        static double Full(double value) => Math.Pow(value / 127, 4); // the power of a sound; its strength goes with the square
        var length = band.SelectMany(t => t.Notes).Select(n => n.End).DefaultIfEmpty(0).Max();
        var power = new double[(int)(length / window) + 2];
        foreach (var track in band)
            foreach (var note in track.Notes)
            {
                var strength = Full(note.Velocity) * Full(track.Volume);
                var end = note.Start + (track.IsDrums ? drumLasts : note.Length);
                for (var w = Math.Max(0, (int)(note.Start / window)); w < power.Length && w * window < end; w++)
                    power[w] += strength * Math.Max(0, Math.Min(end, (w + 1) * window) - Math.Max(note.Start, w * window)) / window;
            }
        var sounding = power.Where(p => p > 0).Order().ToList();
        if (sounding.Count == 0) return 1;
        var loud = Math.Sqrt(sounding[(int)(sounding.Count * 0.9)]) * OneNote;
        return Math.Clamp(Wanted / loud, smallest, largest);
    }
}
