using System.IO.Compression;
using System.Text;
using ChordGenius.Core;
using ChordGenius.Core.Practice;

namespace ChordGenius.Tests;

public class SongTests
{
    private static readonly KeyRange Roli = KeyRange.Of("ROLI Piano");

    [Fact]
    public void Built_in_songs_fit_a_49_key_keyboard_and_end_together()
    {
        foreach (var song in BuiltInSongs.All)
        {
            var arranged = new Arrangement(song, 0, Roli, 60);
            Assert.Equal(0, arranged.OctaveShift);
            Assert.All(arranged.Targets, t => Assert.All(t.Keys, k => Assert.True(t.IsChord ? k < arranged.Split && k >= 36 : k >= arranged.Split && k <= 84)));
            Assert.Equal(song.Tracks[0].Notes[^1].End, song.Chords[^1].Start + song.Chords[^1].Length, 3);
        }
        Assert.Equal([76, 75, 76, 75, 76, 71, 74, 72, 69], BuiltInSongs.All[1].Tracks[0].Notes.Take(9).Select(n => n.Pitch));
    }

    [Fact]
    public void Chord_blocks_show_exactly_the_keys_that_make_the_chord()
    {
        foreach (var root in Enumerable.Range(0, 12))
            foreach (var quality in Enum.GetValues<ChordQuality>())
            {
                var chord = new Chord(root, quality);
                var song = new Song("", [new SongTrack("m", 0, 0, [new SongNote(0, 1, 72)])], [new ChordMark(0, 1, chord, chord.Name)], [0], [0]);
                var keys = new Arrangement(song, 0, Roli, 60).Targets.Single(t => t.IsChord).Keys;
                Assert.Equal(chord, Chord.FromKeys(keys.Max(), keys.Contains));
            }
    }

    [Fact]
    public void Split_moves_down_for_a_low_melody_so_it_does_not_fall_into_the_chords()
    {
        var song = TextSong.Read("title: low\nunit: 1/4\nmelody: E4 D4 C4 B3 A3 G3\nchords: C:6");
        var arranged = new Arrangement(song, 0, Roli, 60);
        Assert.Equal(55, arranged.Split);
        Assert.Equal([64, 62, 60, 59, 57, 55], arranged.Targets.Where(t => !t.IsChord).Select(t => t.Keys[0]));
    }

    [Fact]
    public void A_split_point_outside_the_keyboard_is_replaced_by_the_middle()
    {
        var arranged = new Arrangement(BuiltInSongs.All[0], 0, Roli, 14);
        Assert.Equal(60, arranged.Split);
    }

    [Fact]
    public void Melody_moves_whole_octaves_when_it_is_off_the_keyboard()
    {
        var song = TextSong.Read("title: high\nunit: 1/4\nmelody: C7 D7 E7\nchords: C:3");
        var arranged = new Arrangement(song, 0, Roli, 60);
        Assert.Equal(-2, arranged.OctaveShift);
        Assert.Equal([72, 74, 76], arranged.Targets.Where(t => !t.IsChord).Select(t => t.Keys[0]));
    }

    [Fact]
    public void Midi_file_with_tempo_change_running_status_and_drums()
    {
        List<byte> Track(params byte[][] events)
        {
            var body = events.SelectMany(e => e).Concat(new byte[] { 0, 0xFF, 0x2F, 0 }).ToArray();
            return [.. "MTrk"u8, 0, 0, 0, (byte)body.Length, .. body];
        }
        byte[] file =
        [
            .. "MThd"u8, 0, 0, 0, 6, 0, 1, 0, 3, 0, 96,
            .. Track([0, 0xFF, 0x51, 3, 0x07, 0xA1, 0x20], [0, 0xFF, 0x58, 4, 3, 2, 24, 8], [96, 0xFF, 0x51, 3, 0x0F, 0x42, 0x40]), // 120, then 60 bpm after one beat
            .. Track([0, 0xFF, 0x03, 6, .. "Melody"u8], [0, 0x90, 60, 100], [96, 60, 0], [0, 62, 90], [96, 62, 0]), // running status, velocity 0 = off
            .. Track([0, 0x99, 36, 100], [96, 0x89, 36, 0], [0, 0xC1, 32], [0, 0x91, 36, 80], [96, 0x81, 36, 0]),
        ];
        var song = MidiSong.Read(file, "test");
        Assert.Equal(["Melody", "Track 2", "Track 3"], song.Tracks.Select(t => t.Name));
        Assert.Equal([new SongNote(0, 0.5, 60, 100), new SongNote(0.5, 1, 62, 90)], song.Tracks[0].Notes);
        Assert.True(song.Tracks[1].IsDrums);
        Assert.Equal(32, song.Tracks[2].Program);
        Assert.Equal(0, song.GuessMelody());
        Assert.Equal([0, 0.5], song.Beats);
        Assert.Throws<InvalidDataException>(() => MidiSong.Read([1, 2, 3, 4, 5], "x"));
        Assert.Throws<InvalidDataException>(() => MidiSong.Read(file[..60], "x"));
    }

    private const string Score = """
        <?xml version="1.0"?><!DOCTYPE score-partwise PUBLIC "-//Recordare//DTD MusicXML 4.0 Partwise//EN" "http://www.musicxml.org/dtds/partwise.dtd">
        <score-partwise><work><work-title>Test</work-title></work><part-list><score-part id="P1"><part-name>Piano</part-name></score-part></part-list><part id="P1">
        <measure number="1"><attributes><divisions>2</divisions><time><beats>2</beats><beat-type>4</beat-type></time></attributes><barline location="left"><repeat direction="forward"/></barline>
          <direction><sound tempo="60"/></direction>
          <harmony><root><root-step>A</root-step></root><kind>minor-seventh</kind></harmony>
          <note><pitch><step>C</step><octave>5</octave></pitch><duration>2</duration><staff>1</staff></note>
          <note><chord/><pitch><step>E</step><octave>5</octave></pitch><duration>2</duration><staff>1</staff></note>
          <note><pitch><step>B</step><alter>-1</alter><octave>4</octave></pitch><duration>2</duration><tie type="start"/><staff>1</staff></note>
          <backup><duration>4</duration></backup><note><pitch><step>A</step><octave>2</octave></pitch><duration>4</duration><staff>2</staff></note></measure>
        <measure number="2"><barline location="left"><ending number="1" type="start"/></barline>
          <harmony><root><root-step>C</root-step></root><kind>major-seventh</kind><bass><bass-step>G</bass-step></bass></harmony>
          <note><pitch><step>B</step><alter>-1</alter><octave>4</octave></pitch><duration>4</duration><tie type="stop"/><staff>1</staff></note>
          <barline location="right"><ending number="1" type="stop"/><repeat direction="backward"/></barline></measure>
        <measure number="3"><barline location="left"><ending number="2" type="start"/></barline>
          <harmony><root><root-step>F</root-step></root><kind>dominant</kind></harmony>
          <note><rest/><duration>2</duration><staff>1</staff></note><note><pitch><step>G</step><octave>4</octave></pitch><duration>2</duration><staff>1</staff></note>
          <barline location="right"><ending number="2" type="stop"/></barline></measure>
        </part></score-partwise>
        """;

    [Fact]
    public void MusicXml_with_repeat_endings_ties_and_chord_names()
    {
        var song = MusicXmlSong.Read(Encoding.UTF8.GetBytes(Score), "file name");
        Assert.Equal("Test", song.Title);
        Assert.Equal(["Piano (right hand)", "Piano (left hand)"], song.Tracks.Select(t => t.Name));
        // measures 1 2 1 3, two seconds each
        Assert.Equal([0, 2, 4, 6], song.Bars);
        Assert.Equal([(0.0, 72, 1.0), (0, 76, 1), (1, 70, 3), (4, 72, 1), (4, 76, 1), (5, 70, 1), (7, 67, 1)], song.Tracks[0].Notes.Select(n => (n.Start, n.Pitch, n.Length)));
        Assert.Equal([("Am7", "Am7", 0.0), ("Cmaj7/G", "C", 2), ("Am7", "Am7", 4), ("F7", "F7", 6)], song.Chords.Select(c => (c.Label, c.Chord.Name, c.Start)));
        Assert.Equal(0, song.GuessMelody());

        using var zipped = new MemoryStream();
        using (var zip = new ZipArchive(zipped, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var info = new StreamWriter(zip.CreateEntry("META-INF/container.xml").Open())) info.Write("<container/>");
            using var writer = new StreamWriter(zip.CreateEntry("score.xml").Open());
            writer.Write(Score);
        }
        Assert.Equal(4, MusicXmlSong.Read(zipped.ToArray(), "x").Chords.Count);
        Assert.Throws<InvalidDataException>(() => MusicXmlSong.Read("not xml"u8.ToArray(), "x"));
    }

    [Fact]
    public void Chords_are_worked_out_when_the_file_does_not_name_them()
    {
        // Four bars of block chords with a bass, one beat = 0.5 s, and a melody with passing notes
        (int Bass, int[] Notes)[] bars = [(48, [60, 64, 67]), (45, [57, 60, 64]), (41, [57, 60, 65]), (43, [59, 62, 65, 67])];
        var backing = bars.SelectMany((b, i) => b.Notes.Prepend(b.Bass).Select(n => new SongNote(i * 2, 2, n))).ToList();
        var melody = new[] { 76, 74, 72, 74, 76, 77, 76, 72, 69, 72, 74, 72, 71, 74, 77, 74 }.Select((p, i) => new SongNote(i * 0.5, 0.5, p)).ToList();
        var beats = Enumerable.Range(0, 16).Select(i => i * 0.5).ToList();
        var song = new Song("", [new SongTrack("Melody", 0, 0, melody), new SongTrack("Piano", 1, 0, backing)], [], [0, 2, 4, 6], beats);
        Assert.Equal(["C", "Am", "F", "G7"], ChordFinder.Find(song, 0).Select(c => c.Label));
        Assert.Equal([0.0, 2, 4, 6], ChordFinder.Find(song, 0).Select(c => c.Start));
    }
}

public class PracticeSessionTests
{
    private readonly List<Sound> sounds = [];
    private double now;

    private PracticeSession Open(PracticeMode mode, string melody = "C4 D4 E4 F4", string chords = "C:2 G7:2")
    {
        var song = TextSong.Read($"title: t\ntempo: 60\nunit: 1/4\nmelody: {melody}\nchords: {chords}");
        var session = new PracticeSession(new Arrangement(song, 0, KeyRange.Of("ROLI Piano"), 60), sounds.Add);
        session.Configure(mode, true, true);
        session.Restart();
        session.SetPaused(false, now);
        return session;
    }

    private void RunTo(PracticeSession session, double position)
    {
        for (var guard = 0; session.Position < position - 1e-6 && guard < 100_000; guard++) session.Update(now += 1);
    }
    private void Wait(PracticeSession session, double ms) { for (var i = 0; i < ms; i++) session.Update(now += 1); }
    private static readonly Chord C = new(0, ChordQuality.Major), G7 = new(7, ChordQuality.Seventh);

    [Fact]
    public void Learning_freezes_until_both_hands_are_right_and_then_goes_on()
    {
        var s = Open(PracticeMode.Learn);
        RunTo(s, 0.1);
        Wait(s, 3000);
        Assert.True(s.Frozen);
        Assert.Equal(PracticeSession.FreezeAfter, s.Position, 3);
        Assert.Equal(["C", "C"], s.WaitingFor().Select(t => t.Label));
        s.Key(62, true, false, now); // wrong key: nothing moves
        Wait(s, 100);
        Assert.True(s.Frozen);
        Assert.Equal(62, s.Wrong.Key);
        s.Key(60, true, false, now);
        Wait(s, 100);
        Assert.True(s.Frozen); // still needs the chord
        s.ChordPlayed(C, now);
        Wait(s, 100);
        Assert.False(s.Frozen);
        Assert.True(s.Position > 0.2);
        Assert.Equal(0, s.Misses);
    }

    [Fact]
    public void Learning_accepts_a_note_that_is_a_little_early_but_not_much_too_early()
    {
        var s = Open(PracticeMode.Learn);
        RunTo(s, -0.5);
        s.Key(60, true, false, now);
        Assert.Equal(0, s.Hits);
        RunTo(s, -0.2);
        s.Key(60, true, false, now);
        s.ChordPlayed(C, now);
        Assert.Equal(2, s.Hits);
        RunTo(s, 0.6); // no freeze at the first note
        Assert.False(s.Frozen);
    }

    [Fact]
    public void A_chord_that_is_already_held_counts_when_its_moment_comes()
    {
        var s = Open(PracticeMode.Learn);
        RunTo(s, -1);
        s.ChordPlayed(C, now);
        RunTo(s, -0.1);
        s.Key(60, true, false, now);
        RunTo(s, 0.5);
        Assert.Equal(2, s.Hits);
    }

    [Fact]
    public void Playing_keeps_going_and_a_miss_costs_the_points()
    {
        var s = Open(PracticeMode.Play);
        RunTo(s, 0);
        s.Key(60, true, false, now);
        s.ChordPlayed(C, now);
        s.Key(60, false, false, now); // tapped, not held: no bonus
        s.ChordPlayed(null, now);
        Assert.Equal((200, 2), (s.Points, s.Streak));
        RunTo(s, 1.1);
        s.Key(62, true, false, now); // a bit late: fewer points
        s.Key(62, false, false, now);
        Assert.Equal(260, s.Points);
        RunTo(s, 2.3); // E4 and G7 missed
        Assert.False(s.Frozen);
        Assert.Equal((0, 0, 2, 260, 3), (s.Points, s.Streak, s.Misses, s.BestPoints, s.BestStreak));
        RunTo(s, 3);
        s.Key(65, true, false, now);
        s.Key(65, false, false, now);
        Assert.Equal(100, s.Points);
        Wait(s, 4000);
        Assert.True(s.Finished);
        Assert.Equal((4, 2), (s.Hits, s.Misses));
    }

    [Fact]
    public void Holding_a_long_note_earns_a_bonus_and_letting_go_early_costs_nothing()
    {
        var s = Open(PracticeMode.Play, "C4:4 D4:4", "-:8");
        s.Configure(PracticeMode.Play, rightIsMine: true, leftIsMine: false);
        s.Restart();
        RunTo(s, 0);
        s.Key(60, true, false, now);
        Assert.Equal(100, s.Points);
        RunTo(s, 2);
        Assert.True(s.IsHolding(s.Arrangement.Targets[0]));
        Assert.InRange(s.HoldBonus, 199, 200);
        s.Key(60, false, false, now);
        RunTo(s, 4);
        Assert.InRange(s.Points, 299, 300);
        Assert.Equal((0, 1), (s.Misses, s.Streak));
        s.Key(62, true, false, now);
        RunTo(s, 8.5); // held longer than the note: no more than the note is worth
        Assert.InRange(s.HoldBonus, 598, 600);
        Assert.False(s.IsHolding(s.Arrangement.Targets[1]));
    }

    [Fact]
    public void Chords_are_held_too_until_another_chord_is_played()
    {
        var s = Open(PracticeMode.Play, "C4:0.25", "C:4");
        RunTo(s, 0);
        s.ChordPlayed(C, now);
        RunTo(s, 1);
        Assert.InRange(s.HoldBonus, 99, 100);
        s.ChordPlayed(G7, now);
        var before = s.HoldBonus;
        RunTo(s, 2);
        Assert.Equal(before, s.HoldBonus);
    }

    [Fact]
    public void Timing_slack_is_real_time_also_at_half_speed()
    {
        var s = Open(PracticeMode.Play);
        s.Speed = 0.5;
        s.Restart();
        RunTo(s, 0);
        s.Key(60, true, false, now);
        s.ChordPlayed(C, now);
        RunTo(s, 1);
        Wait(s, 150);
        s.Key(62, true, false, now);
        Assert.Equal((3, 0), (s.Hits, s.Misses));
        RunTo(s, 2);
        Wait(s, 300);
        Assert.Equal(2, s.Misses);
    }

    [Fact]
    public void Playing_forgives_being_a_quarter_of_a_second_off()
    {
        var s = Open(PracticeMode.Play, "C4:1 D4:1", "-:2");
        s.Configure(PracticeMode.Play, rightIsMine: true, leftIsMine: false);
        RunTo(s, -0.28);
        s.Key(60, true, false, now);
        RunTo(s, 1.22);
        s.Key(62, true, false, now);
        Assert.Equal((2, 0), (s.Hits, s.Misses));
    }

    [Fact]
    public void After_skipping_one_of_two_equal_notes_the_next_press_counts_for_the_second()
    {
        var s = Open(PracticeMode.Play, "C4:0.4 C4:0.4 D4:1", "-:2");
        s.Configure(PracticeMode.Play, rightIsMine: true, leftIsMine: false);
        var melody = s.Arrangement.Targets.Where(t => !t.IsChord).ToList();
        RunTo(s, 0.15); // nearer to the first: late
        s.Key(60, true, false, now);
        Assert.Equal(TargetState.Hit, melody[0].State);
        s.Restart();
        RunTo(s, 0.24); // the first was skipped, this is the second, early
        s.Key(60, true, false, now);
        Assert.Equal((TargetState.Waiting, TargetState.Hit), (melody[0].State, melody[1].State));
        RunTo(s, 0.4);
        Assert.Equal((1, 1), (s.Hits, s.Misses));
    }

    [Fact]
    public void Listening_and_the_hand_you_leave_to_the_computer_make_sound_and_always_stop()
    {
        var s = Open(PracticeMode.Listen);
        Wait(s, 9000);
        Assert.True(s.Finished);
        Assert.Contains(sounds, x => x is { On: true, Pitch: 64 });
        Assert.Contains(sounds, x => x is { On: true, Pitch: 43 }); // bass of G7
        Assert.Equal(sounds.Count(x => x.On), sounds.Count(x => !x.On));

        sounds.Clear();
        s = Open(PracticeMode.Learn);
        s.Configure(PracticeMode.Learn, rightIsMine: true, leftIsMine: false);
        s.Restart();
        s.SetPaused(false, now);
        RunTo(s, 0.1);
        Wait(s, 1000); // frozen on the melody
        Assert.True(s.Frozen);
        Assert.Equal(sounds.Count(x => x.On), sounds.Count(x => !x.On)); // silent while waiting
        Assert.NotEmpty(sounds);
    }

    [Fact]
    public void Lights_show_only_the_next_key_of_each_hand_and_blink_between_repeats()
    {
        var s = Open(PracticeMode.Learn, "C4:0.25 D4:0.25 D4:0.25 E4:0.25", "C:1");
        RunTo(s, 0.001);
        Assert.Equal([48, 60], s.Lights().Order());
        s.Key(60, true, false, now);
        s.ChordPlayed(C, now);
        Assert.Equal([62], s.Lights());
        RunTo(s, 0.25);
        s.Key(62, true, false, now);
        Assert.Empty(s.Lights());
        Wait(s, 90);
        Assert.Equal([62], s.Lights());
    }

    [Fact]
    public void Chords_can_be_fingered_step_by_step()
    {
        var s = Open(PracticeMode.Learn);
        s.Seek(2 - 0.01);
        RunTo(s, 2.1);
        s.Key(64, true, false, now);
        s.ChordPlayed(new Chord(7, ChordQuality.Major), now); // G first, then the extra finger
        Assert.Equal(1, s.Hits);
        s.ChordPlayed(G7, now + 60);
        Assert.Equal(2, s.Hits);
    }

    [Fact]
    public void A_late_message_does_not_turn_back_or_double_the_time()
    {
        var s = Open(PracticeMode.Play);
        RunTo(s, 0);
        var before = s.Position;
        s.Key(60, true, false, now - 5);
        s.Update(now += 1);
        Assert.Equal(before + 0.001, s.Position, 6);
    }

    // Plays everything perfectly, except that every note is "late" by some ms and some are skipped or let go halfway
    private void PlayAll(PracticeSession s, Func<Target, double>? late = null, Func<Target, bool>? skip = null, Func<Target, bool>? half = null)
    {
        var todo = new List<(double At, Action Do)>();
        foreach (var t in s.Arrangement.Targets.Where(t => skip?.Invoke(t) != true))
        {
            var start = t.Start + (late?.Invoke(t) ?? 0) / 1000 * s.Speed;
            var end = half?.Invoke(t) == true ? t.Start + t.Length / 2 : t.End - 0.03;
            if (t.IsChord)
            {
                todo.Add((start, () => s.ChordPlayed(t.Chord, now)));
                todo.Add((end, () => s.ChordPlayed(null, now)));
                continue;
            }
            todo.Add((start, () => { s.Sounded(0x90 | (t.Keys[0] << 8) | (77 << 16), now); s.Key(t.Keys[0], true, false, now); }));
            todo.Add((end, () => { s.Sounded(0x80 | (t.Keys[0] << 8), now); s.Key(t.Keys[0], false, false, now); }));
        }
        foreach (var (at, act) in todo.OrderBy(x => x.At)) { RunTo(s, at); act(); }
        for (var i = 0; i < 20_000 && !s.Finished; i++) s.Update(now += 1);
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(0.5)]
    [InlineData(1.25)]
    public void A_perfect_round_gets_the_perfect_score_and_slower_is_worth_less(double speed)
    {
        Take? take = null;
        var s = Open(PracticeMode.Play, "C4 D4 E4 F4 G4 A4 G4 F4 E4 D4 C4 C4", "C:4 G7:4 C:4");
        s.SetPaused(true, now);
        s.Speed = speed;
        s.TakeFinished += t => take = t;
        s.SetPaused(false, now);
        PlayAll(s);
        Assert.NotNull(take);
        Assert.Equal((0, 15), (s.Misses, s.Hits));
        Assert.Equal(take.Card.Perfect, take.Card.Score);
        Assert.Equal((0, 0, 0, 0), (take.Card.Timing, take.Card.Holding, take.Card.Missed, take.Card.Streaks));
        // 12 notes of 1 s and 3 chords of 4 s; everything from the tenth on counts double
        Assert.InRange(take.Card.Score, 5400 * speed - 2, 5400 * speed + 2);
        Assert.Equal(speed, take.Speed);
    }

    private Take Sloppy(out Song song)
    {
        Take? take = null;
        var s = Open(PracticeMode.Play, "C4 D4 E4 F4 G4 A4 G4 F4 E4 D4 C4 C4 D4 E4 F4 G4", "C:4 G7:4 C:4 G7:4");
        s.TakeFinished += t => take = t;
        PlayAll(s, late: t => t.Start == 0 ? -50 : t.Start % 3 == 0 ? 150 : -20, skip: t => t.Start == 6, half: t => t.Start == 9);
        song = s.Arrangement.Song;
        return take!;
    }

    [Fact]
    public void Lost_points_add_up_to_the_perfect_score()
    {
        var card = Sloppy(out _).Card;
        Assert.True(card is { Timing: > 0, Holding: > 0, Missed: > 0, Streaks: > 0 }, card.ToString());
        Assert.Equal(card.Perfect, card.Score + card.Timing + card.Holding + card.Missed + card.Streaks);
    }

    [Fact]
    public void A_replay_from_disk_sounds_and_scores_the_same_and_can_start_anywhere()
    {
        var folder = Path.Combine(Path.GetTempPath(), "ChordGenius-" + Guid.NewGuid());
        try
        {
            var original = Sloppy(out var song);
            var store = new TakeStore(folder);
            store.Save(song, original);
            var take = Assert.Single(new TakeStore(folder).Load(song));
            Assert.Equal(original.Card, take.Card);
            Assert.Empty(new TakeStore(folder).Load(BuiltInSongs.All[0]));

            // Mastered loops live next to the rounds, without being one
            store.SaveLoop(song, new MasteredLoop(4, 8, new DateTime(2026, 12, 28)));
            store.SaveLoop(song, new MasteredLoop(4, 8, new DateTime(2026, 12, 29)));
            var loops = new TakeStore(folder).LoadLoops(song);
            Assert.Single(loops);
            Assert.Equal(29, MasteredLoop.Latest(loops, new LoopRange(6, 8))?.At.Day);
            Assert.Null(MasteredLoop.Latest(loops, new LoopRange(6, 10)));
            Assert.Single(new TakeStore(folder).Load(song));

            foreach (var from in new double?[] { null, 7.5 })
            {
                var heard = new List<int>();
                var s = new PracticeSession(take.Arrange(song), sounds.Add) { PlayRecorded = heard.Add };
                var finished = false;
                s.TakeFinished += _ => finished = true;
                s.StartReplay(take);
                if (from is { } position) s.Seek(position);
                s.SetPaused(false, now);
                for (var i = 0; i < 40_000 && !s.Finished; i++)
                {
                    s.Update(now += 7);
                    s.Key(61, true, false, now); // the player fiddling along changes nothing
                }
                Assert.InRange(s.BestPoints, take.Card.Score - 1, take.Card.Score + 1);
                Assert.Equal(1, s.Misses);
                Assert.False(finished); // a replay is not a new round
                Assert.Equal(heard.Count(m => (m & 0xF0) == 0x90), heard.Count(m => (m & 0xF0) == 0x80));
                if (from is null) Assert.Equal(take.Events.Where(e => e.Kind == TakeEventKind.Sound).Select(e => e.A), heard);
                else Assert.InRange(heard.Count, 10, 20);
            }
            var list = store.Load(song);
            store.Remove(list[0]);
            Assert.Empty(store.Load(song));
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public void Only_a_round_from_the_beginning_is_kept()
    {
        var kept = 0;
        var s = Open(PracticeMode.Play);
        s.TakeFinished += _ => kept++;
        s.Seek(1);
        PlayAll(s, skip: t => t.Start < 1);
        Assert.Equal(0, kept);
        s.SetPaused(false, now); // finished: starts again from the beginning
        PlayAll(s);
        Assert.Equal(1, kept);
    }

    [Fact]
    public void The_starting_position_pulses_until_the_count_in_is_over()
    {
        var s = Open(PracticeMode.Play, "E4 F4 G4 A4", "C:2 G7:2");
        s.SetPaused(true, now); // also before pressing play
        var chord = s.Arrangement.Targets.First(t => t.IsChord).Keys;
        Assert.Equal([.. chord, 64], s.StartKeys().Order());
        var seen = new HashSet<int>();
        for (var i = 0; i < 1400; i++) { s.Update(now += 1); seen.Add(s.Lights().Count); }
        Assert.Equal([0, 2], seen.Order());
        s.SetPaused(false, now);
        RunTo(s, 0.01);
        Assert.Empty(s.StartKeys());
        Assert.Equal(2, s.Lights().Count); // steady now
        s.Configure(PracticeMode.Play, rightIsMine: true, leftIsMine: false);
        s.Restart();
        Assert.Equal([64], s.StartKeys());
    }

    [Fact]
    public void The_metronome_counts_in_and_accents_the_first_beat_of_a_bar()
    {
        var s = Open(PracticeMode.Play, "C4 D4 E4 F4 G4", "C:5");
        s.MetronomeOn = true;
        var clicks = new List<(double At, int Pitch)>();
        while (s.Position < 4.5)
        {
            var before = sounds.Count;
            s.Update(now += 1);
            clicks.AddRange(sounds.Skip(before).Where(x => x is { On: true, Channel: SongTrack.DrumChannel }).Select(x => (Math.Round(s.Position), x.Pitch)));
        }
        Assert.Equal([(-2, 77), (-1, 77), (0, 76), (1, 77), (2, 77), (3, 77), (4, 76)], clicks);
        s.Silence();
        Assert.Equal(sounds.Count(x => x.On), sounds.Count(x => !x.On));
    }

    [Fact]
    public void Delaying_the_picture_changes_only_the_picture_and_the_habit_is_still_measured_from_the_line()
    {
        Take? take = null;
        var s = Open(PracticeMode.Play, "C4 D4 E4 F4", "C:4");
        s.TakeFinished += t => take = t;
        s.PictureDelay = 0.06;
        s.Speed = 0.5;
        RunTo(s, 0);
        Assert.Equal(-0.03, s.PicturePosition, 3); // 60 ms at half speed
        s.Speed = 1;
        s.Restart();
        PlayAll(s, late: _ => -20); // so 80 ms before the note touches the line
        Assert.InRange(take!.AverageLate, -0.022, -0.018);
        Assert.InRange(take.PressedBeforeLineMs, 78, 82);
        Assert.Equal(take.Card.Perfect, take.Card.Score);
    }

    [Fact]
    public void The_line_of_a_perfect_round_is_where_a_perfect_round_really_is()
    {
        Take? take = null;
        var s = Open(PracticeMode.Play, "C4 D4 E4 F4 G4 A4 G4 F4 E4 D4 C4 C4", "C:4 G7:4 C:4");
        s.TakeFinished += t => take = t;
        PlayAll(s);
        var line = HistoryView.PerfectCurve(take!);
        Assert.Equal(take!.Card.Perfect, line[^1].Points);
        foreach (var point in take.Curve.Where(p => p.At < take.Length && Math.Abs(p.At - Math.Round(p.At)) > 0.05)) // not right at a note
        {
            var (a, b) = (line.Last(p => p.At <= point.At), line.First(p => p.At > point.At));
            Assert.InRange(point.Points, a.Points + (b.Points - a.Points) * (point.At - a.At) / (b.At - a.At) - 3, a.Points + (b.Points - a.Points) * (point.At - a.At) / (b.At - a.At) + 3);
        }
    }

    [Theory]
    [InlineData(1.0, 115, 80)]
    [InlineData(1.6, 127, 127)]
    [InlineData(0.28, 32, 22)]
    public void The_metronome_can_be_louder_or_quieter(double level, int first, int other)
    {
        var s = Open(PracticeMode.Play, "C4 D4 E4 F4", "C:4");
        (s.MetronomeOn, s.MetronomeLevel) = (true, level);
        RunTo(s, 1.5);
        var clicks = sounds.Where(x => x is { On: true, Channel: SongTrack.DrumChannel }).ToList();
        Assert.Equal([other, other, first, other], clicks.Select(c => c.Velocity));
    }

    private static Song Band()
    {
        SongNote[] Notes(params (double Start, double Length, int Pitch)[] notes) => notes.Select(n => new SongNote(n.Start, n.Length, n.Pitch)).ToArray();
        var beats = Enumerable.Range(0, 64).Select(i => i * 0.5).ToList(); // bars of two seconds
        return new Song("", [
            new SongTrack("Bass", 1, 33, Enumerable.Range(0, 32).Select(i => new SongNote(i, 1, 36)).ToList()),
            // silent for four bars, then a turn that is too quick, and two notes together
            new SongTrack("Vocal-Lin", 3, 56, Notes((8, 0.5, 72), (8.5, 0.06, 74), (8.56, 0.44, 76), (9, 1, 71), (9, 1, 67), (10, 2, 69), (12, 20, 72)), Volume: 0),
            // everywhere, much higher, with a second voice underneath
            new SongTrack("Lead Organ", 5, 16, Enumerable.Range(0, 256).Select(i => new SongNote(i * 0.125, 0.125, 96 + i % 2)).Concat(Notes((0, 2, 60))).ToList()),
        ], [new ChordMark(0, 2, new Chord(9, ChordQuality.Minor), "Am"), new ChordMark(2, 2, new Chord(9, ChordQuality.MinorSeventh), "Am7"), new ChordMark(4, 4, new Chord(7, ChordQuality.Seventh), "G7")],
            beats.Where((_, i) => i % 4 == 0).ToList(), beats);
    }

    [Fact]
    public void Easy_is_one_note_at_a_time_and_borrows_the_intro()
    {
        var song = Band();
        Assert.Equal(1, song.GuessMelody()); // the voice, although the organ is called "lead" and never stops
        var easy = new Arrangement(song, 1, KeyRange.Of("ROLI Piano"), 60, easy: true);
        var melody = easy.Targets.Where(t => !t.IsChord).ToList();
        for (var i = 1; i < melody.Count; i++) Assert.True(melody[i].Start >= melody[i - 1].End - 0.001, $"{melody[i].Start} overlaps");
        Assert.Equal([(8.0, 72), (8.5, 76), (9, 71), (10, 69), (12, 72)], melody.Where(t => t.Start >= 8).Select(t => (Math.Round(t.Start, 2), t.Keys[0])));
        var intro = melody.Where(t => t.Start < 8).ToList();
        Assert.InRange(intro.Count, 26, 32); // eighths instead of sixteenths
        Assert.All(intro, t => Assert.InRange(t.Keys[0], 66, 78)); // where the hand already is
        Assert.Equal(["Am", "G7"], easy.Targets.Where(t => t.IsChord).Select(t => t.Label));

        var organ = easy.Backing.Single(t => t.Name == "Lead Organ");
        Assert.True(organ.Notes.Min(n => n.Start) > 7); // the band leaves the intro to the player
        Assert.Equal(257, song.Tracks[2].Notes.Count);
        Assert.Equal(7, new Arrangement(song, 1, KeyRange.Of("ROLI Piano"), 60).Targets.Count(t => !t.IsChord));
    }

    [Fact]
    public void Built_in_songs_are_easy_already()
    {
        foreach (var song in BuiltInSongs.All)
        {
            IEnumerable<(double, double, int)> Of(bool easy) => new Arrangement(song, 0, KeyRange.Of("ROLI Piano"), 60, easy: easy).Targets.Select(t => (Math.Round(t.Start, 3), Math.Round(t.Length, 3), t.Keys[0]));
            Assert.Equal(Of(false), Of(true));
        }
    }

    [Fact]
    public void Instruments_and_volumes_may_be_set_in_another_track()
    {
        static byte[] Track(params byte[] events) => [.. "MTrk"u8, 0, 0, 0, (byte)(events.Length + 4), .. events, 0, 0xFF, 0x2F, 0];
        byte[] midi = [.. "MThd"u8, 0, 0, 0, 6, 0, 1, 0, 2, 0, 96, .. Track(0, 0x91, 60, 100, 96, 0x81, 60, 0), .. Track(0, 0xC1, 35, 0, 0xB1, 7, 90)];
        var track = Assert.Single(MidiSong.Read(midi, "").Tracks);
        Assert.Equal((35, 90), (track.Program, track.Volume));
    }

    [Fact]
    public void A_loop_repeats_only_its_piece_and_speeds_up_when_it_goes_well()
    {
        var s = Open(PracticeMode.Play, "C4 D4 E4 F4 G4 A4 G4 F4 E4 D4 C4 C4", "C:4 G7:4 C:4");
        s.Configure(PracticeMode.Play, rightIsMine: true, leftIsMine: false);
        var rounds = new List<LoopRound>();
        s.LoopDone += rounds.Add;
        s.TakeFinished += _ => Assert.Fail("a loop is not a round of the song");
        s.SetLoop(new LoopRange(4, 8), 0.8); // G A G F
        s.SetPaused(false, now);
        Assert.InRange(s.Position, 1.5, 3); // a moment to get ready
        Assert.Equal([67], s.StartKeys());

        void Round(int skip)
        {
            var number = s.LoopNumber;
            foreach (var t in s.Arrangement.Targets.Where(t => !t.IsChord && t.Start is >= 4 and < 8).Skip(skip))
            {
                RunTo(s, t.Start);
                s.Key(t.Keys[0], true, false, now);
                Wait(s, 200);
                s.Key(t.Keys[0], false, false, now);
            }
            for (var i = 0; i < 5000 && s.LoopNumber == number; i++) s.Update(now += 1);
        }
        Round(0);
        Round(0);
        Assert.False(s.LoopMastered);
        Round(0); // full speed: done
        Assert.True(s.LoopMastered && s.Paused);
        s.SetPaused(false, now); // once more
        Assert.False(s.LoopMastered); // a pause halfway is just a pause
        Round(1); // one missed: again at the same speed
        Round(3); // nearly everything missed: slower
        Assert.Equal([(4, 4, 0.8, 0.9), (4, 4, 0.9, 1), (4, 4, 1, 1), (3, 4, 1, 1), (1, 4, 1, 0.9)], rounds.Select(r => (r.Good, r.Total, r.Speed, r.NextSpeed)));

        s.SetLoop(null, 1);
        Assert.InRange(s.Position, 3.9, 4); // stays where the player was
        Assert.Equal(12, s.Arrangement.Targets.Count(s.IsMine));
    }

    [Fact]
    public void Learning_a_loop_counts_the_notes_that_the_song_had_to_wait_for()
    {
        var s = Open(PracticeMode.Learn, "C4 D4 E4 F4 G4 A4 G4 F4", "C:4 G7:4");
        s.Configure(PracticeMode.Learn, rightIsMine: true, leftIsMine: false);
        LoopRound? round = null;
        s.LoopDone += r => round = r;
        s.SetLoop(new LoopRange(0, 4), 0.5);
        s.SetPaused(false, now);
        foreach (var (key, at, late) in new[] { (60, 0, 0), (62, 1, 900), (64, 2, 0), (65, 3, 0) })
        {
            RunTo(s, at == 1 ? 1.05 : at);
            Wait(s, late);
            s.Key(key, true, false, now);
            s.Key(key, false, false, now);
        }
        for (var i = 0; i < 5000 && round is null; i++) s.Update(now += 1);
        Assert.Equal((3, 4, 0.5), (round!.Good, round.Total, round.NextSpeed));
    }

    [Fact]
    public void Trouble_spots_are_where_it_goes_wrong_with_the_bar_before()
    {
        double[] bars = [0, 4, 8, 12, 16, 20];
        TakeNote Note(double at, bool hit) => new(at, 1, 60, false, "C", hit, 0, 1, at);
        var take = Sloppy(out _) with { Notes = Enumerable.Range(0, 24).Select(i => Note(i, i is not (8 or 9 or 20))).ToList() };
        var spots = TroubleSpots.Find([take, take], bars, 24);
        Assert.Equal([(new LoopRange(4, 12), 4, 8), (new LoopRange(16, 24), 2, 8)], spots.Select(p => (p.Range, p.Missed, p.Played)));
        // After a loop comes the next spot that is not done yet, around the end of the song if need be
        var round = new DateTime(2026, 12, 28, 22, 0, 0);
        MasteredLoop Done(double from, double to, int minutes) => new(from, to, round.AddMinutes(minutes));
        Assert.Equal(16, TroubleSpots.Next(spots, [Done(4, 12, 5)], round, new LoopRange(4, 12))?.Range.From);
        Assert.Equal(4, TroubleSpots.Next(spots, [Done(16, 24, 5)], round, new LoopRange(16, 24))?.Range.From);
        Assert.Equal(4, TroubleSpots.Next(spots, [Done(16, 24, 5), Done(4, 12, -5)], round, new LoopRange(16, 24))?.Range.From);
        Assert.Null(TroubleSpots.Next(spots, [Done(16, 24, 5), Done(4, 12, 3)], round, new LoopRange(16, 24)));
        // Done right in the newest round: gone, but a round without those notes says nothing
        var better = take with { Notes = take.Notes.Select(n => n.Start < 12 ? n with { Hit = true } : n).ToList() };
        Assert.Equal(new LoopRange(16, 24), Assert.Single(TroubleSpots.Find([better, take, take], bars, 24)).Range);
        var other = take with { Notes = take.Notes.Where(n => n.Start >= 12).ToList() };
        Assert.Equal(2, TroubleSpots.Find([other, take], bars, 24).Count);
        Assert.Equal("bars 2-3", spots[0].Range.Name(bars));
        Assert.Equal(new LoopRange(4, 12), LoopRange.Bars(bars, 5, 9, 24));
        Assert.Equal(new LoopRange(20, 24), LoopRange.Bars(bars, 21, 23, 24));
    }

    [Fact]
    public void The_start_keys_pulse_until_the_player_comes_in_also_after_a_long_intro()
    {
        var s = Open(PracticeMode.Play, "-:6 E4 F4", "-:6 C:2");
        RunTo(s, 5);
        Assert.Contains(64, s.StartKeys());
        RunTo(s, 6.01);
        Assert.Empty(s.StartKeys());
    }

    [Fact]
    public void Two_buttons_of_a_roli_have_three_jobs()
    {
        const int next = ChordService.RoliNext, previous = ChordService.RoliPrevious;
        var roli = new RoliTransport();
        Assert.Equal(RoliCommand.PlayPause, roli.Press(next, 0));
        Assert.Equal(RoliCommand.None, roli.Press(previous, 1000));
        Assert.Equal(RoliCommand.None, roli.Due(1200));
        Assert.Equal(RoliCommand.Back, roli.Due(1260));
        Assert.Equal(RoliCommand.None, roli.Due(1300));
        // Together, whichever comes first
        roli.Press(previous, 2000);
        Assert.Equal(RoliCommand.Loop, roli.Press(next, 2080));
        Assert.Equal(RoliCommand.None, roli.Due(3000));
        Assert.Equal(RoliCommand.PlayPause, roli.Press(next, 4000));
        Assert.Equal(RoliCommand.Loop, roli.Press(previous, 4080));
        Assert.Equal(RoliCommand.None, roli.Due(5000));
    }
}
