using ChordGenius.Core.Practice;
using System.Text;
using ChordGenius.Core.Sound;

namespace ChordGenius.Tests;

public class SoundTests
{
    /// <summary>Just enough of a SoundFont to have a list of sounds.</summary>
    private static byte[] Bank(params (string Name, int Patch, int Bank)[] sounds)
    {
        byte[] Chunk(string id, byte[] data) => [.. Encoding.ASCII.GetBytes(id), .. BitConverter.GetBytes(data.Length), .. data, .. new byte[data.Length & 1]];
        var list = new List<byte>();
        foreach (var (name, patch, bank) in sounds.Append(("EOP", 0, 0)))
        {
            list.AddRange(Encoding.ASCII.GetBytes(name.PadRight(20, '\0')));
            list.AddRange(BitConverter.GetBytes((ushort)patch));
            list.AddRange(BitConverter.GetBytes((ushort)bank));
            list.AddRange(new byte[14]);
        }
        byte[] info = [.. "INFO"u8, .. Chunk("INAM", [1, 2, 3])]; // an odd length, to need padding
        byte[] lists = [.. "pdta"u8, .. Chunk("phdr", [.. list])];
        return Chunk("RIFF", [.. "sfbk"u8, .. Chunk("LIST", info), .. Chunk("LIST", lists)]);
    }

    [Fact]
    public void Finds_the_sounds_in_a_folder_without_drum_kits_and_without_tripping_over_other_files()
    {
        var folder = Directory.CreateTempSubdirectory("ChordGenius").FullName;
        try
        {
            File.WriteAllBytes(Path.Combine(folder, "a.sf2"), Bank(("Slow Strings", 49, 0), ("Piano", 0, 0), ("Kit", 0, 128), ("Room Kit", 8, 120)));
            File.WriteAllText(Path.Combine(folder, "broken.sf2"), "this is no sound");
            var found = SoundLibrary.Scan(folder);
            Assert.Equal(["Piano", "Slow Strings"], found.Select(i => i.Name));
            Assert.Equal(("a.sf2|0|49", "Strings and choir"), (found[1].Key, found[1].Group));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public void Without_instruments_there_is_silence_and_nothing_breaks()
    {
        var mixer = new SoundMixer(48000);
        mixer.Play(SoundPart.Right, 0x90 | (60 << 8) | (100 << 16));
        var block = new float[256];
        Array.Fill(block, 0.5f);
        mixer.Render(block);
        Assert.All(block, x => Assert.Equal(0, x));
    }

    [Fact]
    public void Notes_cross_to_the_other_program_in_order_and_an_endless_stream_never_blocks()
    {
        var name = "ChordGenius-test-" + Guid.NewGuid();
        using var from = new NoteRing(name, create: true);
        using var to = new NoteRing(name, create: false);
        Assert.False(to.TryRead(out _, out _));
        for (var i = 0; i < 3000; i++) from.Write(i % 2 == 0 ? SoundPart.Left : SoundPart.Band, 0x90 | (i << 8));
        for (var i = 0; i < 3000; i++)
        {
            Assert.True(to.TryRead(out var part, out var message));
            Assert.Equal((i % 2 == 0 ? SoundPart.Left : SoundPart.Band, 0x90 | (i << 8)), (part, message));
        }
        Assert.False(to.TryRead(out _, out _));
        for (var i = 0; i < 10_000; i++) from.Write(SoundPart.Right, i); // nobody is listening: the oldest are lost
        Assert.True(to.TryRead(out _, out var first));
        Assert.Equal(10_000 - 4096, first);
    }

    [Fact]
    public void A_big_loud_band_is_turned_down_and_a_small_quiet_one_up()
    {
        static SongTrack Track(int channel, int volume, int velocity) => new("t", channel, 0, Enumerable.Range(0, 100).Select(i => new SongNote(i * 0.5, 0.5, 60, velocity)).ToList(), volume);
        var one = BandLevel.Gain([Track(0, 127, 127)]);
        Assert.Equal(one / 2, BandLevel.Gain([.. Enumerable.Range(0, 4).Select(c => Track(c, 127, 127))]), 3); // four times the power
        Assert.True(BandLevel.Gain([Track(0, 100, 90)]) > one);
        Assert.Equal(one, BandLevel.Gain([Track(0, 127, 127), Track(1, 0, 90)]), 3); // a silent track makes no difference
        Assert.Equal(1, BandLevel.Gain([]));
    }
}
