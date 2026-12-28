namespace ChordGenius.Core.Practice;

/// <summary>
/// Works out one-finger chords from the notes, for files that don't name them. Scores every beat against all 48 chords
/// and takes the cheapest path through the song, where changing chord costs something (less at the start of a bar).
/// </summary>
public static class ChordFinder
{
    private static readonly Chord[] All =
        Enumerable.Range(0, 12).SelectMany(root => Enum.GetValues<ChordQuality>().Select(q => new Chord(root, q))).ToArray();
    private static readonly bool[][] Tones =
        All.Select(c => { var t = new bool[12]; foreach (var n in c.Notes(withBass: false)) t[n % 12] = true; return t; }).ToArray();

    public static List<ChordMark> Find(Song song, int melody)
    {
        var beats = song.Beats;
        if (beats.Count == 0) return [];
        var none = All.Length;
        var bars = song.Bars.Select(b => Math.Round(b, 3)).ToHashSet();
        var notes = song.Tracks.Select((t, i) => (Track: t, Weight: i == melody ? 0.4 : 1.0)).Where(t => !t.Track.IsDrums).ToList();
        // A melody on its own says too little about the harmony to be strict about it
        var onlyMelody = notes.All(n => n.Weight < 1 || n.Track.Notes.Count == 0);

        var cost = new double[none + 1];
        var from = new List<int[]>();
        for (var b = 0; b < beats.Count; b++)
        {
            double start = beats[b], end = b + 1 < beats.Count ? beats[b + 1] : song.Length;
            var weights = new double[12];
            int lowest = 128;
            foreach (var (track, weight) in notes)
                foreach (var note in track.Notes)
                {
                    if (note.Start >= end) break;
                    var overlap = Math.Min(end, note.End) - Math.Max(start, note.Start);
                    if (overlap <= 0.01) continue;
                    weights[note.Pitch % 12] += overlap * weight;
                    if (note.Pitch < lowest && overlap > (end - start) * 0.2) lowest = note.Pitch;
                }
            var total = weights.Sum();
            var step = new int[none + 1];
            var next = new double[none + 1];
            var cheapest = Array.IndexOf(cost, cost.Min());
            var change = bars.Contains(Math.Round(start, 3)) ? 0.25 : onlyMelody ? 1.2 : 0.6;
            for (var c = 0; c <= none; c++)
            {
                double fit;
                if (c == none) fit = total <= 0 ? 0.05 : -0.6;
                else if (total <= 0) fit = 0;
                else
                {
                    fit = 0;
                    for (var pc = 0; pc < 12; pc++) fit += Tones[c][pc] ? weights[pc] / total : -0.8 * weights[pc] / total;
                    if (!onlyMelody && lowest < 128 && lowest % 12 == All[c].RootPitchClass) fit += 0.3;
                    if (All[c].Quality is ChordQuality.Seventh or ChordQuality.MinorSeventh) fit -= 0.12;
                }
                var stay = cost[c];
                var switched = cost[cheapest] + change;
                step[c] = b == 0 || stay <= switched ? c : cheapest;
                next[c] = (b == 0 ? 0 : Math.Min(stay, switched)) - fit;
            }
            cost = next;
            from.Add(step);
        }

        var path = new int[beats.Count];
        path[^1] = Array.IndexOf(cost, cost.Min());
        for (var b = beats.Count - 1; b > 0; b--) path[b - 1] = from[b][path[b]];

        var result = new List<ChordMark>();
        for (var b = 0; b < path.Length;)
        {
            var last = b;
            while (last + 1 < path.Length && path[last + 1] == path[b]) last++;
            if (path[b] != none)
            {
                var end = last + 1 < beats.Count ? beats[last + 1] : song.Length;
                result.Add(new ChordMark(beats[b], end - beats[b], All[path[b]], All[path[b]].Name));
            }
            b = last + 1;
        }
        return result;
    }
}
