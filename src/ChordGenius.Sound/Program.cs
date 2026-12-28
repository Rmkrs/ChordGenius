using ChordGenius.Core.Sound;

namespace ChordGenius.SoundProgram;

/// <summary>
/// Makes the sound for ChordGenius, which starts and stops it. A program of its own, because .NET stops all threads of a program
/// while it cleans up memory. The windows need that regularly and it takes longer than a block of sound lasts; this one hardly ever does.
/// </summary>
internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Length == 1) SoundHost.Run(args[0]);
    }
}
