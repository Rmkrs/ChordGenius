using System.Text;

namespace ChordGenius.Core.Sound;

/// <summary>One sound in a SoundFont file (.sf2).</summary>
public sealed record Instrument(string File, int Bank, int Patch, string Name)
{
    private const int DrumBank = 120; // and 128: drum kits
    private static readonly string[] Groups =
    [
        "Piano", "Bells and mallets", "Organ", "Guitar", "Bass", "Strings", "Strings and choir", "Brass",
        "Reed", "Flute", "Synth lead", "Synth pad", "Synth effects", "World", "Percussion", "Sound effects",
    ];

    public bool IsDrums => Bank >= DrumBank;
    /// <summary>The order of the General MIDI list: eight sounds of every kind.</summary>
    public int GroupIndex => Patch / 8;
    public string Group => Groups[GroupIndex];
    /// <summary>For remembering a choice.</summary>
    public string Key => $"{Path.GetFileName(File)}|{Bank}|{Patch}";
}

/// <summary>Finds the sounds in a folder. Reads only the lists in the files, not the recordings, so this is quick.</summary>
public static class SoundLibrary
{
    public static List<Instrument> Scan(string folder)
    {
        var found = new List<Instrument>();
        if (!Directory.Exists(folder)) return found;
        foreach (var file in Directory.EnumerateFiles(folder, "*.sf2", SearchOption.AllDirectories))
        {
            try { found.AddRange(ReadNames(file)); }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { } // not a sound file after all
        }
        return found.Where(i => !i.IsDrums).OrderBy(i => i.Patch).ThenBy(i => i.Bank).ThenByDescending(i => new FileInfo(i.File).Length).ToList();
    }

    public static List<Instrument> ReadNames(string file)
    {
        using var stream = File.OpenRead(file);
        using var reader = new BinaryReader(stream, Encoding.Latin1);
        string Id() => reader.BaseStream.Length - reader.BaseStream.Position >= 4 ? new string(reader.ReadChars(4)) : "";
        if (Id() != "RIFF") throw new InvalidDataException("not a SoundFont");
        reader.ReadUInt32();
        if (Id() != "sfbk") throw new InvalidDataException("not a SoundFont");

        while (Id() is { Length: 4 } id)
        {
            var size = reader.ReadUInt32();
            var end = stream.Position + size + (size & 1);
            if (id == "LIST" && Id() == "pdta")
            {
                while (stream.Position < end && Id() is { Length: 4 } part)
                {
                    var length = reader.ReadUInt32();
                    if (part == "phdr") return ReadPresets(reader, file, (int)length);
                    stream.Position += length + (length & 1);
                }
            }
            stream.Position = end;
        }
        throw new InvalidDataException("no sounds in this file");
    }

    /// <summary>The recordings of Alexander Holm's piano come with a sound that is just called "Instrument".</summary>
    private static string Title(string file, string name) =>
        Path.GetFileName(file).StartsWith("Salamander", StringComparison.OrdinalIgnoreCase) ? "Yamaha C5 Grand" : name;

    private static List<Instrument> ReadPresets(BinaryReader reader, string file, int length)
    {
        const int size = 38, nameSize = 20;
        var presets = new List<Instrument>();
        for (var i = 0; i < length / size - 1; i++) // the last one only marks the end
        {
            var record = reader.ReadBytes(size);
            var name = Encoding.Latin1.GetString(record, 0, nameSize);
            var zero = name.IndexOf('\0');
            presets.Add(new Instrument(file, BitConverter.ToUInt16(record, nameSize + 2), BitConverter.ToUInt16(record, nameSize), Title(file, (zero < 0 ? name : name[..zero]).Trim())));
        }
        return presets;
    }
}
