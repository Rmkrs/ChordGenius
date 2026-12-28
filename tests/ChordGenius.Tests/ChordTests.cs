using ChordGenius.Core;

namespace ChordGenius.Tests;

public class ChordTests
{
    // Keys around middle C: C=48 .. B=59
    [Theory]
    [InlineData("G", 55)]
    [InlineData("Gm", 55, 54)]
    [InlineData("G7", 55, 53)]
    [InlineData("Gm7", 55, 54, 53)]
    [InlineData("C", 48)]
    [InlineData("Cm", 48, 46)] // Bb is the nearest black key, two keys away
    [InlineData("C7", 48, 47)]
    [InlineData("Cm7", 48, 47, 46)]
    [InlineData("Fm", 53, 51)]
    [InlineData("F7", 53, 52)]
    [InlineData("Bbm", 58, 56)]
    [InlineData("Bb7", 58, 57)]
    [InlineData("F#m7", 54, 53, 51)]
    public void Fingering_gives_the_yamaha_chord(string expected, params int[] keys)
    {
        var played = new Player();
        foreach (var key in keys) played.Down(key, 0);
        played.At(50);
        Assert.Equal(expected, played.Engine.Current?.Name);
    }

    [Theory]
    [InlineData(0, ChordQuality.Major, new[] { 0, 4, 7 })]
    [InlineData(7, ChordQuality.Minor, new[] { 7, 10, 2 })]
    [InlineData(7, ChordQuality.Seventh, new[] { 7, 11, 2, 5 })]
    [InlineData(9, ChordQuality.MinorSeventh, new[] { 9, 0, 4, 7 })]
    public void Chords_have_the_right_notes(int root, ChordQuality quality, int[] pitchClasses)
    {
        var chord = new Chord(root, quality);
        Assert.Equal(pitchClasses.Order(), chord.Notes(withBass: false).Select(n => n % 12).Order());
        Assert.Contains(36 + root, chord.Notes(withBass: true));
    }

    [Fact]
    public void Order_and_spread_of_fingers_do_not_matter()
    {
        foreach (var order in new[] { new[] { 55, 54, 53 }, [53, 54, 55], [54, 55, 53] })
        {
            var played = new Player();
            played.Down(order[0], 0);
            played.Down(order[1], 6);
            played.Down(order[2], 15);
            played.At(30);
            Assert.Equal(["Gm7"], played.Names); // and never another chord first
        }
    }

    [Fact]
    public void A_late_finger_only_changes_the_differing_note()
    {
        var played = new Player();
        played.Down(55, 0);
        played.At(20);
        played.Log.Clear();
        played.Down(54, 40);
        Assert.Equal(["-59", "+58"], played.Log); // B out, Bb in; G and D keep sounding
    }

    [Fact]
    public void Adding_a_finger_to_a_held_chord_strikes_the_whole_new_chord()
    {
        var played = new Player();
        played.Down(55, 0);
        played.At(1000);
        played.Log.Clear();
        played.Down(53, 1000);
        Assert.Equal(["+43", "+50", "+53", "+55", "+59"], played.Log.Where(l => l[0] == '+'));
        Assert.Equal(["G", "G7"], played.Names);

        played.Log.Clear();
        played.Up(53, 2000);
        played.At(2200);
        Assert.Equal(["-53"], played.Log); // back to G: the seventh just stops
    }

    [Fact]
    public void Lifting_fingers_unevenly_does_not_flash_another_chord()
    {
        var played = new Player();
        played.Down(55, 0);
        played.Down(54, 0);
        played.At(500);
        played.Up(54, 500);
        played.Up(55, 550);
        played.At(1000);
        Assert.Equal(["Gm", null], played.Names);
        Assert.Empty(played.Sounding);
    }

    [Fact]
    public void Lifting_only_the_extra_finger_goes_back_to_major()
    {
        var played = new Player();
        played.Down(55, 0);
        played.Down(54, 0);
        played.At(500);
        played.Up(54, 500);
        played.At(600);
        Assert.Equal(["Gm", "G"], played.Names);
    }

    [Fact]
    public void Sliding_to_the_next_key_does_not_become_a_seventh()
    {
        var played = new Player();
        played.Down(55, 0);
        played.At(500);
        played.Down(57, 500); // A while G is still down for a moment: A, not A7
        played.Up(55, 560);
        played.At(1000);
        Assert.Equal(["G", "A"], played.Names);
    }

    [Fact]
    public void Keeping_the_old_key_down_does_become_a_seventh()
    {
        var played = new Player();
        played.Down(55, 0);
        played.At(500);
        played.Down(57, 500);
        played.At(1000);
        Assert.Equal("A7", played.Engine.Current?.Name);
    }

    [Fact]
    public void Moving_down_while_still_holding_the_old_root_works()
    {
        var played = new Player();
        played.Down(55, 0);
        played.At(500);
        played.Down(48, 500);
        played.Up(55, 540);
        played.At(1000);
        Assert.Equal(["G", "C"], played.Names);
    }

    [Fact]
    public void A_very_short_tap_still_sounds()
    {
        var played = new Player();
        played.Down(48, 0);
        played.Up(48, 5);
        Assert.Equal(["C", null], played.Names);
        Assert.Empty(played.Sounding);
    }

    [Fact]
    public void Playing_the_same_chord_twice_strikes_it_twice()
    {
        var played = new Player { Engine = { Hold = true } };
        played.Down(48, 0);
        played.Up(48, 300);
        played.Down(48, 600);
        played.At(700);
        Assert.Equal(2, played.Log.Count(l => l == "+48"));
    }

    [Fact]
    public void Hold_keeps_the_chord_until_the_next_one()
    {
        var played = new Player { Engine = { Hold = true } };
        played.Down(48, 0);
        played.Up(48, 300);
        played.At(5000);
        Assert.Equal("C", played.Engine.Current?.Name);
        played.Down(53, 5000);
        played.At(5100);
        Assert.Equal(new Chord(5, ChordQuality.Major).Notes(true).Order(), played.Sounding.Order());
    }

    [Fact]
    public void Random_playing_never_leaves_notes_hanging()
    {
        var random = new Random(1234);
        var played = new Player();
        var down = new HashSet<int>();
        double now = 0;
        for (var i = 0; i < 50_000; i++)
        {
            now += random.Next(0, 90);
            if (down.Count > 0 && random.Next(2) == 0)
            {
                var key = down.ElementAt(random.Next(down.Count));
                down.Remove(key);
                played.Up(key, now);
            }
            else if (down.Count < 4)
            {
                var key = random.Next(36, 60);
                if (down.Add(key)) played.Down(key, now);
            }
            if (down.Count == 0) Assert.Empty(played.Sounding);
        }
    }

    private sealed class Player
    {
        public Player()
        {
            Engine = new ChordEngine(
                (n, _) => { Log.Add($"+{n}"); Assert.True(Sounding.Add(n)); },
                n => { Log.Add($"-{n}"); Assert.True(Sounding.Remove(n)); });
            Engine.ChordChanged += c => Names.Add(c?.Name);
        }

        public ChordEngine Engine { get; }
        public List<string> Log { get; } = [];
        public List<string?> Names { get; } = [];
        public HashSet<int> Sounding { get; } = [];

        public void At(double ms)
        {
            while (Engine.NextDeadline is { } d && d <= ms) Engine.Tick(d);
        }
        public void Down(int key, double ms) { At(ms); Engine.KeyDown(key, 100, ms); }
        public void Up(int key, double ms) { At(ms); Engine.KeyUp(key, ms); }
    }
}

public class RoliPacketTests
{
    [Fact]
    public void Requests_and_settings_match_known_good_packets()
    {
        // Reference bytes produced by ROLI-for-Live, which is tested on a real Piano 49
        Assert.Equal(Convert.FromHexString("F0002110770010400419000000002DF7"), RoliPacket.Set(36, 100));
        Assert.Equal(Convert.FromHexString("F00021107700100100000000480069F7"), RoliPacket.Request(36));
        Assert.Equal(Convert.FromHexString("F000211077001030040C10107E033DF7"), RoliPacket.Set(35, unchecked((int)0xFF102030)));
    }

    [Theory]
    [InlineData("F0002110776D0000000000040800184000000000000014F7", "ButtonDown 2 0, Changed 4 0")] // the + button, followed by the new octave
    [InlineData("F0002110776D00000000004308707F7F7F3F00000000180000000028F7", "Answer 4 -4")]
    public void Buttons_and_the_changes_they_make_are_told_apart_from_answers(string packet, string expected) =>
        Assert.Equal(expected, string.Join(", ", RoliPacket.Read(Convert.FromHexString(packet)).Select(n => $"{n.Kind} {n.Id} {n.Value}")));

    [Theory]
    [InlineData(new byte[] { 0xF0, 0x7E, 0x7F, 0x06, 0x01, 0xF7 })]
    [InlineData(new byte[] { 0xF0, 0x00, 0x21, 0x10, 0x77, 0x6D, 0, 0, 0, 0, 0x20, 0, 0, 0x6D, 0xF7 })] // heartbeat from a real Piano 49
    [InlineData(new byte[0])]
    public void Other_messages_give_no_settings(byte[] data) => Assert.Empty(RoliPacket.Read(data));
}

public class RouterTests
{
    private readonly List<int> sent = [];
    private readonly MidiRouter router;

    public RouterTests() => router = new MidiRouter(sent.Add) { Chords = { SettleMs = 0, Bass = false } };

    private static int On(int note, int ch = 0) => 0x90 | ch | (note << 8) | (90 << 16);
    private static int Off(int note, int ch = 0) => 0x80 | ch | (note << 8);
    private int[] OnNotes => sent.Where(m => (m & 0xF0) == 0x90).Select(m => (m >> 8) & 0x7F).ToArray();

    [Fact]
    public void Right_hand_pedal_and_wheels_pass_unchanged()
    {
        int[] messages = [On(60), 0x40B0 | (127 << 16), 0xE0 | (0x10 << 8) | (0x50 << 16), Off(60)];
        foreach (var m in messages) router.Handle(m, 0);
        Assert.Equal(messages, sent);
    }

    [Fact]
    public void Left_hand_becomes_a_chord()
    {
        router.Handle(On(48), 0);
        Assert.Equal([48, 52, 55], OnNotes);
    }

    [Fact]
    public void Hard_presses_are_limited_and_chords_are_softer()
    {
        router.MaxTouch = 100;
        router.ChordPercent = 80;
        int Strength(int key, int velocity)
        {
            sent.Clear();
            router.Handle(0x90 | (key << 8) | (velocity << 16), 0);
            var result = sent.First(m => (m & 0xF0) == 0x90) >> 16;
            router.Handle(Off(key), 0);
            return result;
        }
        Assert.Equal(40, Strength(60, 40)); // gentle playing is untouched
        Assert.Equal(100, Strength(60, 127));
        Assert.Equal(80, Strength(48, 127));
        Assert.Equal(1, Strength(48, 1)); // never 0, that would mean "release"
        Assert.Equal(Enumerable.Range(1, 127).Select(v => Strength(60, v)), Enumerable.Range(1, 127).Select(v => Strength(60, v)).Order());
    }

    [Fact]
    public void Roli_with_a_channel_per_finger_makes_the_same_chords()
    {
        router.KeyboardChanged(MidiRouter.IsChannelPerKeyKeyboard("ROLI Piano"));
        router.Handle(On(55, 6), 0);
        router.Handle(On(54, 9), 200); // channel 10 is a finger here, not a drum pad
        router.Handle(On(53, 14), 400);
        Assert.Equal("Gm7", router.Chords.Current?.Name);
        router.Handle(On(72, 3), 500);
        Assert.All(sent, m => Assert.Equal((m >> 8 & 0x7F) == 72 ? 0 : 1, m & 0x0F));

        router.Handle(Off(53, 14), 600);
        router.Handle(Off(54, 9), 600);
        router.Handle(Off(55, 6), 600);
        router.Handle(Off(72, 3), 600);
        Assert.Equal(sent.Count(m => (m & 0xF0) == 0x90), sent.Count(m => (m & 0xF0) == 0x80));
    }

    [Fact]
    public void Roli_finger_movement_is_dropped_but_pedal_and_overall_bend_are_kept()
    {
        router.KeyboardChanged(channelPerKey: true);
        router.Handle(0xD4 | (90 << 8), 0);
        router.Handle(0xE4 | (3 << 8) | (64 << 16), 0);
        router.Handle(0xB4 | (74 << 8) | (64 << 16), 0);
        Assert.Empty(sent);
        int[] kept = [0xB0 | (64 << 8) | (127 << 16), 0xE0 | (70 << 16)];
        foreach (var m in kept) router.Handle(m, 0);
        Assert.Equal(kept, sent);
    }

    [Fact]
    public void Unknown_keyboard_with_a_channel_per_key_is_recognised()
    {
        router.Handle(On(72, 1), 0);
        Assert.False(router.ChannelPerKey);
        router.Handle(On(74, 2), 10);
        Assert.True(router.ChannelPerKey);
        router.KeyboardChanged(channelPerKey: false);
        router.Handle(On(72), 20);
        router.Handle(On(36, 9), 30); // a MiniLab pad is no reason
        router.Handle(On(74), 40);
        Assert.False(router.ChannelPerKey);
    }

    [Fact]
    public void Octave_buttons_move_the_sound_exactly_between_two_notes_and_never_the_key()
    {
        router.KeyboardChanged(channelPerKey: true);
        var keys = new List<(int, bool, bool)>();
        router.KeyChanged += (key, down, left) => keys.Add((key, down, left));
        router.Handle(On(84, 1), 0);
        router.KeyboardOctaveMoved(1, byButton: true); // pressed + while still holding the key
        router.Handle(Off(84, 1), 10);
        router.Handle(On(96, 2), 20); // the same key, as the keyboard sends it now
        router.Handle(Off(96, 2), 30);
        router.KeyboardOctaveMoved(0, byButton: false); // we put the keyboard back: the sound stays
        router.Handle(On(84, 3), 40);
        router.Handle(Off(84, 3), 50);
        Assert.Equal([On(84), Off(84), On(96), Off(96), On(96), Off(96)], sent);
        Assert.All(keys, k => Assert.Equal((84, false), (k.Item1, k.Item3)));

        // The player is as high as it goes: the keys still are the same keys, and going down works from there
        router.KeyboardOctaveMoved(3, byButton: true);
        router.KeyboardOctaveMoved(0, byButton: false);
        Assert.Equal(2, router.RightOctave);
        router.KeyboardOctaveMoved(-1, byButton: true);
        router.KeyboardOctaveMoved(0, byButton: false);
        Assert.Equal(1, router.RightOctave);

        router.KeyboardOctaveMoved(1, byButton: true); // chords stay chords, on the same keys
        router.Handle(On(48 + 12, 4), 60);
        Assert.Equal("C", router.Chords.Current?.Name);
        router.Handle(0xC0 | (125 << 8), 70); // < and > must not change the instrument
        Assert.DoesNotContain(sent, m => (m & 0xF0) == 0xC0);
    }

    [Fact]
    public void Pads_on_channel_10_are_not_chords()
    {
        router.Handle(On(36, 9), 0);
        Assert.Equal([On(36, 9)], sent);
    }

    [Fact]
    public void Off_means_everything_passes()
    {
        router.SetEnabled(false);
        router.Handle(On(48), 0);
        Assert.Equal([48], OnNotes);
    }

    [Fact]
    public void Switching_off_halfway_silences_the_chord_and_later_releases_do_no_harm()
    {
        router.Handle(On(48), 0);
        router.SetEnabled(false);
        router.Handle(Off(48), 10);
        Assert.Equal(3, sent.Count(m => (m & 0xF0) == 0x80));
    }

    [Fact]
    public void Each_hand_has_its_own_channel_and_octave()
    {
        router.LeftOctave = -1;
        router.RightOctave = 2;
        router.Handle(On(48), 0);
        router.Handle(On(64), 0);
        Assert.Equal([On(36, 1), On(40, 1), On(43, 1), On(88)], sent);
        sent.Clear();
        router.Handle(Off(48), 10);
        router.Handle(Off(64), 10);
        Assert.Equal([Off(36, 1), Off(40, 1), Off(43, 1), Off(88)], sent);
        sent.Clear();
        router.Handle(On(120), 20); // would be above the highest note there is
        router.Handle(Off(120), 30);
        Assert.Empty(sent);
    }

    [Fact]
    public void A_note_the_computer_and_the_player_share_stops_when_both_are_done()
    {
        router.PlayExtra(true, false, 72, 80);
        router.Handle(On(72), 0);
        router.PlayExtra(false, false, 72, 0);
        Assert.DoesNotContain(Off(72), sent);
        router.Handle(Off(72), 20);
        Assert.Contains(Off(72), sent);
    }

    [Fact]
    public void Split_is_learned_from_the_next_key_which_stays_silent()
    {
        var learned = 0;
        router.LearnSplit = k => learned = k;
        router.Handle(On(55), 0);
        router.Handle(Off(55), 5);
        Assert.Equal((55, 55), (learned, router.Split));
        Assert.Empty(sent);
    }
}
