namespace ChordGenius.Core;

/// <summary>
/// Splits the keyboard: left of the split goes through the chord engine, everything else passes straight through.
/// The right hand goes out on channel 1 and the chords on channel 2, so each can have its own instrument.
/// </summary>
public sealed class MidiRouter
{
    private const int DrumChannel = 9; // the MiniLab pads send on channel 10
    private readonly Action<int> send;
    private readonly int[] soundingCount = new int[16 * 128];
    /// <summary>By channel and note as sent by the keyboard: which key it is, for which hand, and what it sounds.</summary>
    private readonly Dictionary<int, (int Key, bool Left, int Sound)> held = [];
    private int keyboardShift;
    private const int RightChannel = 0, LeftChannel = 1;
    private int lastNoteChannel = -1;

    public MidiRouter(Action<int> send)
    {
        this.send = send;
        Chords = new ChordEngine((note, velocity) => PlayerNote(true, LeftChannel, note + LeftOctave * 12, velocity), note => PlayerNote(false, LeftChannel, note + LeftOctave * 12, 0));
    }

    public ChordEngine Chords { get; }
    /// <summary>First key of the right-hand side; everything below it is chords.</summary>
    public int Split { get; set; } = 60;
    /// <summary>Octaves up or down for the sound of each hand. Change only after <see cref="Silence"/>.</summary>
    public int LeftOctave { get; set; }
    public int RightOctave { get; set; }
    /// <summary>Two up already brings the highest key of a four-octave keyboard to C8, the last key of a real piano.</summary>
    public const int LowestOctave = -3, HighestOctave = 2;
    /// <summary>Semitones by which the keyboard has shifted all its keys itself.</summary>
    public int KeyboardShift => keyboardShift;
    public bool KeysHeld => held.Count > 0;
    public bool Enabled { get; private set; } = true;
    /// <summary>Strength (1-127) of the hardest possible key press. Gentle playing stays as it is, only the top is squeezed.</summary>
    public int MaxTouch { get; set; } = 127;
    /// <summary>Strength of chord notes as a percentage of the key press: one finger becomes four or five notes.</summary>
    public int ChordPercent { get; set; } = 100;
    /// <summary>
    /// The keyboard gives every key its own channel (MPE: Roli, Seaboard). It then loses
    /// the bend, pressure and slide of single fingers: an ordinary instrument would apply those to all notes at once.
    /// Also switches itself on when a keyboard turns out to work this way.
    /// </summary>
    public bool ChannelPerKey { get; private set; }

    /// <summary>A key went down (true) or up, and whether it belongs to the left hand.</summary>
    public event Action<int, bool, bool>? KeyChanged;

    /// <summary>What the player makes the instrument do, so not the notes that the computer adds.</summary>
    public event Action<int>? Played;

    /// <summary>When set, the next key pressed becomes the first right-hand key.</summary>
    public Action<int>? LearnSplit { get; set; }

    public static bool IsChannelPerKeyKeyboard(string name) =>
        new[] { "ROLI", "LUMI", "Seaboard" }.Any(n => name.Contains(n, StringComparison.OrdinalIgnoreCase));

    /// <summary>Call when another keyboard is opened.</summary>
    public void KeyboardChanged(bool channelPerKey)
    {
        Silence();
        lastNoteChannel = -1;
        ChannelPerKey = channelPerKey;
        keyboardShift = 0;
    }

    public void SetEnabled(bool enabled)
    {
        Silence();
        Enabled = enabled;
    }

    public void Handle(int message, double now)
    {
        int status = message & 0xF0, ch = message & 0x0F, data1 = (message >> 8) & 0x7F, data2 = (message >> 16) & 0x7F;
        if ((message & 0xFF) >= 0xF0)
        {
            send(message);
            return;
        }
        if (status == 0x90 && data2 > 0 && !ChannelPerKey && ch != DrumChannel)
        {
            if (lastNoteChannel >= 0 && lastNoteChannel != ch) KeyboardChanged(channelPerKey: true);
            lastNoteChannel = ch;
        }
        if (ChannelPerKey)
        {
            const int slide = 74;
            if (ch != 0 && (status is 0xD0 or 0xE0 || (status == 0xB0 && data1 == slide))) return;
        }
        else if (ch == DrumChannel)
        {
            Pass(message);
            return;
        }

        message &= ~0x0F;
        var id = (ch << 7) | data1;
        switch (status)
        {
            case 0x90 when data2 > 0:
                if (held.ContainsKey(id)) Release(id, now);
                Press(id, data1 - keyboardShift, LimitTouch(data2), now);
                break;
            case 0x80 or 0x90:
                Release(id, now);
                break;
            case 0xA0:
                if (held.TryGetValue(id, out var key) && !key.Left && key.Sound is >= 0 and < 128) Pass(status | (key.Sound << 8) | (data2 << 16));
                break;
            case 0xC0 when ChannelPerKey:
                break; // the < and > buttons of a Roli would switch the instrument
            default:
                Pass(message);
                break;
        }
    }

    /// <summary>
    /// The keyboard has shifted itself. Its notes are translated back, so a key always means the same key, and when the player
    /// did it with the octave buttons the sound of the right hand moves instead. Must be called in order with the notes:
    /// notes from before and after the change need different translations.
    /// </summary>
    public void KeyboardOctaveMoved(int octavesFromNormal, bool byButton)
    {
        var octaves = octavesFromNormal - keyboardShift / 12;
        keyboardShift = octavesFromNormal * 12;
        if (byButton) RightOctave = Math.Clamp(RightOctave + octaves, LowestOctave, HighestOctave);
    }

    private void Press(int id, int key, int velocity, double now)
    {
        if (LearnSplit is { } learned)
        {
            LearnSplit = null;
            Silence();
            Split = key;
            learned(key);
            return;
        }
        var left = Enabled && key < Split;
        var sound = key + RightOctave * 12;
        held[id] = (key, left, sound);
        if (left) Chords.KeyDown(key, Math.Max(1, velocity * ChordPercent / 100), now);
        else PlayerNote(true, RightChannel, sound, velocity);
        KeyChanged?.Invoke(key, true, left);
    }

    private void Release(int id, double now)
    {
        // With a channel per key, the channel alone is enough: a shifted keyboard may release a key under another note
        if (ChannelPerKey && !held.ContainsKey(id)) id = held.Keys.FirstOrDefault(k => k >> 7 == id >> 7, id);
        if (!held.Remove(id, out var key)) return;
        if (key.Left) Chords.KeyUp(key.Key, now);
        else PlayerNote(false, RightChannel, key.Sound, 0);
        KeyChanged?.Invoke(key.Key, false, key.Left);
    }

    private void Pass(int message)
    {
        send(message);
        Played?.Invoke(message);
    }

    private void PlayerNote(bool on, int channel, int note, int velocity)
    {
        if (note is < 0 or > 127) return;
        if (on) NoteOn(channel, note, velocity); else NoteOff(channel, note, 0);
        Played?.Invoke((on ? 0x90 : 0x80) | channel | (note << 8) | (velocity << 16));
    }

    /// <summary>Repeats something from <see cref="Played"/>.</summary>
    public void PlayAgain(int message)
    {
        int status = message & 0xF0, ch = message & 0x0F, note = (message >> 8) & 0x7F, velocity = (message >> 16) & 0x7F;
        if (status == 0x90 && velocity > 0) NoteOn(ch, note, velocity);
        else if (status is 0x80 or 0x90) NoteOff(ch, note, 0);
        else send(message);
    }

    /// <summary>A note played by the computer, for example the hand you are not practising.</summary>
    public void PlayExtra(bool on, bool leftHand, int note, int velocity)
    {
        var (channel, octave) = leftHand ? (LeftChannel, LeftOctave) : (RightChannel, RightOctave);
        if (on) NoteOn(channel, note + octave * 12, velocity); else NoteOff(channel, note + octave * 12, 0);
    }

    public void Silence()
    {
        foreach (var key in held.Values)
        {
            if (!key.Left) PlayerNote(false, RightChannel, key.Sound, 0);
            KeyChanged?.Invoke(key.Key, false, key.Left);
        }
        held.Clear();
        Chords.Reset();
        for (var i = 0; i < soundingCount.Length; i++)
        {
            if (soundingCount[i] > 0) send(0x80 | (i >> 7) | ((i & 0x7F) << 8));
            soundingCount[i] = 0;
        }
    }

    private int LimitTouch(int velocity)
    {
        const int untouched = 64;
        return MaxTouch >= 127 || velocity <= untouched ? velocity
            : untouched + (int)Math.Round((velocity - untouched) * (MaxTouch - untouched) / (127.0 - untouched));
    }

    // The computer and the player can sound the same note: only silence it when both are done.
    private void NoteOn(int ch, int note, int velocity)
    {
        if (note is < 0 or > 127) return;
        soundingCount[(ch << 7) | note]++;
        send(0x90 | ch | (note << 8) | (velocity << 16));
    }

    private void NoteOff(int ch, int note, int velocity)
    {
        if (note is < 0 or > 127) return;
        ref var count = ref soundingCount[(ch << 7) | note];
        if (count == 0 || --count > 0) return;
        send(0x80 | ch | (note << 8) | (velocity << 16));
    }
}
