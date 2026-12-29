using ChordGenius.Core;
using System.Text.Json;
using ChordGenius.Practice;

namespace ChordGenius;

internal sealed class Settings
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ChordGenius", "settings.json");

    /// <summary>Empty = the first keyboard found.</summary>
    public string Keyboard { get; set; } = "";
    public int Split { get; set; } = 60;
    public bool Bass { get; set; } = true;
    public bool Hold { get; set; }
    public int SettleMs { get; set; } = 20;
    public int LeftOctave { get; set => field = Math.Clamp(value, MidiRouter.LowestOctave, MidiRouter.HighestOctave); }
    public int RightOctave { get; set => field = Math.Clamp(value, MidiRouter.LowestOctave, MidiRouter.HighestOctave); }
    public int MaxTouch { get; set; } = 100;
    public int ChordPercent { get; set; } = 80;

    /// <summary>"Off", "Dark", "Dim" or "Original".</summary>
    public string RoliLook { get; set; } = "Dim";
    public int RoliBrightness { get; set; } = 50;
    /// <summary>The keyboard's own light settings from before we ever changed them.</summary>
    public Dictionary<int, int> RoliOriginal { get; set; } = [];

    /// <summary>Make the sound here. Otherwise the notes go to other software, through the MIDI port.</summary>
    public bool OwnSound { get; set; } = true;
    /// <summary>Empty = the first ASIO driver that works.</summary>
    public string AudioDriver { get; set; } = "";
    public string RightSound { get; set; } = "SalamanderGrandPiano-V3+20200602.sf2|0|0";
    public string LeftSound { get; set; } = "GeneralUser-GS.sf2|0|50";
    /// <summary>Of everything together: 70 is normal, 100 twice as loud.</summary>
    public int Volume { get; set => field = Math.Clamp(value, 0, 100); } = 70;
    /// <summary>In percent.</summary>
    public int RightVolume { get; set; } = 100;
    public int LeftVolume { get; set; } = 60;
    public int BandVolume { get; set; } = 100;
    public List<string> RecentSounds { get; set; } =
    [
        "SalamanderGrandPiano-V3+20200602.sf2|0|0", "GeneralUser-GS.sf2|0|4", "GeneralUser-GS.sf2|0|16", "GeneralUser-GS.sf2|0|50",
        "GeneralUser-GS.sf2|0|49", "GeneralUser-GS.sf2|0|48", "GeneralUser-GS.sf2|0|89", "GeneralUser-GS.sf2|0|52",
    ];

    public WindowPlace? MainWindow { get; set; }
    public PracticeSettings Practice { get; set; } = new();

    public static Settings Load()
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new Settings(); }
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}
