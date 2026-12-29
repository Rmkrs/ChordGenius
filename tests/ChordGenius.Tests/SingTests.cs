using System.Text;
using ChordGenius.Core.Practice;
using ChordGenius.Core.Sound;

namespace ChordGenius.Tests;

public class SingTests
{
    /// <summary>A voice made by the computer: a tone with overtones, a little vibrato and some breath.</summary>
    private static float[] Voice(IEnumerable<SongNote> notes, double length, int rate, double transpose = 0, double breath = 0.02)
    {
        var random = new Random(1);
        var sound = new float[(int)(length * rate)];
        for (var i = 0; i < sound.Length; i++) sound[i] = (float)((random.NextDouble() - 0.5) * breath * 0.1);
        foreach (var note in notes)
        {
            double phase = 0;
            for (var i = (int)(note.Start * rate); i < Math.Min(sound.Length, (int)(note.End * rate)); i++)
            {
                var t = i / (double)rate - note.Start;
                phase += 440 * Math.Pow(2, (note.Pitch + transpose - 69 + 0.2 * Math.Sin(t * 34)) / 12) / rate;
                var loud = 0.1 * Math.Min(1, Math.Min(t, note.Length - t) / 0.02);
                sound[i] += (float)(loud * (Math.Sin(phase * 2 * Math.PI) + 0.7 * Math.Sin(phase * 4 * Math.PI) + 0.4 * Math.Sin(phase * 6 * Math.PI) + (random.NextDouble() - 0.5) * breath));
            }
        }
        return sound;
    }

    [Theory]
    [InlineData(44100)]
    [InlineData(48000)]
    [InlineData(96000)]
    public void The_pitch_of_low_and_high_voices_is_heard(int rate)
    {
        for (var pitch = 40; pitch <= 81; pitch++)
        {
            var heard = new List<float>();
            var detector = new PitchDetector(rate, (p, _) => heard.Add(p));
            var sound = Voice([new SongNote(0, 0.5, pitch)], 0.5, rate);
            for (var i = 0; i < sound.Length; i += 128) detector.Add(sound.AsSpan(i, Math.Min(128, sound.Length - i)));
            Assert.InRange(heard.Count, 40, 50);
            Assert.True(heard.Count(p => Math.Abs(p - pitch) < 0.35) > heard.Count * 0.9, $"{pitch}: {string.Join(" ", heard.Select(p => p.ToString("0.0")))}");
        }
    }

    [Fact]
    public void Silence_and_breath_have_no_pitch()
    {
        var random = new Random(2);
        var heard = new List<float>();
        var detector = new PitchDetector(48000, (p, _) => heard.Add(p));
        detector.Add(new float[24000]);
        Assert.All(heard, p => Assert.Equal(0, p));
        heard.Clear();
        detector.Add(Enumerable.Range(0, 48000).Select(_ => (float)(random.NextDouble() - 0.5) * 0.2f).ToArray());
        Assert.True(heard.Count(p => p > 0) < heard.Count * 0.1);
    }

    private static SingJudge Sing(double transpose, double speed = 1)
    {
        const int rate = 48000, block = 480;
        var song = BuiltInSongs.All[0];
        var melody = song.SungLine(0);
        var judge = new SingJudge(melody, []);
        double position = -1;
        var detector = new PitchDetector(rate, (p, level) => judge.Hear(position, p > 0 ? p : null, level));
        // Sung at the speed of the song: twice as slow means notes that last twice as long
        var sound = Voice(melody.Select(n => n with { Start = (n.Start + 1) / speed, Length = n.Length / speed }), (song.Length + 2) / speed, rate, transpose);
        for (var i = 0; i + block <= sound.Length; i += block)
        {
            position = (i / (double)rate - detector.DelayMs / 1000) * speed - 1;
            detector.Add(sound.AsSpan(i, block));
        }
        return judge;
    }

    [Fact]
    public void Singing_in_tune_gets_nearly_everything_in_any_octave()
    {
        foreach (var transpose in new[] { 0.0, -12, 12 })
        {
            var judge = Sing(transpose);
            Assert.True(judge.WholeSong);
            Assert.InRange(judge.Points, 95_000, SingJudge.Best);
            Assert.Equal("Perfect!", judge.LastPhrase.Text);
        }
        Assert.InRange(Sing(0, speed: 0.7).Points, 95_000, SingJudge.Best);
    }

    [Fact]
    public void Singing_out_of_tune_does_not()
    {
        Assert.InRange(Sing(3).Points, 0, 35_000); // some notes of the melody lie three apart
        Assert.InRange(Sing(0.4).Points, 90_000, SingJudge.Best); // a bit flat or sharp is forgiven
        Assert.InRange(Sing(1.0).Points, 40_000, 80_000); // a semitone is half right
    }

    [Fact]
    public void Going_back_forgets_only_what_is_sung_again()
    {
        var judge = new SingJudge([new SongNote(0, 1, 60), new SongNote(1, 1, 62)], []);
        void Run(double from, double to, double pitch) { for (var at = from; at < to; at += 0.01) judge.Hear(at, pitch, 0.1); }
        Run(-0.5, 1, 60);
        Run(1, 2, 62);
        Assert.Equal(SingJudge.Best, judge.Points);
        judge.Hear(1, 62, 0.1);
        Assert.Equal(SingJudge.Best / 2, judge.Points);
        judge.Hear(-0.5, null, 0);
        Assert.Equal(0, judge.Points);
    }

    [Fact]
    public void The_band_from_the_loudspeakers_earns_nothing()
    {
        var judge = new SingJudge([new SongNote(0, 2, 60)], []) { Threshold = 0.025 };
        for (var at = -0.5; at < 1; at += 0.01) judge.Hear(at, 60, 0.015);
        Assert.Equal((0, false), (judge.Points, judge.WholeSong));
        for (var at = 1.0; at < 2; at += 0.01) judge.Hear(at, 60, 0.1);
        Assert.InRange(judge.Points, 60_000, 80_000);
    }

    [Fact]
    public void In_sing_mode_the_band_plays_and_the_melody_is_left_to_the_voice()
    {
        var song = new Song("t", [new SongTrack("Vocal", 0, 0, [new SongNote(1, 1, 60)]), new SongTrack("Piano", 1, 0, [new SongNote(1, 1, 48)])], [], [0, 4], [0, 1, 2, 3]);
        foreach (var help in new[] { 0.0, 0.5 })
        {
            var sounds = new List<Sound>();
            var s = new PracticeSession(new Arrangement(song, 0, KeyRange.Of("ROLI Piano"), 60), sounds.Add) { BackingOn = true, MelodyHelp = help };
            s.Configure(PracticeMode.Sing, true, true);
            s.SetPaused(false, 0);
            for (var now = 0; now < 5000; now += 5) s.Update(now);
            Assert.Contains(sounds, x => x is { On: true, Channel: 1, Pitch: 48 });
            Assert.Equal(help > 0 ? 45 : null, sounds.Where(x => x is { On: true, Channel: Sound.RightHand }).Select(x => (int?)x.Velocity).SingleOrDefault());
            Assert.Equal(0, s.Misses);
        }
    }

    private static byte[] Midi(int kind, params (int Tick, string Text)[] words)
    {
        var track = new List<byte>();
        void Add(int delta, params byte[] data)
        {
            if (delta > 127) track.Add((byte)(0x80 | (delta >> 7)));
            track.Add((byte)(delta & 0x7F));
            track.AddRange(data);
        }
        var at = 0;
        foreach (var (tick, text) in words)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            Add(tick - at, [0xFF, (byte)kind, (byte)bytes.Length, .. bytes]);
            Add(0, 0x90, 60, 90);
            Add(40, 0x80, 60, 0);
            at = tick + 40;
        }
        Add(0, 0xFF, 0x2F, 0);
        var length = track.Count;
        return [.. "MThd"u8, 0, 0, 0, 6, 0, 1, 0, 1, 0, 96, .. "MTrk"u8, (byte)(length >> 24), (byte)(length >> 16), (byte)(length >> 8), (byte)length, .. track];
    }

    [Fact]
    public void Words_in_midi_files_are_read_in_both_common_ways()
    {
        string[] karaoke = ["@TA song", "\\Fish ", "are ", "swim", "ming", "/in ", "the ", "sea ", "to", "day"];
        string[] lyric = ["Fish", "are", "swim-", "ming\r", "in", "the", "sea", "to-", "day"];
        foreach (var (kind, words) in new[] { (1, karaoke), (5, lyric) })
        {
            var song = MidiSong.Read(Midi(kind, words.Select((w, i) => (i * 96, w)).ToArray()), "t");
            Assert.Equal(["Fish are swimming", "in the sea today"], song.Lyrics.Select(l => l.Text));
        }
        // A remark or two is not a song text
        Assert.Empty(MidiSong.Read(Midi(1, (0, "made by me"), (96, "in 1992")), "t").Lyrics);
    }

    [Fact]
    public void Words_in_sheet_music_follow_the_notes_and_the_second_verse_the_repeat()
    {
        static string Note(string step, string words) => $"<note><pitch><step>{step}</step><octave>4</octave></pitch><duration>1</duration>{words}</note>";
        static string Word(int verse, string text, string part = "single") => $"<lyric number='{verse}'><syllabic>{part}</syllabic><text>{text}</text></lyric>";
        var xml = "<score-partwise><part-list><score-part id='P1'><part-name>Voice</part-name></score-part></part-list><part id='P1'><measure><attributes><divisions>1</divisions></attributes>"
            + Note("C", Word(1, "Fun", "begin") + Word(2, "Hap", "begin")) + Note("D", Word(1, "ny", "end") + Word(2, "py", "end")) + Note("E", Word(1, "fish") + Word(2, "birds")) + Note("F", "")
            + "<barline><repeat direction='backward'/></barline></measure></part></score-partwise>";
        var song = MusicXmlSong.Read(Encoding.UTF8.GetBytes(xml), "t");
        Assert.Equal("Funny fish Happy birds", string.Join(" ", song.Lyrics.Select(l => l.Text)));
        var fish = song.Lyrics[0].Syllables[2];
        Assert.Equal((1.0, 2.0), (fish.Start, fish.End)); // the note without words belongs to it
    }

    [Theory]
    [InlineData("water", 2)]
    [InlineData("time", 1)]
    [InlineData("little", 2)]
    [InlineData("played", 1)]
    [InlineData("wanted", 2)]
    [InlineData("yesterday", 3)]
    [InlineData("hmm", 1)]
    public void English_words_are_split_into_syllables(string word, int count)
    {
        var pieces = LyricFitter.Split(word, dutch: false);
        Assert.Equal(count, pieces.Count);
        Assert.Equal(word, string.Concat(pieces));
    }

    [Fact]
    public void Pasted_words_find_their_notes_by_the_pauses_between_the_lines()
    {
        // Three phrases of 7, 6 and 8 notes, with a solo of 5 notes after the first
        var notes = new List<SongNote>();
        double at = 2;
        void Phrase(int count) { for (var i = 0; i < count; i++) { notes.Add(new SongNote(at, 0.38, 60 + i)); at += 0.4; } at += 1.2; }
        Phrase(7);
        Phrase(5);
        Phrase(6);
        Phrase(8);
        const string words = "[Verse 1]\nSeven little ducks are here\n\nSix of them can swim now\n(Eight more ducks are coming, my dear)";
        var lines = LyricFitter.Fit(words, notes);
        Assert.Equal(3, lines.Count);
        Assert.Equal([notes[0].Start, notes[12].Start, notes[18].Start], lines.Select(l => l.Start));
        Assert.Equal(notes[2].Start, lines[0].Syllables[2].Start);
        Assert.Equal("Six of them can swim now", lines[1].Text);

        // The player says that the second line begins at the solo after all
        var pointed = LyricFitter.Fit(words, notes, [notes[0].Start + 0.1, notes[7].Start - 0.12, notes[18].Start]);
        Assert.Equal([notes[0].Start, notes[7].Start, notes[18].Start], pointed.Select(l => l.Start));
        Assert.True(pointed[1].End <= notes[11].End + 0.001);
    }

    [Fact]
    public void Too_many_or_too_few_words_never_break_anything()
    {
        var song = BuiltInSongs.All[0];
        var melody = song.SungLine(0);
        foreach (var words in new[] { "", "one", string.Join("\n", Enumerable.Repeat("so many words for such a little song", 60)) })
        {
            var lines = LyricFitter.Fit(words, melody);
            Assert.All(lines.SelectMany(l => l.Syllables), s => Assert.True(s.End > s.Start));
            Assert.Equal(lines.Select(l => l.Start).Order(), lines.Select(l => l.Start));
            _ = LyricFitter.Fit(words, melody, [3, 2, 1, 500]);
        }
        Assert.Empty(LyricFitter.Fit("no notes", []));
    }

    [Fact]
    public void The_words_tell_which_track_is_the_voice()
    {
        var voice = Enumerable.Range(0, 20).Select(i => new SongNote(i * 0.7, 0.5, 40 + i % 3)).ToList();
        var guitar = Enumerable.Range(0, 60).Select(i => new SongNote(i * 0.25 + 0.1, 0.25, 70)).ToList();
        var song = new Song("", [new SongTrack("lead git", 1, 25, guitar), new SongTrack("x", 0, 0, voice)], [], [0], [0]);
        Assert.Equal(0, song.GuessMelody());
        var words = voice.Select(n => new Syllable(n.Start + 0.02, n.End, "la", true)).ToList();
        Assert.Equal(1, (song with { Lyrics = [new LyricLine(words)] }).GuessMelody());
        // Words that belong to none of the tracks say nothing
        Assert.Equal(0, (song with { Lyrics = [new LyricLine(words.Select(w => w with { Start = w.Start + 0.35 }).ToList())] }).GuessMelody());
    }

    [Fact]
    public void A_note_that_goes_well_looks_good_from_the_start_and_only_mistakes_change_that()
    {
        var judge = new SingJudge([new SongNote(0, 2, 60), new SongNote(2, 2, 60)], []);
        double Lowest(double from, double to, double pitch, int note)
        {
            var lowest = 1.0;
            for (var at = from; at < to; at += 0.01)
            {
                judge.Hear(at, pitch, 0.1);
                lowest = Math.Min(lowest, judge.Outlook(judge.Notes[note]));
            }
            return lowest;
        }
        Assert.Equal(1, Lowest(-0.5, 2, 60, 0));
        // Good for a while, then wrong for the rest: it ends as what it was worth
        Assert.Equal(1, Lowest(2, 2.5, 60, 1));
        Assert.InRange(Lowest(2.5, 3, 64, 1), 0.99, 1);
        Assert.InRange(Lowest(3, 4.3, 64, 1), 0.3, 0.4);
        Assert.Equal(judge.Notes[1].Part, judge.Outlook(judge.Notes[1]), 6);
    }

    [Fact]
    public void Notes_without_a_word_cost_nothing()
    {
        SongNote[] melody = [new(0, 1, 60), new(1, 1, 64), new(2, 1, 62), new(5, 2, 70)];
        var words = new LyricLine([new Syllable(0, 1, "Omsk", true), new Syllable(2.03, 3, "nog", true)]);
        SingJudge Sing(IReadOnlyList<LyricLine> lines)
        {
            var judge = new SingJudge(melody, lines);
            for (var at = -0.5; at < 7.5; at += 0.01) judge.Hear(at, at is >= 0 and < 1 ? 60 : at is >= 2 and < 3 ? 62 : null, 0.1);
            return judge;
        }
        var judge = Sing([words]);
        Assert.Equal([true, false, true, false], judge.Notes.Select(n => n.Counts));
        Assert.Equal((SingJudge.Best, 100.0, "Perfect!"), (judge.Points, judge.Percent, judge.LastPhrase.Text));
        // Without any words, or with words that belong to something else, everything counts
        Assert.InRange(Sing([]).Points, 39_000, 41_000);
        Assert.InRange(Sing([new LyricLine([new Syllable(3.5, 4, "la", true), new Syllable(4, 4.4, "la", true), new Syllable(8, 9, "la", true)])]).Points, 39_000, 41_000);
    }

    [Fact]
    public void A_sung_round_is_kept_with_how_every_line_went()
    {
        SongNote[] melody = [new(0, 1, 60), new(1, 1, 62), new(3, 2, 64)];
        LyricLine[] words = [new([new Syllable(0, 1, "one", true), new Syllable(1, 2, "two", true)]), new([new Syllable(3, 5, "three", true)])];
        var judge = new SingJudge(melody, words);
        for (var at = -0.5; at < 5.5; at += 0.01) judge.Hear(at, at is >= 0 and < 1 ? 60 : at >= 3 ? 64 : null, 0.1);
        var folder = Path.Combine(Path.GetTempPath(), "ChordGenius-test-" + Guid.NewGuid());
        try
        {
            var song = new Song("t", [new SongTrack("v", 0, 0, melody)], [], [0], [0]);
            new TakeStore(folder).SaveSung(song, [new SungRound(new DateTime(2026, 12, 29), judge.Points, judge.Percent, 1, judge.Marks()), new SungRound(new DateTime(2026, 12, 28), 5, 1, 1)]);
            var rounds = new TakeStore(folder).LoadSung(song);
            Assert.Equal([1.0, 0, 1], rounds[0].Notes!.Select(n => n.Part));
            Assert.Equal([(words[0], 0.5), (words[1], 1.0)], rounds[0].Lines(words));
            // Rounds from before the notes were kept
            Assert.Null(rounds[1].Notes);
            Assert.Empty(rounds[1].Lines(words));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void In_quick_songs_a_voice_may_be_a_moment_behind_but_never_off_key()
    {
        const double quick = 0.15;
        var melody = Enumerable.Range(0, 80).Select(i => new SongNote(i * quick, quick, i % 2 == 0 ? 60 : 58)).ToList();
        double Sing(double late, Func<SongNote, double> pitch, double consonant = 0)
        {
            var judge = new SingJudge(melody, []);
            for (var at = -0.5; at < melody[^1].End + 0.3; at += 0.01)
            {
                var note = melody.LastOrDefault(n => n.Start + late <= at && n.End + late > at);
                judge.Hear(at, note is null || at < note.Start + late + consonant ? null : pitch(note), 0.1);
            }
            return judge.Percent;
        }
        Assert.InRange(Sing(0, n => n.Pitch), 99, 100);
        Assert.InRange(Sing(0.08, n => n.Pitch), 97, 100);
        Assert.InRange(Sing(0.04, n => n.Pitch - 12, consonant: 0.04), 97, 100);
        Assert.InRange(Sing(-0.03, n => n.Pitch), 97, 100);
        // Too late is too late, and the wrong tune is no better than it was
        Assert.InRange(Sing(0.4, n => n.Pitch + 4), 0, 5);
        Assert.InRange(Sing(0.05, n => n.Pitch + 5), 0, 5);
        Assert.InRange(Sing(0.05, n => n.Pitch + 1.6), 0, 60);
        Assert.InRange(Sing(0, _ => 60), 45, 55);
    }

    [Fact]
    public void A_right_note_that_is_too_soft_says_so()
    {
        SongNote[] melody = [new(0, 0.3, 43), new(0.5, 0.3, 43), new(1, 0.3, 43), new(1.5, 0.3, 43)];
        var judge = new SingJudge(melody, []) { Threshold = 0.063 };
        // Loud enough, too soft, too soft and off key, silent
        for (var at = -0.5; at < 2.2; at += 0.01) judge.Hear(at, at < 0 ? null : at < 0.3 ? 43 : at is >= 0.5 and < 0.8 ? 42.8 : at is >= 1 and < 1.3 ? 47 : null, at < 0.4 ? 0.1 : 0.04);
        Assert.Equal([false, true, false, false], judge.Marks().Select(n => n.TooSoft));
        Assert.Equal([1.0, 0, 0, 0], judge.Marks().Select(n => n.Part));
    }

    [Fact]
    public void The_measured_line_of_the_latest_round_is_kept()
    {
        var judge = new SingJudge([new SongNote(0, 1, 60)], []) { Threshold = 0.05 };
        for (var i = -20; i < 100; i++) judge.Hear(i / 100.0, i < 0 ? null : 60.25, i < 0 ? 0.01 : 0.1);
        Assert.Equal(judge.Line.At.Count, judge.Line.Pitch.Count);
        Assert.Equal(judge.Line.At.Count, judge.Line.Level.Count);
        Assert.InRange(judge.Line.At.Count, 118, 120);
        Assert.Equal((0, -40), (judge.Line.Pitch[0], judge.Line.Level[0])); // also what did not count
        Assert.Equal((990, 6025, -20), (judge.Line.At[^1], judge.Line.Pitch[^1], judge.Line.Level[^1]));
        judge.Hear(-0.5, null, 0); // from the beginning again
        Assert.Empty(judge.Line.At);
    }

    [Fact]
    public void Two_rounds_are_compared_line_by_line_and_bar_by_bar()
    {
        LyricLine[] words = [new([new Syllable(0, 1, "one", true), new Syllable(1, 2, "two", true)]), new([new Syllable(3, 5, "three", true)])];
        SungRound Round(params double[] parts) => new(DateTime.Now, 1, 1, 1, [new(0, 1, 60, parts[0]), new(1, 1, 62, parts[1]), new(3, 2, 64, parts[2])]);
        var lines = Comparison.Lines(Round(0, 0.5, 1), Round(1, 0.5, 0.25), words);
        Assert.Equal([("one two", 0.25, 0.75), ("three", 1.0, 0.25)], lines.Select(l => (l.Name, l.Then, l.Now)));
        Assert.Empty(Comparison.Lines(new SungRound(DateTime.Now, 1, 1, 1), Round(1, 1, 1), words));

        Take Played(params (double At, bool Hit)[] notes) => new() { Card = new ScoreCard(1, 1, 0, 0, 0, 0), Length = 6, Curve = [], Events = [], Notes = notes.Select(n => new TakeNote(n.At, 0.5, 60, false, "C", n.Hit, 0, 1, n.At)).ToList() };
        var bars = Comparison.Bars(Played((0, false), (1, true), (2, true)), Played((0, true), (1, true), (2, false), (4, true)), [0, 2, 4]);
        // The last bar is only in one of them
        Assert.Equal([("bar 1", 0.5, 1.0), ("bar 2", 1.0, 0.0)], bars.Select(b => (b.Name, b.Then, b.Now)));
    }
}
