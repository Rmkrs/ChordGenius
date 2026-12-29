using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ChordGenius.Core.Practice;

public enum TakeEventKind { Key, Chord, Sound, Speed }

/// <summary>Something that happened while playing. What A and B mean depends on the kind, see the methods that make one.</summary>
/// <param name="At">Position in the song, in seconds.</param>
public readonly record struct TakeEvent(double At, TakeEventKind Kind, int A, int B = 0)
{
    public static TakeEvent Key(double at, int key, bool down, bool left) => new(at, TakeEventKind.Key, key, (down ? 1 : 0) | (left ? 2 : 0));
    public static TakeEvent Chorded(double at, Chord? chord) => new(at, TakeEventKind.Chord, chord?.RootPitchClass ?? -1, (int)(chord?.Quality ?? 0));
    /// <summary>A MIDI message exactly as it went to the instrument.</summary>
    public static TakeEvent Sounded(double at, int message) => new(at, TakeEventKind.Sound, message);
    public static TakeEvent SpeedChanged(double at, double speed) => new(at, TakeEventKind.Speed, (int)Math.Round(speed * 1000));

    [JsonIgnore] public bool Down => (B & 1) != 0;
    [JsonIgnore] public bool Left => (B & 2) != 0;
    [JsonIgnore] public Chord? Chord => A < 0 ? null : new Chord(A, (ChordQuality)B);
}

/// <summary>What became of one note or chord.</summary>
/// <param name="Late">Real seconds late (positive) or early.</param>
/// <param name="Held">The part (0 to 1) that was held; 1 for notes too short to matter.</param>
/// <param name="HitAt">Position in the song at which it was played.</param>
public sealed record TakeNote(double Start, double Length, int Key, bool IsChord, string Label, bool Hit, double Late, double Held, double HitAt);

public readonly record struct CurvePoint(double At, int Points);

/// <summary>From the perfect score down to the real one. The parts add up exactly.</summary>
public sealed record ScoreCard(int Perfect, int Score, int Timing, int Holding, int Missed, int Streaks);

/// <summary>One time that a song was played from beginning to end, complete enough to hear and see it again.</summary>
public sealed record Take
{
    public DateTime At { get; init; }
    /// <summary>The speed at the start.</summary>
    public double Speed { get; init; }
    public bool SpeedChanged { get; init; }
    public int MelodyTrack { get; init; }
    public bool TopNoteOnly { get; init; }
    public bool Easy { get; init; }
    public KeyRange Range { get; init; }
    public int Split { get; init; }
    public bool RightIsMine { get; init; }
    public bool LeftIsMine { get; init; }
    public double Length { get; init; }
    /// <summary>How far the picture was set behind the music.</summary>
    public int PictureDelayMs { get; init; }
    /// <summary>How long before the line the player really pressed, on average.</summary>
    [JsonIgnore] public double PressedBeforeLineMs => PictureDelayMs - AverageLate * 1000;

    public required ScoreCard Card { get; init; }
    public int BestStreak { get; init; }
    public double AverageLate { get; init; }
    public required IReadOnlyList<TakeNote> Notes { get; init; }
    public required IReadOnlyList<CurvePoint> Curve { get; init; }
    public required IReadOnlyList<TakeEvent> Events { get; init; }

    /// <summary>How much of the perfect score was reached, 0 to 1.</summary>
    [JsonIgnore] public double Part => Card.Perfect > 0 ? Math.Min(1, Card.Score / (double)Card.Perfect) : 0;

    /// <summary>Percentage hit, of the melody, the chords or (null) both; null if there were none.</summary>
    public int? HitPercent(bool? chords = null)
    {
        var notes = Notes.Where(n => chords is null || n.IsChord == chords).ToList();
        return notes.Count == 0 ? null : 100 * notes.Count(n => n.Hit) / notes.Count;
    }

    /// <summary>The song laid out exactly as it was then, also if another keyboard is connected now.</summary>
    public Arrangement Arrange(Song song) => new(song, MelodyTrack, Range, Split, TopNoteOnly, Easy);
}

/// <summary>Words that the player added to a song.</summary>
/// <param name="Starts">When the lines begin, as far as the player pointed that out.</param>
public sealed record WrittenWords(string Text, List<double> Starts);

/// <summary>Keeps the history of every song: one small file per take, in one folder per song.</summary>
public sealed class TakeStore(string folder, Action<string>? delete = null)
{
    private readonly Action<string> delete = delete ?? File.Delete;
    private readonly Dictionary<Take, string> files = new(ReferenceEqualityComparer.Instance);

    /// <summary>Newest first. Files that cannot be read are skipped, never removed.</summary>
    public List<Take> Load(Song song)
    {
        files.Clear();
        var takes = new List<Take>();
        var path = FolderOf(song);
        if (!Directory.Exists(path)) return takes;
        foreach (var file in Directory.EnumerateFiles(path, "*.json"))
        {
            try
            {
                if (JsonSerializer.Deserialize<Take>(File.ReadAllText(file)) is not { } take) continue;
                files[take] = file;
                takes.Add(take);
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        }
        return takes.OrderByDescending(t => t.At).ToList();
    }

    public void Save(Song song, Take take)
    {
        var path = FolderOf(song);
        Directory.CreateDirectory(path);
        var file = Path.Combine(path, $"{take.At:yyyyMMdd-HHmmss-fff}.json");
        File.WriteAllText(file, JsonSerializer.Serialize(take));
        files[take] = file;
    }

    private string LoopsOf(Song song) => Path.Combine(FolderOf(song), "loops.mastered"); // no .json: that would be a round

    public List<MasteredLoop> LoadLoops(Song song)
    {
        try { return File.Exists(LoopsOf(song)) ? JsonSerializer.Deserialize<List<MasteredLoop>>(File.ReadAllText(LoopsOf(song))) ?? [] : []; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return []; }
    }

    /// <returns>All mastered pieces of this song, each with its latest time.</returns>
    public List<MasteredLoop> SaveLoop(Song song, MasteredLoop loop)
    {
        var loops = LoadLoops(song).Where(l => Math.Abs(l.From - loop.From) > 0.05 || Math.Abs(l.To - loop.To) > 0.05).Append(loop).ToList();
        Directory.CreateDirectory(FolderOf(song));
        File.WriteAllText(LoopsOf(song), JsonSerializer.Serialize(loops));
        return loops;
    }

    private T? Read<T>(Song song, string name) where T : class
    {
        var file = Path.Combine(FolderOf(song), name);
        try { return File.Exists(file) ? JsonSerializer.Deserialize<T>(File.ReadAllText(file)) : null; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    private void Write<T>(Song song, string name, T value)
    {
        Directory.CreateDirectory(FolderOf(song));
        File.WriteAllText(Path.Combine(FolderOf(song), name), JsonSerializer.Serialize(value));
    }

    public WrittenWords? LoadWords(Song song) => Read<WrittenWords>(song, "words.lyrics");
    public void SaveWords(Song song, WrittenWords words) => Write(song, "words.lyrics", words);
    /// <summary>Newest first.</summary>
    public List<SungRound> LoadSung(Song song) => Read<List<SungRound>>(song, "sung.rounds") ?? [];
    /// <summary>Only of the latest round.</summary>
    public VoiceLine? LoadVoice(Song song) => Read<VoiceLine>(song, "latest.voice");
    public void SaveVoice(Song song, VoiceLine voice) => Write(song, "latest.voice", voice);
    public void SaveSung(Song song, List<SungRound> rounds) => Write(song, "sung.rounds", rounds);

    public void Remove(Take take)
    {
        if (!files.TryGetValue(take, out var file)) return;
        if (File.Exists(file)) delete(file);
        files.Remove(take);
    }

    /// <summary>The name is for people, the code keeps two different songs with the same title apart.</summary>
    private string FolderOf(Song song)
    {
        var text = new StringBuilder(song.Title);
        foreach (var track in song.Tracks)
            foreach (var note in track.Notes) text.Append(FormattableString.Invariant($"|{note.Start:0.000},{note.Length:0.000},{note.Pitch}"));
        var code = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())))[..8];
        var name = string.Concat(song.Title.Select(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' ? c : ' ')).Trim();
        return Path.Combine(folder, $"{(name.Length > 60 ? name[..60].Trim() : name)} {code}".Trim());
    }
}
