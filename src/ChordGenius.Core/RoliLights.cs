using System.Collections.Concurrent;

namespace ChordGenius.Core;

/// <summary>
/// Reads and changes the light settings of a ROLI Piano over SysEx. Message layout from ROLI's own
/// github.com/WeAreROLI/roli_blocks_basics (ISC); setting numbers confirmed for the Piano 49 by
/// github.com/ehsuun/ROLI-for-Live and github.com/demixme/GRAB. Nothing is installed on the keyboard.
/// </summary>
public sealed class RoliLights(string portName) : IDisposable
{
    public const int KeyColour = 34, RootColour = 35, Brightness = 36;
    public const int Octave = 4;
    /// <summary>The leftmost key is C2 (36).</summary>
    public const int NormalOctave = -1;
    private const int Transpose = 5;
    private const int Modes = 4;
    private const int UserScheme = 1; // the only colour scheme that uses KeyColour and RootColour

    private readonly MidiOutput output = new(portName);

    public static bool Supports(string keyboard) => keyboard.StartsWith("ROLI Piano", StringComparison.OrdinalIgnoreCase);

    /// <summary>The keyboard has four playing modes, each with its own colour scheme.</summary>
    private static int SchemeItem(int mode) => 100 + 7 * mode;

    /// <summary>Everything a <see cref="Look"/> may change.</summary>
    public static IReadOnlyList<int> Items { get; } =
        [KeyColour, RootColour, Brightness, .. Enumerable.Range(0, Modes).Select(SchemeItem)];

    /// <summary>Current settings; items the keyboard did not answer for are missing.</summary>
    public Dictionary<int, int> Read(IEnumerable<int> items)
    {
        var answers = new ConcurrentDictionary<int, int>();
        using var changed = new AutoResetEvent(false);
        using var input = new MidiInput(portName, _ => { }, data =>
        {
            foreach (var news in RoliPacket.Read(data).Where(n => n.Kind is RoliNewsKind.Answer or RoliNewsKind.Changed)) answers[news.Id] = news.Value;
            changed.Set();
        });
        var wanted = items.ToHashSet();
        for (var attempt = 0; attempt < 3 && !wanted.All(answers.ContainsKey); attempt++)
        {
            foreach (var item in wanted.Where(i => !answers.ContainsKey(i)))
            {
                output.SendSysEx(RoliPacket.Request(item));
                Thread.Sleep(10);
            }
            var until = Environment.TickCount64 + 400;
            while (!wanted.All(answers.ContainsKey) && Environment.TickCount64 < until) changed.WaitOne(50);
        }
        return answers.Where(a => wanted.Contains(a.Key)).ToDictionary();
    }

    /// <summary>Writes only what differs: the keyboard remembers its settings, also when it is switched off.</summary>
    /// <returns>True when the keyboard confirms it now has all these settings.</returns>
    public bool Apply(IReadOnlyDictionary<int, int> wanted)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var current = Read(wanted.Keys);
            var different = wanted.Where(w => !current.TryGetValue(w.Key, out var value) || value != w.Value).ToList();
            if (different.Count == 0) return true;
            if (current.Count == 0) continue;
            foreach (var (item, value) in different)
            {
                output.SendSysEx(RoliPacket.Set(item, value));
                Thread.Sleep(10);
            }
            Thread.Sleep(100);
        }
        return false;
    }

    /// <summary>
    /// Undoes the octave (- and +) and transpose buttons, so that the keys match what is on the screen.
    /// </summary>
    /// <returns>How many semitones every key moved up because of it, or null when the keyboard did not answer.</returns>
    public int? ResetOctave()
    {
        var current = Read([Octave, Transpose]);
        if (current.Count < 2) return null;
        var moved = (NormalOctave - current[Octave]) * 12 - current[Transpose];
        if (moved == 0) return 0;
        return Apply(new Dictionary<int, int> { [Octave] = NormalOctave, [Transpose] = 0 }) ? moved : null;
    }

    /// <param name="keys">Colour of the keys as 0xRRGGBB, 0 = dark.</param>
    /// <param name="roots">Colour of the root keys (all C's by default).</param>
    /// <param name="brightness">0-100, for everything including pressed keys.</param>
    public static Dictionary<int, int> Look(int keys, int roots, int brightness)
    {
        static int Opaque(int rgb) => unchecked((int)0xFF000000) | rgb;
        var settings = Enumerable.Range(0, Modes).ToDictionary(SchemeItem, _ => UserScheme);
        settings[KeyColour] = Opaque(keys);
        settings[RootColour] = Opaque(roots);
        settings[Brightness] = brightness;
        return settings;
    }

    public void Dispose() => output.Dispose();
}

public enum RoliNewsKind
{
    /// <summary>The value of a setting, because someone asked.</summary>
    Answer,
    /// <summary>A setting was changed on the keyboard itself, for example with its octave buttons.</summary>
    Changed,
    ButtonDown,
    ButtonUp,
}

/// <param name="Id">Number of the setting or the button.</param>
public readonly record struct RoliNews(RoliNewsKind Kind, int Id, int Value);

/// <summary>ROLI's packet format: values as one bit stream, least significant bit first, 7 bits per MIDI byte.</summary>
public static class RoliPacket
{
    private static readonly byte[] Header = [0xF0, 0x00, 0x21, 0x10, 0x77];
    private const int ToConfig = 0x10, FromConfig = 0x18, FromAck = 0x02, ButtonDown = 0x20, ButtonUp = 0x21;
    private const int FirstTouch = 0x10, FirstTouchWithSpeed = 0x13, LastTouch = 0x15;
    private const int SetCommand = 0, RequestCommand = 1, UpdateCommand = 4;

    public static byte[] Set(int item, int value) => Build((ToConfig, 7), (SetCommand, 4), (item, 8), ((uint)value, 32));
    public static byte[] Request(int item) => Build((ToConfig, 7), (RequestCommand, 4), (0, 32), (item, 8));

    /// <summary>Settings and buttons reported in a packet from the keyboard; nothing for any other message.</summary>
    public static IEnumerable<RoliNews> Read(byte[] data)
    {
        const int start = 6, deviceBit = 0x40;
        if (data.Length < 14 || !data.AsSpan(0, 5).SequenceEqual(Header) || (data[5] & deviceBit) == 0) yield break;
        var payload = data[start..^2];
        if (Checksum(payload) != data[^2]) yield break;

        var position = 32; // skip the timestamp
        int Left() => payload.Length * 7 - position;
        uint Take(int bits)
        {
            uint value = 0;
            for (var i = 0; i < bits; i++, position++)
                value |= (uint)((payload[position / 7] >> (position % 7)) & 1) << i;
            return value;
        }
        while (Left() >= 7)
        {
            var type = Take(7);
            var skip = type switch
            {
                FromAck => 10,
                >= FirstTouch and < FirstTouchWithSpeed => 42,
                >= FirstTouchWithSpeed and <= LastTouch => 66,
                _ => 0,
            };
            if (skip > 0)
            {
                if (Left() < skip) yield break;
                position += skip;
            }
            else if (type is ButtonDown or ButtonUp && Left() >= 17)
            {
                position += 5; // time
                yield return new RoliNews(type == ButtonDown ? RoliNewsKind.ButtonDown : RoliNewsKind.ButtonUp, (int)Take(12), 0);
            }
            else if (type == FromConfig && Left() >= 4)
            {
                var command = Take(4);
                var bits = command == UpdateCommand ? 8 + 96 : command == SetCommand ? 8 + 32 : int.MaxValue;
                if (Left() < bits) yield break;
                yield return new RoliNews(command == SetCommand ? RoliNewsKind.Changed : RoliNewsKind.Answer, (int)Take(8), (int)Take(32));
                if (command == UpdateCommand) { Take(32); Take(32); } // minimum and maximum
            }
            else yield break;
        }
    }

    private static byte[] Build(params (long Value, int Bits)[] fields)
    {
        var payload = new byte[(fields.Sum(f => f.Bits) + 6) / 7];
        var position = 0;
        foreach (var (value, bits) in fields)
            for (var i = 0; i < bits; i++, position++)
                payload[position / 7] |= (byte)(((value >> i) & 1) << (position % 7));
        return [.. Header, 0, .. payload, Checksum(payload), 0xF7];
    }

    private static byte Checksum(byte[] payload)
    {
        var sum = payload.Length & 0xFF;
        foreach (var b in payload) sum = (sum + sum * 2 + b) & 0xFF;
        return (byte)(sum & 0x7F);
    }
}
