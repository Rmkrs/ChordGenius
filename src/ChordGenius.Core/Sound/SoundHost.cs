using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;

namespace ChordGenius.Core.Sound;

/// <summary>The inside of the sound program: commands come in as lines of text, news about how it goes leaves the same way.</summary>
public static class SoundHost
{
    /// <param name="link">Name of the shared memory for the notes.</param>
    public static void Run(string link)
    {
        const int newsEvery = 1000, restartPause = 3000;
        using var self = Process.GetCurrentProcess();
        self.PriorityClass = ProcessPriorityClass.High;
        using var ring = new NoteRing(link, create: false);
        using var voice = new NoteRing(SoundClient.VoiceOf(link), create: false);
        using var engine = new SoundEngine(mixer => { while (ring.TryRead(out var part, out var message)) mixer.Play(part, message); },
            (pitch, level) => voice.Write((SoundPart)(int)(level * SoundClient.LevelSteps), BitConverter.SingleToInt32Bits(pitch)));
        // The audio driver wants to be used from one thread only: this one
        using var work = new BlockingCollection<Action>();
        var driver = "";
        SoundStatus? told = null;

        engine.Changed += () => work.Add(() => { });
        var restarted = long.MinValue / 2;
        engine.RestartNeeded += () => work.Add(() =>
        {
            if (Environment.TickCount64 - restarted < restartPause) return;
            restarted = Environment.TickCount64;
            engine.Start(driver);
        });
        new Thread(() =>
        {
            while (Console.In.ReadLine() is { } line)
                if (JsonSerializer.Deserialize<SoundCommand>(line) is { } command) work.Add(() => Do(command));
            work.CompleteAdding(); // the windows are gone
        }) { IsBackground = true }.Start();

        while (!work.IsCompleted)
        {
            if (work.TryTake(out var action, newsEvery)) action();
            var status = engine.Status;
            if (status == told) continue;
            // Reading a sound file leaves a lot behind. Clean up now, rather than in the middle of a song.
            if (status.Loaded != (told?.Loaded ?? 0)) GC.Collect(2, GCCollectionMode.Forced, blocking: true);
            told = status;
            Console.Out.WriteLine(JsonSerializer.Serialize(status));
            Console.Out.Flush();
        }

        void Do(SoundCommand command)
        {
            switch (command.Kind)
            {
                case SoundCommandKind.Start:
                    driver = command.Text;
                    told = null; // always answer, also when nothing changes
                    engine.Start(driver);
                    break;
                case SoundCommandKind.Stop: engine.Stop(); break;
                case SoundCommandKind.Volume: engine.SetVolume(command.Part, command.Value); break;
                case SoundCommandKind.Instrument when command.Instrument is { } instrument: engine.SetInstrument(command.Part == SoundPart.Left, instrument); break;
                case SoundCommandKind.Microphone:
                    if (engine.Microphone == (int)command.Value) break;
                    engine.Microphone = (int)command.Value;
                    if (engine.Running) engine.Start(driver);
                    break;
                case SoundCommandKind.Band: engine.BandFile = command.Text; break;
            }
        }
    }
}
