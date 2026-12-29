using ChordGenius.Core.Practice;

namespace ChordGenius.Practice;

internal sealed class PracticeSettings
{
    public PracticeMode Mode { get; set; } = PracticeMode.Learn;
    public double Speed { get; set; } = 1;
    /// <summary>The speed at which practising a piece begins.</summary>
    public double LoopSpeed { get; set; } = 0.6;
    public bool RightIsMine { get; set; } = true;
    public bool LeftIsMine { get; set; } = true;
    public bool TopNoteOnly { get; set; }
    /// <summary>One note at a time and simple chords.</summary>
    public bool Easy { get; set; } = true;
    /// <summary>Show the words while playing.</summary>
    public bool ShowLyrics { get; set; } = true;
    /// <summary>The input with the microphone. Only used in Sing mode.</summary>
    public int Microphone { get; set; }
    /// <summary>The voice must be louder than this (dB) to count. Only for microphones that also pick up the band from the loudspeakers.</summary>
    public int VoiceThresholdDb { get; set; } = -52;
    /// <summary>How loud the melody is played along while singing; 0 = not.</summary>
    public double MelodyHelp { get; set; }
    public bool KeyLights { get; set; } = true;
    public bool Backing { get; set; } = true;
    public bool Metronome { get; set; }
    public double MetronomeLevel { get; set; } = 1;
    /// <summary>How long before a note touches the line the player wants to press it.</summary>
    public int PressBeforeLineMs { get; set; }
    /// <summary>Windows' own synthesizer sounds this much after it gets a note (measured), so it gets its notes earlier.</summary>
    public int SynthDelayMs { get; set; } = 215;
    public WindowPlace? Window { get; set; }
    /// <summary>Seconds of the song visible above the line.</summary>
    public double Ahead { get; set; } = 3;
    /// <summary>A file, or the title of a built-in song.</summary>
    public string LastSong { get; set; } = "";
    public List<string> Recent { get; set; } = [];

    /// <summary>The split point from the main settings, filled in when the window opens.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public int Split { get; set; } = 60;
    [System.Text.Json.Serialization.JsonIgnore] public Func<int> RightOctave { get; set; } = () => 0;
    [System.Text.Json.Serialization.JsonIgnore] public Action Save { get; set; } = () => { };
}
