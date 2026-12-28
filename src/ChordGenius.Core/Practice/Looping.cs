namespace ChordGenius.Core.Practice;

/// <summary>A piece of the song to play again and again, in seconds of the song.</summary>
public sealed record LoopRange(double From, double To)
{
    /// <summary>Whole bars around two moments.</summary>
    public static LoopRange Bars(IReadOnlyList<double> bars, double from, double to, double songLength)
    {
        const double slack = 0.01;
        var start = bars.LastOrDefault(b => b <= from + slack, 0);
        var end = bars.FirstOrDefault(b => b >= to - slack && b > start + slack, songLength);
        return new LoopRange(start, Math.Min(end, songLength));
    }

    /// <summary>For people: bars count from 1.</summary>
    public string Name(IReadOnlyList<double> bars)
    {
        var first = Math.Max(1, bars.Count(b => b <= From + 0.01));
        var last = Math.Max(first, bars.Count(b => b < To - 0.01));
        return first == last ? $"bar {first}" : $"bars {first}-{last}";
    }
}

/// <summary>How one time through the loop went.</summary>
/// <param name="Good">Notes played without missing them, or without the song having to wait.</param>
public sealed record LoopRound(int Number, int Good, int Total, double Speed, double NextSpeed);

/// <summary>A piece that was once looped without a mistake at full speed, and when.</summary>
public sealed record MasteredLoop(double From, double To, DateTime At)
{
    /// <summary>The latest time that this whole piece was mastered, by itself or as part of a longer one.</summary>
    public static MasteredLoop? Latest(IEnumerable<MasteredLoop> loops, LoopRange piece) =>
        loops.Where(l => l.From <= piece.From + 0.05 && l.To >= piece.To - 0.05).MaxBy(l => l.At);
}

public sealed record TroubleSpot(LoopRange Range, int Missed, int Played);

/// <summary>
/// Finds the bars that go wrong most often in the latest rounds. A bar that went well the last time it was played is no
/// trouble any more, however often it went wrong before.
/// </summary>
public static class TroubleSpots
{
    /// <summary>The next spot in the song that was not mastered as a loop since the newest round, starting over at the end; null when all are done.</summary>
    public static TroubleSpot? Next(IReadOnlyList<TroubleSpot> spots, IReadOnlyList<MasteredLoop> mastered, DateTime newestRound, LoopRange current)
    {
        var left = spots.Where(s => s.Range != current && !(MasteredLoop.Latest(mastered, s.Range)?.At >= newestRound)).ToList();
        return left.FirstOrDefault(s => s.Range.From > current.From) ?? left.FirstOrDefault();
    }

    public static List<TroubleSpot> Find(IReadOnlyList<Take> takes, IReadOnlyList<double> bars, double songLength, int most = 5)
    {
        const int latestRounds = 5;
        var rounds = takes.Take(latestRounds).ToList();
        var spots = new List<(int Bar, int Missed, int Played)>();
        for (var i = 0; i < bars.Count; i++)
        {
            var end = i + 1 < bars.Count ? bars[i + 1] : songLength;
            // A note on the first beat belongs to this bar, also when it was written a hair early
            var perRound = rounds.Select(t => t.Notes.Where(n => n.Start >= bars[i] - 0.02 && n.Start < end - 0.02).ToList()).Where(r => r.Count > 0).ToList();
            if (perRound.Count == 0 || perRound[0].All(n => n.Hit)) continue; // newest first
            var here = perRound.SelectMany(r => r).ToList();
            var missed = here.Count(n => !n.Hit);
            if (missed > 0) spots.Add((i, missed, here.Count));
        }
        var chosen = new List<(int Bar, int Missed, int Played)>();
        foreach (var spot in spots.OrderByDescending(s => s.Missed).ThenByDescending(s => s.Missed / (double)s.Played))
            if (chosen.Count < most && chosen.All(c => Math.Abs(c.Bar - spot.Bar) > 1)) chosen.Add(spot);
        // The bar before comes along: it is mostly the way there that is hard
        return chosen.OrderBy(c => c.Bar).Select(c => new TroubleSpot(new LoopRange(bars[Math.Max(0, c.Bar - 1)], c.Bar + 1 < bars.Count ? bars[c.Bar + 1] : songLength), c.Missed, c.Played)).ToList();
    }
}
