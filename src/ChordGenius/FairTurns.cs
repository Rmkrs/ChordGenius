using System.Runtime.InteropServices;

namespace ChordGenius;

/// <summary>
/// Windows only repaints windows and runs timers when no other message is waiting. A window that asks for its next frame as soon as
/// one is done never leaves such a gap, so toolbars, menus and labels would keep showing old values. This gives them their turn.
/// </summary>
internal static partial class FairTurns
{
    private const uint Paint = 0x000F, Timer = 0x0113, Remove = 1;
    /// <summary>Something that keeps asking for attention must not stop the frames either.</summary>
    private const int Most = 16;

    /// <summary>Call between two frames, on the UI thread.</summary>
    public static void Give()
    {
        foreach (var kind in new ReadOnlySpan<uint>([Paint, Timer]))
            for (var i = 0; i < Most && PeekMessageW(out var message, 0, kind, kind, Remove); i++) DispatchMessageW(message);
    }

    /// <summary>Asks for a message to come back after everything that is already waiting. Unlike BeginInvoke, which also runs what is added while it runs.</summary>
    public static void Later(IWin32Window window, int kind) => PostMessageW(window.Handle, (uint)kind, 0, 0);

    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        public nint Window;
        public uint Kind;
        public nint W, L;
        public uint Time;
        public int X, Y;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PeekMessageW(out Message message, nint window, uint first, uint last, uint remove);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessageW(nint window, uint kind, nint w, nint l);

    [LibraryImport("user32.dll")]
    private static partial nint DispatchMessageW(in Message message);
}
