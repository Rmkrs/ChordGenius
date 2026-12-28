using System.Runtime.InteropServices;

namespace ChordGenius.Core;

public static class WinMidi
{
    public static IReadOnlyList<string> Inputs()
    {
        var names = new List<string>();
        for (uint i = 0, n = midiInGetNumDevs(); i < n; i++)
            names.Add(midiInGetDevCapsW(i, out var caps, (uint)Marshal.SizeOf<InCaps>()) == 0 ? caps.Name : "");
        return names;
    }

    public static IReadOnlyList<string> Outputs()
    {
        var names = new List<string>();
        for (uint i = 0, n = midiOutGetNumDevs(); i < n; i++)
            names.Add(midiOutGetDevCapsW(i, out var caps, (uint)Marshal.SizeOf<OutCaps>()) == 0 ? caps.Name : "");
        return names;
    }

    internal static int IndexOf(IReadOnlyList<string> names, string name)
    {
        for (var i = 0; i < names.Count; i++)
            if (string.Equals(names[i], name, StringComparison.OrdinalIgnoreCase)) return i;
        throw new InvalidOperationException($"MIDI port '{name}' not found.");
    }

    internal static void Check(uint result, string what)
    {
        if (result != 0) throw new InvalidOperationException($"{what} failed (MMSYSERR {result}).");
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct InCaps
    {
        public ushort Mid, Pid;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        public uint Support;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct OutCaps
    {
        public ushort Mid, Pid;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        public ushort Technology, Voices, Notes, ChannelMask;
        public uint Support;
    }

    /// <summary>MIDIHDR: a SysEx buffer shared with Windows.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct Header
    {
        public nint Data;
        public int Length, Recorded;
        public nint User;
        public int Flags;
        public nint Next, Reserved;
        public int Offset;
        public nint R0, R1, R2, R3, R4, R5, R6, R7;
    }

    internal static readonly int HeaderSize = Marshal.SizeOf<Header>();

    /// <summary>One block of memory: the header followed by its data.</summary>
    internal static nint AllocateBuffer(int size)
    {
        var memory = Marshal.AllocHGlobal(HeaderSize + size);
        Marshal.StructureToPtr(new Header { Data = memory + HeaderSize, Length = size }, memory, false);
        return memory;
    }

    internal delegate void MidiInProc(nint handle, uint message, nint instance, nint param1, nint param2);

    [DllImport("winmm.dll")] private static extern uint midiInGetNumDevs();
    [DllImport("winmm.dll")] private static extern uint midiOutGetNumDevs();
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] private static extern uint midiInGetDevCapsW(nuint id, out InCaps caps, uint size);
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] private static extern uint midiOutGetDevCapsW(nuint id, out OutCaps caps, uint size);
    [DllImport("winmm.dll")] internal static extern uint midiInOpen(out nint handle, uint id, MidiInProc callback, nint instance, uint flags);
    [DllImport("winmm.dll")] internal static extern uint midiInStart(nint handle);
    [DllImport("winmm.dll")] internal static extern uint midiInReset(nint handle);
    [DllImport("winmm.dll")] internal static extern uint midiInClose(nint handle);
    [DllImport("winmm.dll")] internal static extern uint midiOutOpen(out nint handle, uint id, nint callback, nint instance, uint flags);
    [DllImport("winmm.dll")] internal static extern uint midiOutShortMsg(nint handle, uint message);
    [DllImport("winmm.dll")] internal static extern uint midiInPrepareHeader(nint handle, nint header, int size);
    [DllImport("winmm.dll")] internal static extern uint midiInUnprepareHeader(nint handle, nint header, int size);
    [DllImport("winmm.dll")] internal static extern uint midiInAddBuffer(nint handle, nint header, int size);
    [DllImport("winmm.dll")] internal static extern uint midiOutPrepareHeader(nint handle, nint header, int size);
    [DllImport("winmm.dll")] internal static extern uint midiOutUnprepareHeader(nint handle, nint header, int size);
    [DllImport("winmm.dll")] internal static extern uint midiOutLongMsg(nint handle, nint header, int size);
    [DllImport("winmm.dll")] internal static extern uint midiOutReset(nint handle);
    [DllImport("winmm.dll")] internal static extern uint midiOutClose(nint handle);
}

public sealed class MidiInput : IDisposable
{
    private readonly WinMidi.MidiInProc callback; // kept alive while the port is open
    private readonly List<nint> buffers = [];
    private nint handle;
    private volatile bool closing;

    /// <param name="name">Port name.</param>
    /// <param name="received">Called on a Windows MIDI thread; must return quickly.</param>
    /// <param name="sysEx">Complete SysEx messages, if wanted. Same thread, same rule.</param>
    public MidiInput(string name, Action<int> received, Action<byte[]>? sysEx = null)
    {
        const uint shortData = 0x3C3, longData = 0x3C4;
        callback = (_, message, _, data, _) =>
        {
            if (message == shortData) received((int)data & 0xFFFFFF);
            else if (message == longData && !closing)
            {
                var header = Marshal.PtrToStructure<WinMidi.Header>(data);
                if (header.Recorded > 0)
                {
                    var bytes = new byte[header.Recorded];
                    Marshal.Copy(header.Data, bytes, 0, bytes.Length);
                    sysEx?.Invoke(bytes);
                }
                WinMidi.midiInAddBuffer(handle, data, WinMidi.HeaderSize);
            }
        };
        WinMidi.Check(WinMidi.midiInOpen(out handle, (uint)WinMidi.IndexOf(WinMidi.Inputs(), name), callback, 0, 0x30000), $"Opening MIDI input '{name}'");
        for (var i = 0; sysEx is not null && i < 16; i++)
        {
            var buffer = WinMidi.AllocateBuffer(1024);
            buffers.Add(buffer);
            WinMidi.midiInPrepareHeader(handle, buffer, WinMidi.HeaderSize);
            WinMidi.midiInAddBuffer(handle, buffer, WinMidi.HeaderSize);
        }
        WinMidi.Check(WinMidi.midiInStart(handle), $"Starting MIDI input '{name}'");
        Name = name;
    }

    public string Name { get; }

    public void Dispose()
    {
        if (handle == 0) return;
        closing = true;
        WinMidi.midiInReset(handle);
        foreach (var buffer in buffers) WinMidi.midiInUnprepareHeader(handle, buffer, WinMidi.HeaderSize);
        WinMidi.midiInClose(handle);
        foreach (var buffer in buffers) Marshal.FreeHGlobal(buffer);
        buffers.Clear();
        handle = 0;
    }
}

public sealed class MidiOutput : IDisposable
{
    private nint handle;

    public MidiOutput(string name) =>
        WinMidi.Check(WinMidi.midiOutOpen(out handle, (uint)WinMidi.IndexOf(WinMidi.Outputs(), name), 0, 0, 0), $"Opening MIDI output '{name}'");

    /// <returns>False when the port is gone.</returns>
    public bool Send(int message) => handle != 0 && WinMidi.midiOutShortMsg(handle, (uint)message) == 0;

    public void SendSysEx(byte[] data)
    {
        const uint stillPlaying = 65;
        var buffer = WinMidi.AllocateBuffer(data.Length);
        Marshal.Copy(data, 0, buffer + WinMidi.HeaderSize, data.Length);
        WinMidi.midiOutPrepareHeader(handle, buffer, WinMidi.HeaderSize);
        var result = WinMidi.midiOutLongMsg(handle, buffer, WinMidi.HeaderSize);
        var free = false;
        for (var i = 0; i < 500 && !free; i++)
        {
            free = WinMidi.midiOutUnprepareHeader(handle, buffer, WinMidi.HeaderSize) != stillPlaying;
            if (!free) Thread.Sleep(1);
        }
        if (free) Marshal.FreeHGlobal(buffer); // otherwise Windows still owns it: better a small leak than a crash
        WinMidi.Check(result, "Sending SysEx");
    }

    public void Dispose()
    {
        if (handle == 0) return;
        WinMidi.midiOutReset(handle);
        WinMidi.midiOutClose(handle);
        handle = 0;
    }
}
