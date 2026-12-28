namespace ChordGenius.Core;

public enum RoliCommand { None, PlayPause, Back, Loop }

/// <summary>
/// Gives the two free buttons of a Roli three jobs: &gt;, &lt; and both together. The &lt; button waits a moment to see if the
/// other one follows, because going back at once would lose the place in the song.
/// </summary>
public sealed class RoliTransport
{
    /// <summary>Milliseconds between two buttons that count as pressed together.</summary>
    public const double Together = 250;
    private double nextAt = double.NegativeInfinity;
    private double? previousAt;

    public RoliCommand Press(int button, double now)
    {
        if (button == ChordService.RoliNext)
        {
            if (previousAt is { } earlier && now - earlier <= Together)
            {
                previousAt = null;
                return RoliCommand.Loop;
            }
            nextAt = now;
            return RoliCommand.PlayPause;
        }
        if (button != ChordService.RoliPrevious) return RoliCommand.None;
        if (now - nextAt <= Together)
        {
            nextAt = double.NegativeInfinity;
            return RoliCommand.Loop;
        }
        previousAt = now;
        return RoliCommand.None;
    }

    /// <summary>Call often: tells when &lt; turned out to be pressed alone.</summary>
    public RoliCommand Due(double now)
    {
        if (previousAt is not { } pressed || now - pressed <= Together) return RoliCommand.None;
        previousAt = null;
        return RoliCommand.Back;
    }
}
