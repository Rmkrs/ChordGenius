namespace ChordGenius.Core;

/// <summary>
/// Turns left-hand key presses into full chords. Not thread-safe: one thread feeds it keys and calls
/// <see cref="Tick"/> once <see cref="NextDeadline"/> has passed. Times are in milliseconds.
/// </summary>
/// <remarks>
/// Fingers never land or lift at exactly the same moment, so there are a few short waits:
/// after the first key of a chord (SettleMs), after lifting one of several keys (ReleaseMs), and
/// before a key left over from the previous chord counts as part of the new one (StaleMs).
/// </remarks>
public sealed class ChordEngine(Action<int, int> noteOn, Action<int> noteOff)
{
    private const double GroupMs = 60;
    private const double ReleaseMs = 80;
    private const double StaleMs = 120;
    private const double CorrectionMs = 150;

    private readonly Dictionary<int, (int Velocity, double DownAt)> held = [];
    private readonly HashSet<int> sounding = [];
    private int rootKey = -1;
    private int velocity = 100;
    private double struckAt;
    private double? attackAt;
    private double? reconcileAt;

    /// <summary>How long to wait for the other fingers of a chord. 0 = instantly, correcting afterwards.</summary>
    public double SettleMs { get; set; } = 20;
    public bool Bass { get; set; } = true;
    /// <summary>Keep the chord sounding after the keys are released, until the next chord.</summary>
    public bool Hold { get; set; }

    public Chord? Current { get; private set; }
    public event Action<Chord?>? ChordChanged;
    /// <summary>Every time a chord is struck or gets another type, also when it is the same chord again.</summary>
    public event Action<Chord>? Struck;

    public double? NextDeadline => attackAt ?? reconcileAt;

    public void KeyDown(int key, int keyVelocity, double now)
    {
        Tick(now);
        held[key] = (keyVelocity, now);
        if (attackAt is not null) return;

        // An extra finger next to a root that is already sounding only changes the chord type.
        if (Current is not null && held.ContainsKey(rootKey) && IsModifierOf(rootKey, key))
        {
            if (now - struckAt > CorrectionMs) velocity = keyVelocity;
            Update(now);
            return;
        }

        reconcileAt = null;
        attackAt = now + SettleMs;
        if (SettleMs <= 0) Attack(now);
    }

    public void KeyUp(int key, double now)
    {
        Tick(now);
        if (!held.ContainsKey(key)) return;
        if (attackAt is not null) Attack(now); // a very short tap must still sound
        held.Remove(key);

        if (held.Count == 0)
        {
            reconcileAt = null;
            if (!Hold) Stop();
        }
        else if (key == rootKey || IsModifierOf(rootKey, key))
        {
            reconcileAt = Math.Max(reconcileAt ?? 0, now + ReleaseMs);
        }
    }

    public void Tick(double now)
    {
        if (attackAt <= now) Attack(now);
        else if (attackAt is null && reconcileAt <= now) Reconcile(now);
    }

    public void Stop()
    {
        foreach (var note in sounding) noteOff(note);
        sounding.Clear();
        rootKey = -1;
        attackAt = reconcileAt = null;
        SetCurrent(null);
    }

    /// <summary>Silence everything and forget which keys are held.</summary>
    public void Reset()
    {
        held.Clear();
        Stop();
    }

    private static bool IsModifierOf(int root, int key) =>
        root >= 0 && (key == Chord.NearestLeft(root, black: false) || key == Chord.NearestLeft(root, black: true));

    private void Attack(double now)
    {
        attackAt = null;
        var newest = held.Values.Max(k => k.DownAt);
        bool InGroup(int key) => held.TryGetValue(key, out var k) && newest - k.DownAt <= GroupMs;

        rootKey = held.Keys.Where(InGroup).Max();
        velocity = held.Where(k => InGroup(k.Key)).Max(k => k.Value.Velocity);
        struckAt = now;
        Play(Chord.FromKeys(rootKey, InGroup), retrigger: true);

        // Still holding a key of the previous chord? It only counts if it stays down.
        if (held.Keys.Any(k => IsModifierOf(rootKey, k) && !InGroup(k))) reconcileAt = now + StaleMs;
    }

    private void Reconcile(double now)
    {
        reconcileAt = null;
        if (held.Count == 0) return;
        if (held.ContainsKey(rootKey))
        {
            Update(now);
            return;
        }
        rootKey = held.Keys.Max();
        velocity = held[rootKey].Velocity;
        struckAt = now;
        Play(Chord.FromKeys(rootKey, held.ContainsKey), retrigger: true);
    }

    /// <summary>
    /// Same root, other chord type. Right after the strike this is a finger that landed late, so only the wrong notes
    /// are swapped. Later it is a deliberate change: the whole chord is struck again, as on a Yamaha, because a single
    /// new note would stick out above a chord that is already fading.
    /// </summary>
    private void Update(double now)
    {
        var chord = Chord.FromKeys(rootKey, held.ContainsKey);
        var strikeAgain = now - struckAt > CorrectionMs && !chord.Notes(Bass).IsSubsetOf(sounding);
        if (strikeAgain) struckAt = now;
        Play(chord, strikeAgain);
    }

    private void Play(Chord chord, bool retrigger)
    {
        var wanted = chord.Notes(Bass);
        foreach (var note in sounding.Where(n => retrigger || !wanted.Contains(n)).ToList())
        {
            noteOff(note);
            sounding.Remove(note);
        }
        foreach (var note in wanted.Order())
            if (sounding.Add(note)) noteOn(note, velocity);
        var changed = Current != chord;
        SetCurrent(chord);
        if (retrigger || changed) Struck?.Invoke(chord);
    }

    private void SetCurrent(Chord? chord)
    {
        if (Current == chord) return;
        Current = chord;
        ChordChanged?.Invoke(chord);
    }
}
