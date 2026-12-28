using System.Collections.Concurrent;
using System.Diagnostics;

namespace ChordGenius.Core;

/// <summary>Reads a keyboard, runs the router on one dedicated high-priority thread and writes to an output port.</summary>
public sealed class ChordService : IDisposable
{
    private readonly ConcurrentQueue<(int Message, long Ticks)> messages = new();
    private readonly ConcurrentQueue<Action<MidiRouter>> commands = new();
    private readonly AutoResetEvent signal = new(false);
    private readonly HighResolutionTimer timer = new();
    private readonly Thread worker;
    // Not real MIDI messages: the keyboard changed octave, and Ticks holds the new one
    private const int OctaveByButton = -1, OctaveByUs = -2;
    private double recentringSince = double.MinValue / 2;
    private double lastNote;
    private MidiOutput? roli;
    private volatile bool stopping;
    private volatile bool outputFailed;
    private MidiInput? input;
    private MidiOutput? output;
    private Action<int>? ownSound;

    public ChordService()
    {
        Router = new MidiRouter(message =>
        {
            if (ownSound is { } own) own(message);
            else if (output?.Send(message) == false) outputFailed = true;
        });
        Router.Chords.ChordChanged += chord =>
        {
            ChordChanged?.Invoke(chord);
            if (chord is null) ChordPlayed?.Invoke(null, Now);
        };
        Router.Chords.Struck += chord => ChordPlayed?.Invoke(chord, Now);
        Router.KeyChanged += (key, down, left) => KeyChanged?.Invoke(key, down, left, Now);
        Router.Played += message => Played?.Invoke(message, Now);
        worker = new Thread(Run) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "MIDI" };
        worker.Start();
    }

    private MidiRouter Router { get; }
    /// <summary>Raised on the MIDI thread.</summary>
    public event Action<Chord?>? ChordChanged;
    /// <summary>A chord was struck, or released (null), and when. Raised on the MIDI thread.</summary>
    public event Action<Chord?, double>? ChordPlayed;
    /// <summary>Key, down, left-hand side, and when. Raised on the MIDI thread, after the note has been sent.</summary>
    public event Action<int, bool, bool, double>? KeyChanged;
    /// <summary>A MIDI message that the player caused, and when. Raised on the MIDI thread, after it has been sent.</summary>
    public event Action<int, double>? Played;
    /// <summary>The clock used for all times here, in milliseconds.</summary>
    public double Now => ToMs(Stopwatch.GetTimestamp());
    public string? InputName => input?.Name;
    public bool OutputOpen => output is not null && !outputFailed;

    /// <summary>Runs on the MIDI thread, so settings never change halfway through a note.</summary>
    public void Configure(Action<MidiRouter> change)
    {
        commands.Enqueue(change);
        signal.Set();
    }

    public void OpenInput(string name)
    {
        CloseInput();
        Configure(router => router.KeyboardChanged(MidiRouter.IsChannelPerKeyKeyboard(name)));
        input = new MidiInput(name, message => { messages.Enqueue((message, Stopwatch.GetTimestamp())); signal.Set(); },
            RoliLights.Supports(name) ? ReadRoli : null);
        if (RoliLights.Supports(name)) roli = new MidiOutput(name);
    }

    /// <summary>The player moved the sound of the right hand with the octave buttons of a Roli. Raised on the MIDI thread.</summary>
    public event Action<int>? RightOctaveChanged;
    /// <summary>One of the other buttons of a Roli was pressed. Raised on a Windows MIDI thread.</summary>
    public event Action<int>? RoliButton;
    public const int RoliPrevious = 3, RoliNext = 4; // < and >

    /// <summary>What to add to a key to get the note the keyboard itself uses for it.</summary>
    public int KeyboardShift => Router.KeyboardShift;

    private void ReadRoli(byte[] data)
    {
        foreach (var news in RoliPacket.Read(data))
        {
            if (news.Kind == RoliNewsKind.ButtonDown) RoliButton?.Invoke(news.Id);
            else if (news.Id == RoliLights.Octave && news.Kind is (RoliNewsKind.Changed or RoliNewsKind.Answer))
                QueueOctave(news.Value - RoliLights.NormalOctave, byButton: news.Kind == RoliNewsKind.Changed && !(Recentring && news.Value == RoliLights.NormalOctave));
        }
    }

    // Goes into the same queue as the notes, so it takes effect exactly between the right two notes
    private void QueueOctave(int octaves, bool byButton)
    {
        messages.Enqueue((byButton ? OctaveByButton : OctaveByUs, octaves));
        signal.Set();
    }

    /// <summary>Puts a Roli back in its normal octave, when nothing is known about it yet.</summary>
    /// <returns>How many semitones that moved the keys, 0 if nothing changed.</returns>
    public int ResetRoliOctave()
    {
        if (InputName is not { } name || !RoliLights.Supports(name)) return 0;
        BeginRecentring();
        using var lights = new RoliLights(name);
        return lights.ResetOctave() ?? 0; // its answers reach us through ReadRoli
    }

    /// <summary>
    /// After the octave buttons, quietly puts the Roli itself back to normal at a moment that nothing is being played. The
    /// sound stays where the player put it. Without this it would run out of octaves: above the highest MIDI note it sends
    /// that highest note for every key.
    /// </summary>
    /// <returns>When to look again, in ms; null if there is nothing to do.</returns>
    private double? RecentreRoli(double now)
    {
        const double quiet = 300, retry = 1000;
        const int outOfRange = 48;
        if (Router.KeyboardShift == 0 || roli is not { } keyboard) return null;
        var due = Math.Abs(Router.KeyboardShift) >= outOfRange ? now : Router.KeysHeld ? now + quiet : lastNote + quiet;
        due = Math.Max(due, recentringSince + retry);
        if (due > now) return due;
        BeginRecentring();
        Task.Run(() =>
        {
            try
            {
                keyboard.SendSysEx(RoliPacket.Set(RoliLights.Octave, RoliLights.NormalOctave));
                // The answer arrives among the notes, exactly where the change took place
                keyboard.SendSysEx(RoliPacket.Request(RoliLights.Octave));
            }
            catch (InvalidOperationException) { } // unplugged; tried again later if it comes back
        });
        return now + retry;
    }

    // The keyboard may report our own change the way it reports its buttons
    private void BeginRecentring() => recentringSince = Now;
    private bool Recentring => Now - recentringSince < 300;

    public void CloseInput()
    {
        input?.Dispose();
        input = null;
        var old = roli;
        roli = null;
        old?.Dispose();
        Configure(router => router.Silence());
    }

    /// <summary>Sends everything here instead of to the MIDI output; null goes back to that. Must not wait: it runs on the MIDI thread.</summary>
    public void SendTo(Action<int>? receiver) => Configure(router =>
    {
        if (receiver == ownSound) return;
        router.Silence();
        ownSound = receiver;
    });

    public void OpenOutput(string name)
    {
        var opened = new MidiOutput(name);
        Configure(_ => { output?.Dispose(); output = opened; outputFailed = false; });
    }

    public void Dispose()
    {
        if (stopping) return;
        input?.Dispose();
        roli?.Dispose();
        roli = null;
        Configure(router => router.Silence());
        stopping = true;
        signal.Set();
        worker.Join(1000);
        output?.Dispose();
        timer.Dispose();
        signal.Dispose();
    }

    private void Run()
    {
        WaitHandle[] waits = [signal, timer];
        while (true)
        {
            while (commands.TryDequeue(out var command)) command(Router);
            while (messages.TryDequeue(out var m))
            {
                if (m.Message >= 0)
                {
                    lastNote = ToMs(m.Ticks);
                    Router.Handle(m.Message, lastNote);
                    continue;
                }
                Router.KeyboardOctaveMoved((int)m.Ticks, m.Message == OctaveByButton);
                if (m.Message == OctaveByButton) RightOctaveChanged?.Invoke(Router.RightOctave);
            }
            Router.Chords.Tick(ToMs(Stopwatch.GetTimestamp()));
            if (stopping && commands.IsEmpty) return;

            var recentre = RecentreRoli(Now);
            var deadline = Math.Min(Router.Chords.NextDeadline ?? double.MaxValue, recentre ?? double.MaxValue);
            if (deadline < double.MaxValue)
            {
                timer.Start(Math.Max(0.05, deadline - Now));
                WaitHandle.WaitAny(waits);
            }
            else signal.WaitOne();
        }
    }

    private static double ToMs(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
}
