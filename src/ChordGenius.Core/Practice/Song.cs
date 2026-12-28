namespace ChordGenius.Core.Practice;

/// <summary>Times are seconds from the start of the song at normal speed.</summary>
public sealed record SongNote(double Start, double Length, int Pitch, int Velocity = 90)
{
    public double End => Start + Length;
}

/// <param name="Chord">What to finger: one of the four one-finger chord types.</param>
/// <param name="Label">What the song says, for example "Cmaj7".</param>
public sealed record ChordMark(double Start, double Length, Chord Chord, string Label);

/// <param name="Volume">0 to 127, as in MIDI. Files for singing along have the voice at 0.</param>
public sealed record SongTrack(string Name, int Channel, int Program, IReadOnlyList<SongNote> Notes, int Volume = 100)
{
    public const int DrumChannel = 9;
    public bool IsDrums => Channel == DrumChannel;
}

/// <summary>A song as read from a file, before choosing which track is the melody.</summary>
public sealed record Song(string Title, IReadOnlyList<SongTrack> Tracks, IReadOnlyList<ChordMark> Chords, IReadOnlyList<double> Bars, IReadOnlyList<double> Beats)
{
    public double Length => Tracks.SelectMany(t => t.Notes).Select(n => n.End).DefaultIfEmpty(0).Max();

    /// <summary>The track that most looks like something to sing or play with the right hand.</summary>
    public int GuessMelody() => Tracks.Count == 0 ? -1 : Enumerable.Range(0, Tracks.Count).MaxBy(MelodyScore);

    public double MelodyScore(int index)
    {
        // A voice is always the tune; an instrument that is called "lead" often only plays around it
        string[] sung = ["melod", "vocal", "voice", "vox", "sing", "zang"], leading = ["lead", "right", "solo"], following = ["back", "bass", "pad", "chord", "rhythm"];
        var track = Tracks[index];
        if (track.IsDrums || track.Notes.Count == 0) return double.MinValue;
        bool Named(string[] words) => words.Any(w => track.Name.Contains(w, StringComparison.OrdinalIgnoreCase));
        var pitch = track.Notes.Average(n => n.Pitch);
        var overlaps = track.Notes.Zip(track.Notes.Skip(1)).Count(p => p.Second.Start < p.First.End - 0.05);
        var singleNotes = 1 - overlaps / (double)track.Notes.Count;
        var coverage = Math.Min(1, track.Notes.Sum(n => n.Length) / Math.Max(1, Length));
        return (Named(sung) ? 100 : 0) + (Named(leading) ? 50 : 0) - (Named(following) ? 60 : 0)
            + singleNotes * 30 + coverage * 25 - Math.Abs(pitch - 70) * 1.2;
    }

    /// <summary>The chords written in the file, or else worked out from the notes.</summary>
    public IReadOnlyList<ChordMark> ChordsOrGuess(int melody) => Chords.Count > 0 ? Chords : ChordFinder.Find(this, melody);

    public static Song Load(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".mid" or ".midi" or ".kar" => MidiSong.Read(File.ReadAllBytes(path), Path.GetFileNameWithoutExtension(path)),
        ".mxl" or ".musicxml" or ".xml" => MusicXmlSong.Read(File.ReadAllBytes(path), Path.GetFileNameWithoutExtension(path)),
        ".txt" => TextSong.Read(File.ReadAllText(path)),
        var other => throw new InvalidDataException($"I can't read {other} files. Use MIDI (.mid) or MusicXML (.musicxml, .mxl)."),
    };
}
