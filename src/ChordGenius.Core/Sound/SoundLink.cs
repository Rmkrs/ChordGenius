using System.IO.MemoryMappedFiles;

namespace ChordGenius.Core.Sound;

/// <summary>Notes on their way from the windows to the sound program, in memory that both can see. Nobody ever waits for the other.</summary>
internal sealed class NoteRing : IDisposable
{
    private const int Capacity = 4096, ItemsAt = 64;
    private readonly MemoryMappedFile file;
    private readonly MemoryMappedViewAccessor memory;
    private readonly Lock writing = new();
    private long read;

    public NoteRing(string name, bool create)
    {
        const int size = ItemsAt + Capacity * sizeof(long);
        file = create ? MemoryMappedFile.CreateNew(name, size) : MemoryMappedFile.OpenExisting(name);
        memory = file.CreateViewAccessor(0, size);
        read = memory.ReadInt64(0);
    }

    public void Write(SoundPart part, int message)
    {
        lock (writing)
        {
            var at = memory.ReadInt64(0);
            memory.Write(ItemsAt + at % Capacity * sizeof(long), ((long)part << 32) | (uint)message);
            Thread.MemoryBarrier(); // first the note, then the news that it is there
            memory.Write(0, at + 1);
        }
    }

    public bool TryRead(out SoundPart part, out int message)
    {
        (part, message) = (default, 0);
        var written = memory.ReadInt64(0);
        Thread.MemoryBarrier();
        if (read >= written) return false;
        if (written - read > Capacity) read = written - Capacity;
        var item = memory.ReadInt64(ItemsAt + read++ % Capacity * sizeof(long));
        (part, message) = ((SoundPart)(item >> 32), (int)item);
        return true;
    }

    public void Dispose()
    {
        memory.Dispose();
        file.Dispose();
    }
}

internal enum SoundCommandKind { Start, Stop, Volume, Instrument, Band, Microphone }

internal sealed record SoundCommand(SoundCommandKind Kind, SoundPart Part = default, double Value = 0, string Text = "", Instrument? Instrument = null);

/// <param name="Loaded">Counts the sounds that were made ready.</param>
/// <param name="Inputs">The names of the inputs of the audio interface, one on each line.</param>
/// <param name="Listening">The microphone is on.</param>
internal sealed record SoundStatus(bool Running, string? Problem, string Driver, double DelayMs, int Late, double SlowestMs, double LongestGapMs, int Loaded, string Inputs = "", bool Listening = false);
