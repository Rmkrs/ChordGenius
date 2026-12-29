namespace ChordGenius.Core.Practice;

public enum PracticeMode
{
    /// <summary>Waits until the right key is pressed.</summary>
    Learn,
    /// <summary>Keeps going; a miss costs you the points of your current streak.</summary>
    Play,
    /// <summary>The computer plays everything.</summary>
    Listen,
    /// <summary>The computer plays everything but the melody: that is for the voice. See <see cref="SingJudge"/>.</summary>
    Sing,
}

/// <param name="Channel">One of the player's own hands, or a channel of the backing band.</param>
public readonly record struct Sound(bool On, int Pitch, int Velocity, int Channel)
{
    public const int RightHand = -1, LeftHand = -2, Metronome = -3;
}

/// <summary>
/// The rules of practising: moves through the song and judges what is played. Knows nothing about windows or MIDI ports.
/// Call everything under one lock; times are in milliseconds, positions in seconds of the song.
/// </summary>
public sealed class PracticeSession
{
    /// <summary>All of these in real seconds, whatever the speed.</summary>
    public const double EarlyWhenLearning = 0.30, FreezeAfter = 0.12, EarlyWhenPlaying = 0.30, LateWhenPlaying = 0.25, Perfect = 0.08, LightAhead = 0.60, CountIn = 2.5;
    private const double SameKeyGap = 0.08;
    /// <summary>Points at normal speed. Everything counts in time of the song and is then multiplied by the speed, so slower never pays more.</summary>
    private const double PerfectPoints = 100, GoodPoints = 60, HoldPointsPerSecond = 100;
    /// <summary>Notes shorter than this (seconds of the song) are over before holding them means anything.</summary>
    public const double WorthHolding = 0.35;
    /// <summary>Letting go this much early (real seconds) still counts as held to the end: the finger is needed for the next note.</summary>
    private const double LetGoEarly = 0.20;

    private readonly Action<Sound> play;
    private readonly List<(double End, Sound Off)> sounding = [];
    private readonly List<(SongNote Note, int Channel)> backing;
    private readonly List<(double At, bool First)> clicks;
    private int nextClick;
    private readonly HashSet<int> pressed = [];
    private double? lastUpdate;
    private int nextBacking;
    private int firstWaiting;
    private Chord? heldChord;
    private double freezeDelay;
    private readonly List<Target> holding = [];
    private double points, bestPoints, holdPoints;
    private double totalLate;
    private double speed = 1, startSpeed = 1;
    private int lastMiss = -1;

    private readonly List<TakeEvent> recorded = [];
    private readonly List<CurvePoint> curve = [];
    private bool fromTheStart, speedChanged;
    private int nextEvent;
    private bool muted;
    private readonly HashSet<int> replaySounding = [];
    private bool replayPedal;

    public PracticeSession(Arrangement arrangement, Action<Sound> play)
    {
        Arrangement = arrangement;
        this.play = play;
        backing = arrangement.Backing.SelectMany(t => t.Notes.Select(n => (n, t.Channel))).OrderBy(n => n.n.Start).ToList();
        clicks = Clicks(arrangement.Song);
        Restart();
    }

    /// <summary>Every beat of the song, and some before it to count in.</summary>
    private static List<(double At, bool First)> Clicks(Song song)
    {
        var beats = song.Beats.Order().ToList();
        if (beats.Count < 2 || beats[1] - beats[0] < 0.05) return [];
        bool First(double at) => song.Bars.Any(b => Math.Abs(b - at) < 0.01);
        const double longest = CountIn * 2;
        var length = beats[1] - beats[0];
        var inBar = song.Bars.Count > 1 ? Math.Max(1, (int)Math.Round((song.Bars[1] - song.Bars[0]) / length)) : 4;
        var before = Enumerable.Range(1, (int)(longest / length)).Select(i => (beats[0] - i * length, First(beats[0]) && i % inBar == 0)).Reverse();
        return [.. before, .. beats.Select(b => (b, First(b)))];
    }

    public Arrangement Arrangement { get; }
    public PracticeMode Mode { get; private set; } = PracticeMode.Learn;
    /// <summary>1 = as written.</summary>
    public double Speed
    {
        get => speed;
        set
        {
            if (value == speed) return;
            var waitingToStart = Paused && fromTheStart && Position <= -CountIn * speed + 0.001;
            speed = value;
            if (waitingToStart) { Restart(); return; }
            speedChanged = true;
            Record(TakeEvent.SpeedChanged(Position, value));
        }
    }

    /// <summary>The take being played back; null when the player is playing.</summary>
    public Take? Replay { get; private set; }
    /// <summary>How fast a replay runs. Has no influence on the points: those are judged at the speed of back then.</summary>
    public double ReplayPace { get; set; } = 1;
    public double Pace => Replay is null ? Speed : ReplayPace;
    /// <summary>Receives the MIDI messages of a replay, exactly as they were played.</summary>
    public Action<int>? PlayRecorded { get; set; }
    /// <summary>The piece that is being repeated; null = the whole song.</summary>
    public LoopRange? Loop { get; private set; }
    /// <summary>Which time through the loop this is, from 1.</summary>
    public int LoopNumber { get; private set; }
    public LoopRound? LastRound { get; private set; }
    /// <summary>Raised at the end of every time through the loop.</summary>
    public event Action<LoopRound>? LoopDone;
    /// <summary>The piece went well at full speed. Playing on repeats it once more.</summary>
    public bool LoopMastered { get; private set; }
    private int waits;

    /// <summary>Starts repeating a piece, or stops with null. The speed changes by itself: up after a clean round, down when a lot goes wrong.</summary>
    public void SetLoop(LoopRange? loop, double speed)
    {
        if (Replay is not null) return;
        var back = Loop?.From ?? 0;
        Loop = loop;
        LoopNumber = 1;
        LoopMastered = false;
        LastRound = null;
        this.speed = speed;
        Seek(loop is null && back > 0 ? back - 0.02 : -CountIn * speed);
    }

    /// <summary>About a bar to get ready, but never so long that it gets boring.</summary>
    private double LoopStart(LoopRange loop)
    {
        var bars = Arrangement.Song.Bars;
        var bar = bars.Count > 1 ? bars[1] - bars[0] : 2;
        return loop.From - Math.Clamp(bar, 1.5 * Speed, 3 * Speed);
    }

    private void EndLoopRound()
    {
        const double step = 0.1, slowest = 0.4, fullSpeed = 1;
        var total = Arrangement.Targets.Count(t => t.Index >= 0);
        var good = Math.Max(0, total - (Mode == PracticeMode.Learn ? waits : Misses));
        var next = Speed;
        if (total > 0 && good == total) next = Math.Max(Speed, Math.Min(fullSpeed, Speed + step));
        else if (good < total * 0.6) next = Math.Min(Speed, Math.Max(slowest, Speed - step));
        LastRound = new LoopRound(LoopNumber++, good, total, Speed, Math.Round(next, 2));
        LoopMastered = total > 0 && good == total && LastRound.Speed >= fullSpeed;
        speed = LastRound.NextSpeed;
        Reset(0);
        if (LoopMastered) Paused = true;
        LoopDone?.Invoke(LastRound);
    }

    /// <summary>The song was played to the end in Play mode.</summary>
    public event Action<Take>? TakeFinished;
    public bool RightIsMine { get; private set; } = true;
    public bool LeftIsMine { get; private set; } = true;
    public bool BackingOn { get; set; }
    /// <summary>How loud the melody is played along with a singer; 0 = not at all, 1 = as in the song.</summary>
    public double MelodyHelp { get; set; }
    public bool MetronomeOn { get; set; }
    /// <summary>1 = normal.</summary>
    public double MetronomeLevel { get; set; } = 1;
    /// <summary>
    /// The picture runs this much behind the music (real seconds; negative = ahead). For players who by nature press a little
    /// before a note touches the line. Changes nothing about the sound or the judging.
    /// </summary>
    public double PictureDelay { get; set; }
    /// <summary>The position in the song to draw at the line.</summary>
    public double PicturePosition => Position - PictureDelay * Pace;
    /// <summary>Backing notes are sent this much earlier, to make up for a slow synthesizer. Real seconds.</summary>
    public double BackingLead { get; set; }

    public double Position { get; private set; }
    public bool Paused { get; private set; } = true;
    /// <summary>Learning, and waiting for a key.</summary>
    public bool Frozen { get; private set; }
    public bool Finished => Position >= Arrangement.Length + 1;

    public int Points => (int)Math.Round(points);
    /// <summary>The part of all points ever earned that came from holding long notes.</summary>
    public int HoldBonus => (int)Math.Round(holdPoints);
    public int BestPoints => (int)Math.Round(bestPoints);
    public int Streak { get; private set; }
    public int BestStreak { get; private set; }
    public int Hits { get; private set; }
    public int Misses { get; private set; }
    /// <summary>How late (positive) or early the hits were on average, in real seconds.</summary>
    public double? AverageLate => Hits > 0 ? totalLate / Hits : null;
    public int Multiplier => Math.Min(4, 1 + Streak / 10);
    /// <summary>Song time at which the last streak was lost, for showing it.</summary>
    public double LostStreakAt { get; private set; } = double.MinValue;
    public IReadOnlySet<int> Pressed => pressed;
    /// <summary>The last wrong key and when (ms).</summary>
    public (int Key, double At) Wrong { get; private set; } = (-1, double.MinValue);

    public bool IsMine(Target target) => Mode is PracticeMode.Learn or PracticeMode.Play && (target.IsChord ? LeftIsMine : RightIsMine) && InLoop(target);

    private bool InLoop(Target target) => Loop is not { } loop || (target.Start >= loop.From - 0.02 && target.Start < loop.To - 0.02);

    public void Configure(PracticeMode mode, bool rightIsMine, bool leftIsMine)
    {
        if (Replay is not null) return;
        if ((Mode, RightIsMine, LeftIsMine) == (mode, rightIsMine, leftIsMine)) return;
        var restart = Mode != mode && mode == PracticeMode.Play;
        (Mode, RightIsMine, LeftIsMine) = (mode, rightIsMine, leftIsMine);
        if (restart) Restart(); else Seek(Position);
    }

    public void Restart()
    {
        Seek(-CountIn * (Replay?.Speed ?? Speed));
    }

    /// <summary>Plays a take again: same keys, same sound, same points. The arrangement must be the one of the take.</summary>
    public void StartReplay(Take take)
    {
        (Mode, RightIsMine, LeftIsMine) = (PracticeMode.Play, take.RightIsMine, take.LeftIsMine);
        Replay = take;
        ReplayPace = take.Speed;
        Restart();
    }

    /// <summary>Jumping around starts a new count: points for half a song would mean nothing.</summary>
    public void Seek(double position)
    {
        if (Replay is null)
        {
            Reset(position);
            return;
        }
        // Everything that happened before still counts: run through it in silence
        speed = Replay.Speed;
        Reset(-CountIn * speed);
        muted = true;
        PlayRecordedUntil(Math.Min(position, Arrangement.Length));
        AdvanceInSteps(Math.Clamp(position, Position, Math.Max(Position, Arrangement.Length)));
        muted = false;
    }

    private void Reset(double position)
    {
        Silence();
        var start = -CountIn * Speed;
        Position = Loop is { } loop ? LoopStart(loop) : Math.Clamp(position, start, Arrangement.Length);
        fromTheStart = Loop is null && Position <= start + 0.001;
        waits = 0;
        speedChanged = false;
        startSpeed = Speed;
        recorded.Clear();
        curve.Clear();
        nextEvent = 0;
        Streak = BestStreak = Hits = Misses = 0;
        points = bestPoints = holdPoints = totalLate = 0;
        if (Replay is not null) { pressed.Clear(); heldChord = null; }
        var index = 0;
        foreach (var target in Arrangement.Targets) target.Index = IsMine(target) ? index++ : -1;
        lastMiss = Arrangement.Targets.Count(t => t.Index >= 0 && t.Start < Position - 0.001) - 1;
        holding.Clear();
        LostStreakAt = double.MinValue;
        Frozen = false;
        freezeDelay = 0;
        foreach (var target in Arrangement.Targets)
        {
            target.State = target.Start < Position - 0.001 || !InLoop(target) ? TargetState.Hit : TargetState.Waiting;
            target.HitAt = target.HeldUntil = -1;
            target.Held = 0;
        }
        firstWaiting = 0;
        nextBacking = backing.FindIndex(b => b.Note.Start >= Position);
        if (nextBacking < 0) nextBacking = backing.Count;
        nextClick = clicks.FindIndex(c => c.At >= Position);
        if (nextClick < 0) nextClick = clicks.Count;
    }

    public void SetPaused(bool paused, double now)
    {
        Update(now);
        Paused = paused;
        if (!paused) LoopMastered = false;
        if (paused) Silence();
        else if (Finished) Restart();
    }

    public void Update(double now)
    {
        if (now < lastUpdate) return; // a key press can arrive a moment after a later update
        var elapsed = lastUpdate is { } last ? Math.Min((now - last) / 1000, 0.25) : 0;
        lastUpdate = now;
        if (Paused || Finished) return;

        var wanted = Position + elapsed * Pace;
        PlayRecordedUntil(wanted);
        Advance(Math.Max(wanted, Position), elapsed);
        // The last note may still come a little late
        if (Loop is { } loop && Position >= loop.To + (Mode is PracticeMode.Listen or PracticeMode.Sing ? 0 : LateWhenPlaying + 0.05) * Speed)
        {
            EndLoopRound();
            return;
        }
        if (!Finished) return;
        Silence();
        if (Replay is null && Mode == PracticeMode.Play && fromTheStart && Hits > 0) TakeFinished?.Invoke(MakeTake());
    }

    private void Advance(double wanted, double elapsed = 0)
    {
        var wasFrozen = Frozen;
        Frozen = false;
        if (Mode == PracticeMode.Learn)
        {
            foreach (var target in Waiting())
            {
                if (!IsMine(target)) continue;
                var limit = target.Start + FreezeAfter * Speed;
                if (wanted < limit) break;
                if (TryHeldChord(target)) continue;
                // Never move back, also not when a speed change moved the limit
                wanted = Math.Max(Position, limit);
                Frozen = true;
                break;
            }
        }
        if (Frozen && !wasFrozen) { Silence(); freezeDelay = 0; waits++; }
        if (Frozen) freezeDelay += elapsed;
        CountHolding(wanted - Position);
        Position = wanted;

        foreach (var target in Waiting())
        {
            if (target.Start > Position) break;
            if (!IsMine(target))
            {
                Mark(target, TargetState.Hit);
                if (target.Chord is { } chord) foreach (var note in chord.Notes(withBass: true)) Start(note, 70, Sound.LeftHand, target.End);
                else if (Mode != PracticeMode.Sing) Start(target.Keys[0], target.Velocity, Sound.RightHand, target.End);
                else if (MelodyHelp > 0) Start(target.Keys[0], Math.Clamp((int)(target.Velocity * MelodyHelp), 1, 127), Sound.RightHand, target.End);
            }
            else if (!TryHeldChord(target) && Mode == PracticeMode.Play && target.Start + LateWhenPlaying * Speed < Position) Miss(target);
        }

        while (nextBacking < backing.Count && backing[nextBacking].Note.Start <= Position + BackingLead * Pace)
        {
            var (note, channel) = backing[nextBacking++];
            if (BackingOn && !Frozen) Start(note.Pitch, note.Velocity, channel, Math.Max(note.End, note.Start + 0.05));
        }
        while (nextClick < clicks.Count && clicks[nextClick].At <= Position + BackingLead * Pace)
        {
            const int highWoodBlock = 76, lowWoodBlock = 77;
            var (at, first) = clicks[nextClick++];
            if (MetronomeOn && !Frozen) Start(first ? highWoodBlock : lowWoodBlock, Math.Clamp((int)((first ? 115 : 80) * MetronomeLevel), 1, 127), Sound.Metronome, at + 0.05);
        }
        for (var i = sounding.Count - 1; i >= 0; i--)
        {
            if (sounding[i].End > Position + (sounding[i].Off.Channel is >= 0 or Sound.Metronome ? BackingLead * Pace : 0)) continue;
            play(sounding[i].Off);
            sounding.RemoveAt(i);
        }
        if (Mode == PracticeMode.Play && Position >= 0 && (curve.Count == 0 || Position - curve[^1].At >= 0.1)) curve.Add(new CurvePoint(Position, Points));
    }

    private void Record(TakeEvent happened)
    {
        if (Replay is null && Mode == PracticeMode.Play && fromTheStart && !Finished) recorded.Add(happened);
    }

    private void PlayRecordedUntil(double position)
    {
        if (Replay is null) return;
        while (nextEvent < Replay.Events.Count && Replay.Events[nextEvent].At <= position)
        {
            var e = Replay.Events[nextEvent++];
            AdvanceInSteps(e.At);
            switch (e.Kind)
            {
                case TakeEventKind.Key: ApplyKey(e.A, e.Down, e.Left, lastUpdate ?? 0); break;
                case TakeEventKind.Chord: ApplyChord(e.Chord); break;
                case TakeEventKind.Speed: speed = e.A / 1000.0; break;
                case TakeEventKind.Sound: SoundAgain(e.A); break;
            }
        }
    }

    /// <summary>As finely as when it was played, or points earned after a miss would be counted before it.</summary>
    private void AdvanceInSteps(double position)
    {
        const double step = 0.002;
        while (Position < position) Advance(Math.Min(position, Position + step));
    }

    private void SoundAgain(int message)
    {
        const int sustain = 64;
        var (status, note, value) = (message & 0xF0, (message >> 8) & 0x7F, (message >> 16) & 0x7F);
        var id = message & 0x7F0F;
        if (status is 0x80 or 0x90)
        {
            var on = status == 0x90 && value > 0;
            if (on ? muted : !replaySounding.Remove(id)) return;
            if (on) replaySounding.Add(id);
        }
        if (status == 0xB0 && note == sustain) replayPedal = value >= 64;
        PlayRecorded?.Invoke(message);
    }

    public static int MultiplierAt(int hitsInARow) => Math.Min(4, 1 + hitsInARow / 10);
    private static double HoldWorth(Target target) => target.Length >= WorthHolding ? target.Length : 0;

    /// <summary>Compares with playing everything perfectly, in steps: first the timing, then holding, then the missed notes, and what is left is the price of broken streaks.</summary>
    public ScoreCard Card()
    {
        double perfect = 0, timing = 0, holding = 0, missed = 0;
        foreach (var t in Arrangement.Targets.Where(t => t.Index >= 0))
        {
            var hit = t.State == TargetState.Hit;
            var worth = MultiplierAt(t.Index + 1) * (t.State == TargetState.Waiting ? Speed : t.Speed);
            var all = (PerfectPoints + HoldPointsPerSecond * HoldWorth(t)) * worth;
            perfect += all;
            if (!hit) { missed += all; continue; }
            if (Math.Abs(t.HitAt - t.Start) / t.Speed > Perfect) timing += (PerfectPoints - GoodPoints) * worth;
            holding += HoldPointsPerSecond * Math.Max(0, HoldWorth(t) - t.Held) * worth;
        }
        var (p, a, b, c) = ((int)Math.Round(perfect), (int)Math.Round(timing), (int)Math.Round(holding), (int)Math.Round(missed));
        var left = p - BestPoints - a - b - c;
        // Only rounding if there was no miss
        if (Misses == 0) (b, left) = (Math.Max(0, b + left), 0);
        return new ScoreCard(p, BestPoints, a, b, c, Math.Max(0, left));
    }

    private Take MakeTake() => new()
    {
        At = DateTime.Now,
        Speed = startSpeed,
        SpeedChanged = speedChanged,
        MelodyTrack = Arrangement.MelodyTrack,
        TopNoteOnly = Arrangement.TopNoteOnly,
        Easy = Arrangement.Easy,
        Range = Arrangement.Range,
        Split = Arrangement.Split,
        RightIsMine = RightIsMine,
        LeftIsMine = LeftIsMine,
        Length = Arrangement.Length,
        PictureDelayMs = (int)Math.Round(PictureDelay * 1000),
        Card = Card(),
        BestStreak = BestStreak,
        AverageLate = AverageLate ?? 0,
        Notes = Arrangement.Targets.Where(t => t.Index >= 0).Select(t =>
        {
            var hit = t.State == TargetState.Hit;
            return new TakeNote(t.Start, t.Length, t.Keys[^1], t.IsChord, t.Label, hit, hit ? (t.HitAt - t.Start) / t.Speed : 0,
                !hit ? 0 : HoldWorth(t) == 0 ? 1 : Math.Min(1, t.Held / HoldWorth(t)), t.HitAt);
        }).ToList(),
        Curve = curve.ToList(),
        Events = recorded.ToList(),
    };

    /// <summary>A key went down or up. Only right-hand keys are judged here; chords arrive through <see cref="ChordPlayed"/>.</summary>
    public void Key(int key, bool down, bool leftHand, double now)
    {
        if (Replay is not null) return;
        Update(now);
        if (!down || !Paused) Record(TakeEvent.Key(Position, key, down, leftHand));
        ApplyKey(key, down, leftHand || Paused, now);
    }

    /// <summary>What the instrument was told to play for the player. Only kept, so it can be heard again.</summary>
    public void Sounded(int message, double now)
    {
        if (Replay is not null) return;
        Update(now);
        var noteOn = (message & 0xF0) == 0x90 && message >> 16 != 0;
        if (!noteOn || !Paused) Record(TakeEvent.Sounded(Position, message));
    }

    private void ApplyKey(int key, bool down, bool onlyShow, double now)
    {
        if (!down)
        {
            pressed.Remove(key);
            LetGo(t => !t.IsChord && t.Keys[0] == key);
            return;
        }
        pressed.Add(key);
        if (onlyShow || !RightIsMine || Mode is PracticeMode.Listen or PracticeMode.Sing) return;
        var match = Closest(t => !t.IsChord && t.Keys[0] == key);
        if (match is not null) Hit(match);
        else Wrong = (key, now);
    }

    public void ChordPlayed(Chord? chord, double now)
    {
        if (Replay is not null) return;
        Update(now);
        Record(TakeEvent.Chorded(Position, chord));
        if (Paused) { heldChord = chord; LetGo(t => t.IsChord && t.Chord != chord); }
        else ApplyChord(chord);
    }

    private void ApplyChord(Chord? chord)
    {
        heldChord = chord;
        LetGo(t => t.IsChord && t.Chord != chord);
        if (chord is null) return;
        if (Closest(t => t.Chord == chord) is { } match) Hit(match);
    }

    /// <summary>
    /// The keys to light up on the keyboard: only the very next thing for each hand, a little before its time. Lighting
    /// everything that is coming would keep half the keyboard on in a fast run.
    /// </summary>
    public HashSet<int> Lights()
    {
        const double lit = 0.35;
        if (StartKeys() is { Count: > 0 } start) return Pulse > lit ? start : [];
        var keys = new HashSet<int>();
        if (Paused) return keys;
        if (Replay is not null) return [.. pressed];
        double? right = null;
        var left = false;
        foreach (var target in Waiting())
        {
            if (target.Start - LightAhead * Speed > Position || (left && right is not null && target.Start > right + 0.03)) break;
            if (!IsMine(target)) continue;
            if (target.IsChord)
            {
                if (left) continue;
                left = true;
            }
            else
            {
                if (right is not null && target.Start > right + 0.03) continue;
                right ??= target.Start;
                // The same key twice in a row: go dark for a moment, or you would not see the second one
                var previous = LastHitOn(target.Keys[0]);
                if (previous >= 0 && Position - previous < SameKeyGap * Speed) continue;
            }
            keys.UnionWith(target.Keys);
        }
        return keys;
    }

    /// <summary>Until the player comes in: the first keys of each hand, to find the starting position.</summary>
    public HashSet<int> StartKeys()
    {
        var keys = new HashSet<int>();
        if (Replay is not null || Arrangement.Targets.FirstOrDefault(IsMine) is not { } opening || Position >= opening.Start) return keys;
        foreach (var chords in new[] { false, true })
        {
            var first = Arrangement.Targets.FirstOrDefault(t => t.IsChord == chords && IsMine(t));
            if (first is null) continue;
            foreach (var target in Arrangement.Targets.TakeWhile(t => t.Start <= first.Start + 0.03))
                if (target.IsChord == chords && target.State == TargetState.Waiting) keys.UnionWith(target.Keys);
        }
        return keys;
    }

    /// <summary>Goes slowly from 0 to 1 and back.</summary>
    public double Pulse
    {
        get
        {
            const double period = 1400;
            return 0.5 - 0.5 * Math.Cos((lastUpdate ?? 0) % period / period * 2 * Math.PI);
        }
    }

    /// <summary>What the song is waiting for right now, for showing it in words.</summary>
    public IEnumerable<Target> WaitingFor() => Frozen ? Waiting().TakeWhile(t => t.Start <= Position).Where(IsMine) : [];
    /// <summary>How long it has been waiting, in real seconds.</summary>
    public double FrozenFor => Frozen ? freezeDelay : 0;

    public void Silence()
    {
        foreach (var (_, off) in sounding) play(off);
        sounding.Clear();
        foreach (var id in replaySounding) PlayRecorded?.Invoke(0x80 | id);
        replaySounding.Clear();
        if (replayPedal) PlayRecorded?.Invoke(0xB0 | (64 << 8));
        replayPedal = false;
    }

    private double LastHitOn(int key)
    {
        for (var i = Math.Min(firstWaiting + 8, Arrangement.Targets.Count) - 1; i >= Math.Max(0, firstWaiting - 8); i--)
            if (Arrangement.Targets[i] is { IsChord: false, State: TargetState.Hit } t && t.Keys[0] == key) return t.HitAt;
        return -1;
    }

    private IEnumerable<Target> Waiting()
    {
        var targets = Arrangement.Targets;
        while (firstWaiting < targets.Count && targets[firstWaiting].State != TargetState.Waiting) firstWaiting++;
        for (var i = firstWaiting; i < targets.Count; i++)
            if (targets[i].State == TargetState.Waiting) yield return targets[i];
    }

    /// <summary>
    /// When playing, a key belongs to the note nearest in time: after skipping one of two equal notes, the second press must not
    /// count for the first, or everything after it would be one behind. When learning, notes simply come in order.
    /// </summary>
    private Target? Closest(Func<Target, bool> fits)
    {
        var matches = Reachable().Where(fits);
        return Mode == PracticeMode.Learn ? matches.FirstOrDefault() : matches.MinBy(t => Math.Abs(t.Start - Position));
    }

    private IEnumerable<Target> Reachable()
    {
        var early = (Mode == PracticeMode.Learn ? EarlyWhenLearning : EarlyWhenPlaying) * Speed;
        return Waiting().TakeWhile(t => t.Start - early <= Position).Where(IsMine);
    }

    /// <summary>The right chord that is already held when its moment comes counts: nobody lets go just to press again.</summary>
    private bool TryHeldChord(Target target)
    {
        if (target.Chord is null || heldChord != target.Chord) return false;
        Hit(target);
        return true;
    }

    private void Hit(Target target)
    {
        var off = Math.Abs(target.Start - Position) / Speed;
        Mark(target, TargetState.Hit);
        Hits++;
        totalLate += (Position - target.Start) / Speed;
        Streak++;
        BestStreak = Math.Max(BestStreak, Streak);
        // Counted in the order of the song, so it makes no difference which of two notes at the same moment came first
        target.Multiplier = target.Index >= 0 ? MultiplierAt(target.Index - lastMiss) : 1;
        target.Speed = Speed;
        Earn((off <= Perfect ? PerfectPoints : GoodPoints) * target.Multiplier * Speed);
        if (HoldWorth(target) == 0) return;
        target.HeldUntil = Position;
        if (off <= Perfect) EarnHolding(target, target.Start, Position);
        holding.Add(target);
    }

    /// <summary>Long notes earn extra for as long as they are held. Letting go early just stops the bonus.</summary>
    private void CountHolding(double moved)
    {
        for (var i = holding.Count - 1; i >= 0; i--)
        {
            var target = holding[i];
            EarnHolding(target, target.HeldUntil, target.HeldUntil + moved);
            target.HeldUntil += moved;
            if (target.HeldUntil >= target.End) holding.RemoveAt(i);
        }
    }

    private void LetGo(Predicate<Target> which)
    {
        foreach (var target in holding.Where(t => which(t) && t.End - t.HeldUntil <= LetGoEarly * Speed))
        {
            EarnHolding(target, target.HeldUntil, target.End);
            target.HeldUntil = target.End;
        }
        holding.RemoveAll(which);
    }

    private void EarnHolding(Target target, double from, double until)
    {
        var held = Math.Min(target.End, until) - Math.Max(target.Start, from);
        if (held <= 0) return;
        target.Held += held;
        var earned = held * HoldPointsPerSecond * target.Multiplier * target.Speed;
        holdPoints += earned;
        Earn(earned);
    }

    private void Earn(double earned)
    {
        points += earned;
        bestPoints = Math.Max(bestPoints, points);
    }

    /// <summary>Whether a long note is being held right now.</summary>
    public bool IsHolding(Target target) => holding.Contains(target);

    private void Miss(Target target)
    {
        Mark(target, TargetState.Missed);
        target.Speed = Speed;
        Misses++;
        lastMiss = Math.Max(lastMiss, target.Index);
        if (Streak > 0) LostStreakAt = Position;
        curve.Add(new CurvePoint(Position, Points));
        Streak = 0;
        points = 0;
        curve.Add(new CurvePoint(Position, 0));
    }

    private void Mark(Target target, TargetState state)
    {
        target.State = state;
        target.HitAt = Position;
    }

    private void Start(int pitch, int velocity, int channel, double end)
    {
        if (muted) return;
        play(new Sound(true, pitch, velocity, channel));
        sounding.Add((end, new Sound(false, pitch, 0, channel)));
    }
}
