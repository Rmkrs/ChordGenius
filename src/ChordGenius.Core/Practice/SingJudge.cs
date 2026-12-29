namespace ChordGenius.Core.Practice;

/// <summary>
/// What was measured of a voice, a hundred times a second: the pitch and the loudness, never the sound. Three lists of the same length,
/// to find out afterwards why a note was judged as it was.
/// </summary>
/// <param name="At">Milliseconds in the song.</param>
/// <param name="Pitch">Hundredths of a semitone (MIDI note number times 100); 0 = no clear pitch.</param>
/// <param name="Level">dB.</param>
public sealed record VoiceLine(List<int> At, List<int> Pitch, List<int> Level);

/// <summary>A round of singing, for the history.</summary>
/// <param name="Notes">How every note with a word went; null for rounds from before this was kept.</param>
public sealed record SungRound(DateTime At, int Points, double Percent, double Speed, IReadOnlyList<SungMark>? Notes = null)
{
    /// <summary>From these parts of a note it is in tune, or partly; and from this part a line is good.</summary>
    public const double InTune = 0.85, Nearly = 0.4, GoodLine = 0.6;

    /// <summary>The lines of the song, each with how much of it was in tune (0 to 1).</summary>
    public List<(LyricLine Line, double Part)> Lines(IReadOnlyList<LyricLine> words)
    {
        var result = new List<(LyricLine, double)>();
        if (Notes is null) return result;
        foreach (var line in words)
        {
            var notes = Notes.Where(n => n.Start >= line.Start - 0.05 && n.Start < line.End - 0.01).ToList();
            var length = notes.Sum(n => n.Length);
            if (length > 0) result.Add((line, notes.Sum(n => n.Part * n.Length) / length));
        }
        return result;
    }
}

/// <param name="TooSoft">Lost because the voice stayed under the threshold, although the pitch was right.</param>
/// <summary>One note of a round, and how much of it was in tune (0 to 1). What the voice sounded like is not kept.</summary>
public sealed record SungMark(double Start, double Length, int Pitch, double Part, bool TooSoft = false);

/// <summary>
/// Listens to a voice and compares it with the melody. Only the pitch counts, and in any octave: a low voice sings a high song just as well.
/// All positions are seconds of the song.
/// </summary>
public sealed class SingJudge
{
    /// <summary>Semitones away from the note that are still right, and still half right.</summary>
    public const double Right = 0.65, Near = 1.25;
    /// <summary>This part of a note is enough for all its points: consonants and sliding into a note have no pitch.</summary>
    private const double Enough = 0.7;
    /// <summary>
    /// The right pitch still belongs to its note this many seconds after it, or before it. Words begin with consonants, and nobody hears
    /// a voice that is a tenth of a second behind; but between quick notes that would be most of a note.
    /// </summary>
    private const double Late = 0.15, Early = 0.05;
    public const int Best = 100_000;
    private const double Remember = 8;

    public sealed class SungNote(SongNote note)
    {
        public SongNote Note { get; } = note;
        internal double Credit;
        /// <summary>Seconds in tune, but softer than what counts.</summary>
        internal double Soft;
        /// <summary>The pitch was right for most of it, and only the loudness was not.</summary>
        public bool TooSoft => Part <= SungRound.Nearly && Credit + Soft > Note.Length * 0.4 && Soft > Credit;
        /// <summary>False = a note without a word of its own: sing it or leave it, it makes no difference to the points.</summary>
        public bool Counts { get; internal set; } = true;
        /// <summary>0 to 1.</summary>
        public double Part => Math.Min(1, Credit / (Note.Length * Enough));
    }

    /// <summary>
    /// What a note can still become when the rest of it is sung well, 0 to 1; once it is over, what it was worth.
    /// So a note that is going well looks good from its first moment, and only gets worse by what really went wrong.
    /// </summary>
    public double Outlook(SungNote note) => Math.Min(1, (note.Credit + Math.Clamp(note.Note.End + Late - Math.Max(last, note.Note.Start), 0, note.Note.Length)) / (note.Note.Length * Enough));

    /// <summary>A moment of the voice, moved to the octave of the melody.</summary>
    public readonly record struct Heard(double At, double Pitch, double Off);

    private readonly List<(double Start, double End, List<SungNote> Notes)> phrases;
    private readonly double allLength, usual;
    private readonly List<SungNote> counted;
    private readonly List<Heard> trace = [];
    private VoiceLine line = new([], [], []);
    private double last = double.MinValue;
    private int nextPhrase;
    private bool fromTheStart;

    public SingJudge(IReadOnlyList<SongNote> melody, IReadOnlyList<LyricLine> lines)
    {
        Notes = melody.Where(n => n.Length > 0).Select(n => new SungNote(n)).ToList();
        OnlyWordsCount(lines);
        counted = Notes.Where(n => n.Counts).ToList();
        allLength = counted.Sum(n => n.Note.Length);
        usual = Notes.Count == 0 ? 60 : Notes.Average(n => n.Note.Pitch);
        phrases = Phrases(lines);
        Reset(double.MinValue);
    }

    public IReadOnlyList<SungNote> Notes { get; }
    public IReadOnlyList<Heard> Trace => trace;
    /// <summary>Everything that was measured since the beginning, or since the last jump.</summary>
    public VoiceLine Line => line;
    /// <summary>Anything softer than this is not the singer but the room: the band from the loudspeakers, a fan, the neighbours. 0 to 1.</summary>
    public double Threshold { get; set; }
    /// <summary>How loud the voice is, 0 to 1.</summary>
    public double Level { get; private set; }
    /// <summary>What the last phrase was worth, and when it ended.</summary>
    public (string Text, double Part, double At) LastPhrase { get; private set; }
    /// <summary>In a row, sung well.</summary>
    public int GoodPhrases { get; private set; }
    public int Points => allLength == 0 ? 0 : (int)Math.Round(counted.Sum(n => n.Part * n.Note.Length) / allLength * Best);
    /// <summary>Of everything that has gone by.</summary>
    public double Percent
    {
        get
        {
            var gone = counted.Where(n => n.Note.End <= last).ToList();
            var length = gone.Sum(n => n.Note.Length);
            return length == 0 ? 0 : 100 * gone.Sum(n => n.Part * n.Note.Length) / length;
        }
    }
    public List<SungMark> Marks() => counted.Select(n => new SungMark(Math.Round(n.Note.Start, 3), Math.Round(n.Note.Length, 3), n.Note.Pitch, Math.Round(n.Part, 2), n.TooSoft)).ToList();
    /// <summary>Heard from before the first note, so the points mean something.</summary>
    public bool WholeSong => fromTheStart && Notes.Any(n => n.Credit > 0);

    /// <param name="pitch">MIDI note number with a fraction; null = silence, breath or noise.</param>
    public void Hear(double position, double? pitch, double level)
    {
        Level = Math.Max(level, Level * 0.9);
        if (position < last - 0.1 || last == double.MinValue || position > last + 1) Reset(position);
        var elapsed = Math.Clamp(position - last, 0, 0.06);
        if (elapsed <= 0) return;
        last = position;
        line.At.Add((int)Math.Round(position * 1000));
        line.Pitch.Add((int)Math.Round((pitch ?? 0) * 100));
        line.Level.Add((int)Math.Round(20 * Math.Log10(Math.Max(level, 1e-5))));
        var note = NoteAt(position);
        var during = note is not null && position >= note.Note.Start && position <= note.Note.End;
        if (pitch is { } sung && level >= Threshold)
        {
            if (Meant(position, sung) is { } meant) (note, during) = (meant, true);
            var target = note?.Note.Pitch ?? usual; // between the notes only for drawing
            var folded = sung - 12 * Math.Round((sung - target) / 12);
            var off = folded - target;
            if (trace.Count > 0 && trace[0].At < position - Remember) trace.RemoveRange(0, trace.FindIndex(t => t.At >= position - Remember) is var keep and >= 0 ? keep : trace.Count);
            trace.Add(new Heard(position, folded, during ? off : double.NaN));
            if (note is not null && during)
                note.Credit += elapsed * (Math.Abs(off) <= Right ? 1 : Math.Abs(off) <= Near ? 0.5 : 0);
        }
        else if (pitch is { } soft && Meant(position, soft) is { } almost && Math.Abs(Folded(soft, almost.Note.Pitch)) <= Right) almost.Soft += elapsed;
        while (nextPhrase < phrases.Count && phrases[nextPhrase].End + Late < position)
        {
            var (_, end, notes) = phrases[nextPhrase++];
            var length = notes.Sum(n => n.Note.Length);
            if (length == 0) continue;
            var part = notes.Sum(n => n.Part * n.Note.Length) / length;
            LastPhrase = (part switch { > 0.92 => "Perfect!", > 0.78 => "Great!", > 0.6 => "Good", > 0.35 => "Okay", _ => "" }, part, end);
            GoodPhrases = part > SungRound.GoodLine ? GoodPhrases + 1 : 0;
        }
    }

    /// <summary>Semitones above or below the target, in whichever octave is nearest.</summary>
    private static double Folded(double pitch, double target) => pitch - target - 12 * Math.Round((pitch - target) / 12);

    /// <summary>The note with this pitch that is there now, was there a moment ago or is about to come; null when the pitch fits none of them.</summary>
    private SungNote? Meant(double position, double pitch)
    {
        SungNote? best = null;
        var least = double.MaxValue;
        foreach (var n in Notes)
        {
            if (n.Note.Start > position + Early) break;
            if (n.Note.End + Late < position) continue;
            var off = Math.Abs(Folded(pitch, n.Note.Pitch));
            if (off > Near) continue;
            var now = position >= n.Note.Start && position <= n.Note.End;
            // First the right pitch, then a note that still needs it, then the note of this moment
            var cost = (off <= Right ? 0 : 8) + (n.Part >= 1 ? 4 : 0) + (n.Counts ? 0 : 2) + (now ? 0 : 1);
            if (cost < least) (best, least) = (n, cost);
        }
        return best;
    }

    /// <summary>The note being sung, or the one that is nearest in the pause between two.</summary>
    private SungNote? NoteAt(double position)
    {
        const double reach = 0.4;
        SungNote? best = null;
        var distance = reach;
        foreach (var n in Notes)
        {
            if (n.Note.Start > position + reach) break;
            var d = position < n.Note.Start ? n.Note.Start - position : position > n.Note.End ? position - n.Note.End : 0;
            if (d < distance) (best, distance) = (n, d);
            if (d == 0) return n;
        }
        return best;
    }

    private void Reset(double position)
    {
        last = position;
        fromTheStart = Notes.Count > 0 && position <= Notes[0].Note.Start;
        foreach (var n in Notes) if (n.Note.End > position) n.Credit = n.Soft = 0;
        trace.Clear();
        line = new([], [], []);
        nextPhrase = phrases.FindIndex(p => p.Start >= position);
        if (nextPhrase < 0) nextPhrase = phrases.Count;
        LastPhrase = ("", 0, double.MinValue);
        GoodPhrases = 0;
    }

    private void OnlyWordsCount(IReadOnlyList<LyricLine> lines)
    {
        const double sameMoment = 0.2;
        var syllables = lines.SelectMany(l => l.Syllables).ToList();
        if (syllables.Count == 0 || Notes.Count == 0) return;
        var withWord = new HashSet<SungNote>();
        var i = 0;
        foreach (var syllable in syllables)
        {
            double Away(int note) => Math.Abs(Notes[note].Note.Start - syllable.Start);
            while (i + 1 < Notes.Count && Away(i + 1) < Away(i)) i++;
            if (Away(i) < sameMoment) withWord.Add(Notes[i]);
        }
        // Words that are not in time with this melody say nothing about it
        if (withWord.Count < syllables.Count / 2) return;
        foreach (var note in Notes) note.Counts = withWord.Contains(note);
    }

    private List<(double, double, List<SungNote>)> Phrases(IReadOnlyList<LyricLine> lines)
    {
        if (lines.Count > 0)
            return lines.Select(l => (l.Start, l.End, counted.Where(n => n.Note.Start >= l.Start - 0.05 && n.Note.Start < l.End - 0.01).ToList())).ToList();
        const double pause = 0.6;
        var result = new List<(double, double, List<SungNote>)>();
        var group = new List<SungNote>();
        foreach (var n in Notes)
        {
            if (group.Count > 0 && n.Note.Start - group[^1].Note.End > pause) { result.Add((group[0].Note.Start, group[^1].Note.End, group)); group = []; }
            group.Add(n);
        }
        if (group.Count > 0) result.Add((group[0].Note.Start, group[^1].Note.End, group));
        return result;
    }
}
