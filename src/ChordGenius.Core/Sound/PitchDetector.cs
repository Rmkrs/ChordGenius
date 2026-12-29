namespace ChordGenius.Core.Sound;

/// <summary>
/// Hears which note a voice sings, a hundred times a second (the YIN method: how far must the sound be moved to look like itself?).
/// Keeps nothing but the last few hundredths of a second. Makes no garbage, so it can run on the audio thread.
/// </summary>
internal sealed class PitchDetector
{
    private const double Lowest = 70, Highest = 1100; // Hz
    private const int WorkRate = 12000;
    private const float Quietest = 0.0025f, Clear = 0.15f, Doubtful = 0.3f;
    private readonly int shrink, hop, shortest, longest, compare;
    private readonly double rate;
    private readonly float[] recent;
    private readonly float[] difference;
    private readonly Action<float, float> heard;
    private float sum;
    private int summed, filled, sinceLast;

    /// <param name="heard">Gets the MIDI note number with a fraction (0 = no clear note) and the loudness.</param>
    public PitchDetector(int sampleRate, Action<float, float> heard)
    {
        this.heard = heard;
        shrink = Math.Max(1, (int)Math.Round(sampleRate / (double)WorkRate));
        rate = sampleRate / (double)shrink;
        hop = (int)(rate / 100);
        shortest = (int)(rate / Highest);
        longest = (int)Math.Ceiling(rate / Lowest);
        compare = longest * 3 / 2;
        recent = new float[compare + longest + 1];
        difference = new float[longest + 2];
    }

    /// <summary>How far behind the voice the answers are, in ms.</summary>
    public double DelayMs => recent.Length * 500.0 / rate;

    public void Add(ReadOnlySpan<float> samples)
    {
        foreach (var sample in samples)
        {
            sum += sample;
            if (++summed < shrink) continue;
            // The oldest falls off; moving a few hundred numbers is cheaper than counting around a ring for every comparison
            if (filled == recent.Length) { Array.Copy(recent, 1, recent, 0, recent.Length - 1); filled--; }
            recent[filled++] = sum / shrink;
            (sum, summed) = (0, 0);
            if (++sinceLast < hop || filled < recent.Length) continue;
            sinceLast = 0;
            Measure();
        }
    }

    private void Measure()
    {
        var energy = 0f;
        foreach (var x in recent) energy += x * x;
        var level = MathF.Sqrt(energy / recent.Length);
        heard(level < Quietest ? 0 : Pitch(), level);
    }

    private float Pitch()
    {
        var running = 0f;
        difference[0] = 1;
        for (var lag = 1; lag <= longest; lag++)
        {
            var d = 0f;
            for (var i = 0; i < compare; i++)
            {
                var x = recent[i] - recent[i + lag];
                d += x * x;
            }
            running += d;
            difference[lag] = running > 0 ? d * lag / running : 1;
        }
        var best = -1;
        for (var lag = shortest; lag <= longest; lag++)
        {
            if (difference[lag] >= Clear) continue;
            while (lag < longest && difference[lag + 1] < difference[lag]) lag++;
            best = lag;
            break;
        }
        if (best < 0)
        {
            best = shortest;
            for (var lag = shortest; lag <= longest; lag++) if (difference[lag] < difference[best]) best = lag;
            if (difference[best] > Doubtful) return 0;
        }
        double exact = best;
        if (best > 1 && best < longest)
        {
            var (a, b, c) = (difference[best - 1], difference[best], difference[best + 1]);
            var bend = a - 2 * b + c;
            if (bend > 1e-9) exact += Math.Clamp((a - c) / (2 * bend), -0.5f, 0.5f);
        }
        return (float)(69 + 12 * Math.Log2(rate / exact / 440));
    }
}
