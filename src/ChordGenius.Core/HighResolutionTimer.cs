using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace ChordGenius.Core;

/// <summary>Normal waits are rounded to Windows' 15.6 ms clock tick, which would be audible here.</summary>
public sealed class HighResolutionTimer : WaitHandle
{
    public HighResolutionTimer()
    {
        const uint highResolution = 0x2, allAccess = 0x1F0003;
        var handle = CreateWaitableTimerExW(0, 0, highResolution, allAccess);
        if (handle == 0) throw new Win32Exception();
        SafeWaitHandle = new SafeWaitHandle(handle, ownsHandle: true);
    }

    public void Start(double ms)
    {
        var due = -(long)(ms * 10_000);
        if (!SetWaitableTimer(SafeWaitHandle, ref due, 0, 0, 0, false)) throw new Win32Exception();
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint CreateWaitableTimerExW(nint attributes, nint name, uint flags, uint access);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWaitableTimer(SafeWaitHandle timer, ref long due, int period, nint routine, nint argument, [MarshalAs(UnmanagedType.Bool)] bool resume);
}
