namespace ChordGenius.Core.Practice;

/// <param name="NewWord">False = the rest of a word that already began.</param>
public sealed record Syllable(double Start, double End, string Text, bool NewWord);

public sealed record LyricLine(IReadOnlyList<Syllable> Syllables)
{
    public double Start => Syllables[0].Start;
    public double End => Syllables[^1].End;
    public string Text => string.Concat(Syllables.Select((s, i) => (i > 0 && s.NewWord ? " " : "") + s.Text));
}

/// <summary>Turns the words as they are stored in files into lines on the screen.</summary>
public static class LyricReader
{
    /// <summary>Longest time that a syllable stays lit when nothing follows it.</summary>
    private const double LongestLast = 1.5;

    /// <summary>
    /// Words from a MIDI file, one event for each syllable. There are several habits: karaoke files start a line with / or \ and put
    /// spaces between words; others end a line with a return, and a syllable within a word with a hyphen.
    /// </summary>
    public static List<LyricLine> FromEvents(IEnumerable<(double At, string Text)> events)
    {
        var all = events.Where(e => !e.Text.StartsWith('@')).OrderBy(e => e.At).ToList();
        var spaced = all.Any(e => e.Text.Trim().Length > 0 && (e.Text.StartsWith(' ') || e.Text.EndsWith(' ')));
        var lines = new List<List<(double At, string Text, bool NewWord)>> { new() };
        var newWord = true;
        void Break()
        {
            if (lines[^1].Count > 0) lines.Add([]);
            newWord = true;
        }
        foreach (var (at, raw) in all)
        {
            var text = raw.TrimEnd('\0');
            var trimmed = text.TrimStart('/', '\\', '\r', '\n');
            if (trimmed.Length < text.Length) Break();
            text = trimmed.TrimEnd('\r', '\n');
            var ends = text.Length < trimmed.Length;
            if (text.StartsWith(' ')) newWord = true;
            var clean = text.Trim();
            var hyphen = clean.Length > 1 && clean.EndsWith('-');
            if (hyphen) clean = clean[..^1];
            if (clean.Length > 0)
            {
                lines[^1].Add((at, clean, newWord));
                newWord = text.EndsWith(' ') || (!spaced && !hyphen);
            }
            else if (text.Length > 0) newWord = true;
            if (ends) Break();
        }
        lines.RemoveAll(l => l.Count == 0);
        var flat = lines.SelectMany(l => l).ToList();
        var syllables = flat.Select((s, i) => new Syllable(s.At, Math.Min(i + 1 < flat.Count ? Math.Max(s.At + 0.05, flat[i + 1].At) : double.MaxValue, s.At + LongestLast), s.Text, s.NewWord)).ToList();
        if (lines.Count < flat.Count / 25.0) return AutoLines(syllables);
        var result = new List<LyricLine>();
        var next = 0;
        foreach (var line in lines) { result.Add(new LyricLine(syllables.GetRange(next, line.Count))); next += line.Count; }
        return result;
    }

    /// <summary>For words without lines, as in sheet music: a new line at a pause, or when it gets too long to read.</summary>
    public static List<LyricLine> AutoLines(IReadOnlyList<Syllable> syllables)
    {
        const double pause = 0.7, breath = 0.2;
        const int enough = 30, tooLong = 46;
        var result = new List<LyricLine>();
        var line = new List<Syllable>();
        var length = 0;
        foreach (var s in syllables)
        {
            if (line.Count > 0 && s.NewWord)
            {
                var gap = s.Start - line[^1].End;
                if (gap > pause || length > tooLong || (length > enough && (gap > breath || char.IsUpper(s.Text[0]) || line[^1].Text[^1] is ',' or '.' or '!' or '?' or ';')))
                {
                    result.Add(new LyricLine(line));
                    (line, length) = ([], 0);
                }
            }
            line.Add(s);
            length += s.Text.Length + (s.NewWord ? 1 : 0);
        }
        if (line.Count > 0) result.Add(new LyricLine(line));
        return result;
    }
}

/// <summary>Finds out which words belong to which notes, for words without any timing.</summary>
public static class LyricFitter
{
    private static readonly string[] DutchWords = ["de", "het", "een", "ik", "je", "niet", "en", "van", "jij", "dat"];

    /// <summary>The lines with something to sing: no empty ones, no [Chorus], and no times such as [00:12.30].</summary>
    public static List<string> Lines(string text) => text.Split('\n')
        .Select(l => System.Text.RegularExpressions.Regex.Replace(l, @"\[[^\]]*\]|<\d+:[^>]*>", "").Trim())
        .Where(l => l.Any(char.IsLetterOrDigit)).ToList();

    /// <param name="melody">What is sung, one note at a time.</param>
    /// <param name="starts">When lines begin, for as many lines as the player pointed out; the rest is worked out.</param>
    public static List<LyricLine> Fit(string text, IReadOnlyList<SongNote> melody, IReadOnlyList<double>? starts = null)
    {
        var written = Lines(text);
        if (written.Count == 0 || melody.Count == 0) return [];
        var words = written.SelectMany(l => l.Split(' ')).Select(w => w.Trim(',', '.', '!', '?').ToLowerInvariant()).ToList();
        var dutch = words.Count(DutchWords.Contains) > words.Count * 0.08;
        var lines = written.Select(l => l.Split(' ', '\t', StringSplitOptions.RemoveEmptyEntries)
            .SelectMany(w => Split(w, dutch).Select((piece, i) => (Text: piece, NewWord: i == 0))).ToList()).ToList();

        var ranges = new List<(int From, int To)>();
        if (starts is { Count: > 0 })
        {
            var firsts = starts.Take(lines.Count).Select(at => Enumerable.Range(0, melody.Count).MinBy(i => Math.Abs(melody[i].Start - at))).ToList();
            for (var i = 0; i < firsts.Count; i++)
            {
                var from = Math.Max(firsts[i], i > 0 ? ranges[^1].From + 1 : 0);
                if (from >= melody.Count) break;
                if (i > 0) ranges[^1] = ranges[^1] with { To = Math.Min(ranges[^1].To, from) };
                ranges.Add((from, i + 1 < firsts.Count ? Math.Max(from + 1, firsts[i + 1]) : melody.Count));
            }
            // What comes long after the words of a line is something else, such as a solo
            for (var i = 0; i < ranges.Count; i++)
            {
                var (from, to) = ranges[i];
                var enough = from + (int)Math.Ceiling(lines[i].Count * 0.7);
                for (var n = Math.Max(from + 1, Math.Min(enough, to)); n < to; n++)
                    if (melody[n].Start - melody[n - 1].End > 0.6) { ranges[i] = (from, n); break; }
            }
        }
        var done = ranges.Count;
        if (done < lines.Count)
        {
            var offset = done > 0 ? ranges[^1].To : 0;
            ranges.AddRange(Assign(lines.Skip(done).Select(l => l.Count).ToList(), melody.Skip(offset).ToList()).Select(r => (r.From + offset, r.To + offset)));
        }
        return ranges.Take(lines.Count).Select((r, i) => new LyricLine(Place(lines[i], melody.Skip(r.From).Take(r.To - r.From).ToList()))).ToList();
    }

    /// <summary>
    /// Divides the notes over the lines, in order. The best division has about as many notes as syllables in every line, lines that
    /// begin after a pause, and no long pauses inside a line. Notes that belong to no line are skipped, at a price.
    /// </summary>
    private static List<(int From, int To)> Assign(List<int> syllables, List<SongNote> notes)
    {
        const double skipped = 0.9, extraNote = 1, missingNote = 1.7, pauseInside = 2;
        var (count, total) = (syllables.Count, notes.Count);
        if (total == 0) return [];
        double Gap(int i) => i <= 0 || i >= total ? 10 : notes[i].Start - notes[i - 1].End;
        double Edge(int i) => Gap(i) switch { > 0.5 => 0, > 0.2 => 0.8, _ => 2.2 };
        var pauses = new int[total + 1]; // before note i, how many so far
        for (var i = 1; i < total; i++) pauses[i + 1] = pauses[i] + (Gap(i) > 0.6 ? 1 : 0);

        var cost = new double[count + 1, total + 1];
        var from = new int[count + 1, total + 1];
        for (var l = 0; l <= count; l++)
            for (var n = 0; n <= total; n++) (cost[l, n], from[l, n]) = (l == 0 ? n * skipped : double.MaxValue, -1);
        for (var l = 1; l <= count; l++)
        {
            var s = syllables[l - 1];
            for (var end = 1; end <= total; end++)
            {
                if (cost[l, end - 1] + skipped < cost[l, end]) cost[l, end] = cost[l, end - 1] + skipped; // from stays -1: a note without words
                for (var k = 1; k <= Math.Min(end, s * 2 + 8); k++)
                {
                    var begin = end - k;
                    if (cost[l - 1, begin] == double.MaxValue) continue;
                    var c = cost[l - 1, begin] + (k > s ? (k - s) * extraNote : (s - k) * missingNote) + Edge(begin) + Edge(end) * 0.5 + (pauses[end] - pauses[begin + 1]) * pauseInside;
                    if (c < cost[l, end]) (cost[l, end], from[l, end]) = (c, begin);
                }
            }
        }
        var lines = count;
        while (lines > 0 && cost[lines, total] == double.MaxValue) lines--; // more lines than notes
        var result = new List<(int, int)>();
        for (int l = lines, n = total; l > 0;)
        {
            if (from[l, n] < 0) { n--; continue; }
            result.Add((from[l, n], n));
            n = from[l, n];
            l--;
        }
        result.Reverse();
        return result;
    }

    private static List<Syllable> Place(List<(string Text, bool NewWord)> line, List<SongNote> notes)
    {
        var groups = notes.Select(n => (n.Start, n.End)).ToList();
        // More notes than syllables: a syllable moves over several notes, most likely where they are short and close together
        while (groups.Count > line.Count)
        {
            var best = Enumerable.Range(1, groups.Count - 1).MinBy(i => (groups[i].Start - groups[i - 1].End) * 4 + (groups[i].End - groups[i].Start) + (groups[i - 1].End - groups[i - 1].Start) * 0.5);
            groups[best - 1] = (groups[best - 1].Start, groups[best].End);
            groups.RemoveAt(best);
        }
        // Fewer: several syllables share the longest notes
        while (groups.Count < line.Count)
        {
            var longest = Enumerable.Range(0, groups.Count).MaxBy(i => groups[i].End - groups[i].Start);
            var (start, end) = groups[longest];
            groups[longest] = (start, (start + end) / 2);
            groups.Insert(longest + 1, ((start + end) / 2, end));
        }
        return line.Select((s, i) => new Syllable(groups[i].Start, groups[i].End, s.Text, s.NewWord)).ToList();
    }

    /// <summary>Good enough for counting: a syllable for every group of vowels.</summary>
    internal static List<string> Split(string word, bool dutch)
    {
        static bool Vowel(string w, int i) => "aeiouyáàâäãåéèêëíìîïóòôöõøúùûüæœ".Contains(char.ToLowerInvariant(w[i])) && !(i == 0 && w.Length > 1 && char.ToLowerInvariant(w[0]) == 'y');
        var groups = new List<(int From, int To)>();
        for (var i = 0; i < word.Length; i++)
        {
            if (!Vowel(word, i)) continue;
            // A dot on a vowel says that it is pronounced by itself: cafeïne
            if (groups.Count > 0 && groups[^1].To == i && !"ëïöü".Contains(char.ToLowerInvariant(word[i]))) groups[^1] = (groups[^1].From, i + 1);
            else groups.Add((i, i + 1));
        }
        if (!dutch && groups.Count > 1)
        {
            // Silent in English: the last e of "time", "times", "played", but not of "little" or "wanted"
            var (at, to) = groups[^1];
            var end = new string(word[at..].Where(char.IsLetter).ToArray()).ToLowerInvariant();
            var before = at > 0 ? char.ToLowerInvariant(word[at - 1]) : ' ';
            var two = at > 1 ? char.ToLowerInvariant(word[at - 2]) : 'a';
            if (to - at == 1 && ((end == "e" && !(before == 'l' && !"aeiou".Contains(two))) || (end == "es" && !"scxzg".Contains(before) && before != 'h') || (end == "ed" && before is not ('t' or 'd')))) groups.RemoveAt(groups.Count - 1);
        }
        var pieces = new List<string>();
        var start = 0;
        for (var g = 1; g < groups.Count; g++)
        {
            var (a, b) = (groups[g - 1].To, groups[g].From);
            var cut = b - a <= 1 ? a : a + 1;
            if (b - a == 2 && word.Substring(a, 2).ToLowerInvariant() is "th" or "ch" or "sh" or "ph" or "wh") cut = a;
            pieces.Add(word[start..cut]);
            start = cut;
        }
        pieces.Add(word[start..]);
        return pieces;
    }
}
