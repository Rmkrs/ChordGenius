using System.Collections.Concurrent;
using ChordGenius.Core;
using ChordGenius.Core.Practice;

namespace ChordGenius.Practice;

/// <summary>
/// Runs a <see cref="PracticeSession"/> on its own thread and connects it to the outside: keys in, sound and key lights out.
/// The own thread keeps the music steady while the window is busy or minimised.
/// </summary>
internal sealed class PracticePlayer : IDisposable
{
    private const string BackingSynth = "Microsoft GS Wavetable Synth";
    private readonly ChordService service;
    private readonly Core.Sound.SoundClient engine;
    private readonly Lock sync = new();
    private readonly Thread thread;
    private readonly HighResolutionTimer timer = new();
    private readonly HashSet<int> lit = [];
    private readonly ConcurrentQueue<Action<PracticeSession>> played = new();
    private volatile bool stopping;
    private PracticeSession? session;
    private MidiOutput? lights;
    private string? lightsName;
    private MidiOutput? backing;

    public PracticePlayer(ChordService service, Core.Sound.SoundClient engine)
    {
        this.engine = engine;
        this.service = service;
        service.KeyChanged += OnKey;
        service.ChordPlayed += OnChord;
        service.Played += OnSound;
        thread = new Thread(Run) { IsBackground = true, Priority = ThreadPriority.AboveNormal, Name = "Practice" };
        thread.Start();
    }

    public bool LightsOn { get; set; } = true;
    /// <summary>Judges the voice in Sing mode. Use it only inside <see cref="With(Action{PracticeSession, double})"/>.</summary>
    public SingJudge? Judge { get; private set; }
    private bool sungTold;
    /// <summary>A song was sung from beginning to end: points, percentage and every note. Raised on the practice thread.</summary>
    public event Action<int, double, List<SungMark>, VoiceLine>? SungFinished;

    public void SetJudge(SingJudge? judge)
    {
        lock (sync) (Judge, sungTold) = (judge, false);
    }

    /// <summary>What reaches us was sung a moment ago, to music that was sent out a moment before that.</summary>
    private void Listen(PracticeSession singing)
    {
        const double detector = 0.018;
        var delay = (detector + 2 * engine.DelayMs / 1000) * singing.Pace;
        while (engine.TryHear(out var pitch, out var level)) Judge?.Hear(singing.Position - delay, pitch, level);
        if (!singing.Finished) sungTold = false;
        else if (!sungTold && Judge is { WholeSong: true } judge && singing.Mode == PracticeMode.Sing)
        {
            sungTold = true;
            SungFinished?.Invoke(judge.Points, judge.Percent, judge.Marks(), new VoiceLine([.. judge.Line.At], [.. judge.Line.Pitch], [.. judge.Line.Level]));
        }
    }
    public string? BackingProblem { get; private set; }

    /// <summary>Everything that touches the session goes through here.</summary>
    public T? With<T>(Func<PracticeSession, double, T> use)
    {
        lock (sync) return session is null ? default : use(session, service.Now);
    }

    public void With(Action<PracticeSession, double> use)
    {
        lock (sync) if (session is not null) use(session, service.Now);
    }

    /// <summary>A round in Play mode is complete. Can come from any thread, so do nothing slow.</summary>
    public event Action<Take>? TakeFinished;

    /// <summary>One time through a loop is done. Can come from any thread too.</summary>
    public event Action<LoopRound>? LoopDone;

    public void Open(Arrangement arrangement, Take? replay = null)
    {
        lock (sync)
        {
            session?.Silence();
            var next = new PracticeSession(arrangement, Play);
            if (session is { } old)
            {
                next.Speed = old.Speed;
                next.BackingOn = old.BackingOn;
                next.BackingLead = old.BackingLead;
                next.Configure(old.Mode, old.RightIsMine, old.LeftIsMine);
                next.Restart();
            }
            next.LoopDone += round => LoopDone?.Invoke(round);
            next.TakeFinished += take => TakeFinished?.Invoke(take);
            next.PlayRecorded = message => service.Configure(router => router.PlayAgain(message));
            if (replay is not null) next.StartReplay(replay);
            session = next;
            SendPrograms();
        }
        service.Configure(router => router.Split = arrangement.Split);
    }

    public void SetBacking(bool on, bool metronome)
    {
        lock (sync)
        {
            BackingProblem = null;
            if (engine.HasBand)
            {
                // Our own band is quicker and sounds better than the synthesizer of Windows
                backing?.Dispose();
                backing = null;
                SendPrograms();
            }
            else if ((on || metronome) && backing is null) OpenSynth();
            var ready = engine.HasBand || backing is not null;
            if (session is null) return;
            session.BackingOn = on && ready;
            session.MetronomeOn = metronome && ready;
            if (!on) session.Silence();
        }
    }

    private void OpenSynth()
    {
        BackingProblem = null;
        try { backing = new MidiOutput(BackingSynth); }
        catch (InvalidOperationException e) { BackingProblem = e.Message; }
        SendPrograms();
    }

    private long lastReopened = long.MinValue / 2;

    /// <summary>The synthesizer can disappear, for example when the Windows MIDI service restarts: open it again.</summary>
    private void SendToSynth(int message)
    {
        if (engine.HasBand)
        {
            engine.PlayBand(message);
            return;
        }
        if (backing is null || backing.Send(message)) return;
        const int pause = 3000;
        if (Environment.TickCount64 - lastReopened < pause) return;
        lastReopened = Environment.TickCount64;
        backing.Dispose();
        backing = null;
        OpenSynth();
        backing?.Send(message);
    }

    public void Dispose()
    {
        service.KeyChanged -= OnKey;
        service.ChordPlayed -= OnChord;
        service.Played -= OnSound;
        stopping = true;
        thread.Join(1000);
        lock (sync)
        {
            session?.Silence();
            session = null;
            ShowLights([]);
            lights?.Dispose();
            backing?.Dispose();
        }
        timer.Dispose();
    }

    // These run on the MIDI thread, which must never wait for a picture being drawn: that would delay the sound
    private void OnKey(int key, bool down, bool left, double now) => played.Enqueue(s => s.Key(key, down, left, now));
    private void OnChord(Chord? chord, double now) => played.Enqueue(s => s.ChordPlayed(chord, now));

    private void OnSound(int message, double now) => played.Enqueue(s => s.Sounded(message, now));

    private void Run()
    {
        while (!stopping)
        {
            lock (sync)
            {
                if (session is null) played.Clear();
                else
                {
                    while (played.TryDequeue(out var key)) key(session);
                    session.Update(service.Now);
                    Listen(session);
                    ShowLights(LightsOn ? session.Lights() : []);
                }
            }
            timer.Start(2);
            timer.WaitOne();
        }
    }

    private void Play(Sound sound)
    {
        if (sound.Channel == Sound.Metronome)
        {
            var click = (sound.On ? 0x90 : 0x80) | SongTrack.DrumChannel | (sound.Pitch << 8) | (sound.Velocity << 16);
            if (engine.HasBand) engine.PlayClick(click); else SendToSynth(click);
        }
        else if (sound.Channel < 0) service.Configure(router => router.PlayExtra(sound.On, sound.Channel == Sound.LeftHand, sound.Pitch, sound.Velocity));
        else SendToSynth((sound.On ? 0x90 : 0x80) | sound.Channel | (sound.Pitch << 8) | (sound.Velocity << 16));
    }

    private void SendPrograms()
    {
        if (session is null) return;
        engine.BandGain = BandLevel.Gain(session.Arrangement.Backing);
        foreach (var track in session.Arrangement.Backing)
        {
            const int volume = 7;
            // In the synthesizer of Windows the metronome is one of the drums
            if (track.IsDrums && !engine.HasBand) continue;
            if (!track.IsDrums) SendToSynth(0xC0 | track.Channel | (track.Program << 8));
            SendToSynth(0xB0 | track.Channel | (volume << 8) | (track.Volume << 16));
        }
    }

    /// <summary>The Roli lights a key white for every note it receives on channel 1. It never sends on that channel itself.</summary>
    private void ShowLights(HashSet<int> wanted)
    {
        var keyboard = service.InputName;
        if (keyboard != lightsName)
        {
            lights?.Dispose();
            lights = null;
            lit.Clear();
            lightsName = keyboard;
            if (keyboard is not null && RoliLights.Supports(keyboard))
            {
                try { lights = new MidiOutput(keyboard); }
                catch (InvalidOperationException) { lights = null; } // the lights are a bonus, the window still works
            }
        }
        if (lights is null) return;
        // The Roli knows its keys by their note, and that changes with its octave buttons
        var shift = service.KeyboardShift;
        var notes = wanted.Select(key => key + shift).Where(note => note is >= 0 and < 128).ToHashSet();
        foreach (var note in lit.Except(notes).ToList()) { lights.Send(0x80 | (note << 8)); lit.Remove(note); }
        foreach (var note in notes) if (lit.Add(note)) lights.Send(0x90 | (note << 8) | (127 << 16));
    }
}
