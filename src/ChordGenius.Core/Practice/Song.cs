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
    /// <summary>The words that came with the file; empty for most songs.</summary>
    public IReadOnlyList<LyricLine> Lyrics { get; init; } = [];
    public double Length => Tracks.SelectMany(t => t.Notes).Select(n => n.End).DefaultIfEmpty(0).Max();

    /// <summary>The track that most looks like something to sing or play with the right hand.</summary>
    public int GuessMelody() => Tracks.Count == 0 ? -1 : TrackOfTheWords() ?? Enumerable.Range(0, Tracks.Count).MaxBy(MelodyScore);

    /// <summary>The track with a note for every syllable and hardly any others: that is the voice, whatever it is called.</summary>
    private int? TrackOfTheWords()
    {
        const int enoughWords = 12;
        const double together = 0.08, alike = 0.75;
        var words = Lyrics.SelectMany(l => l.Syllables).Select(s => s.Start).ToArray();
        if (words.Length < enoughWords) return null;
        double Alike(int index)
        {
            if (Tracks[index].IsDrums) return 0;
            var notes = SungLine(index).Select(n => n.Start).ToArray();
            int both = 0, w = 0, n = 0;
            while (w < words.Length && n < notes.Length)
                if (Math.Abs(words[w] - notes[n]) < together) { both++; w++; n++; }
                else if (words[w] < notes[n]) w++;
                else n++;
            return 2.0 * both / (words.Length + notes.Length);
        }
        var (index, best) = Enumerable.Range(0, Tracks.Count).Select(i => (i, Alike(i))).MaxBy(t => t.Item2);
        return best >= alike ? index : null;
    }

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

    /// <summary>What to sing: the highest note at every moment of the melody, exactly as written.</summary>
    public IReadOnlyList<SongNote> SungLine(int melody) => melody < 0 ? [] : EasyVersion.TopLine(Tracks[melody].Notes);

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
