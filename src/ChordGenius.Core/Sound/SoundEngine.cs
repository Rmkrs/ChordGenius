using System.Diagnostics;
using MeltySynth;
using NAudio.Wave;
using NAudio.Wave.Asio;

namespace ChordGenius.Core.Sound;

/// <summary>
/// Plays the sounds itself, straight to the audio interface through ASIO. Follows the sample rate and buffer size that the interface
/// already has and never changes them: other programs and recordings depend on those. Create, start and stop it on one STA thread.
/// </summary>
/// <param name="collect">Called before every block on the audio thread, to hand new notes to the mixer.</param>
internal sealed class SoundEngine(Action<SoundMixer> collect) : IDisposable
{
    private readonly Dictionary<string, Task<SoundFont>> fonts = [];
    private readonly Instrument?[] wanted = new Instrument?[2];
    private readonly double[] volumes = [1, 1, 1];
    private AsioOut? output;
    private Source? source;
    private SoundMixer? mixer;

    public bool Running => output is not null;
    public string? Problem { get; private set; }
    public string Driver { get; private set; } = "";
    /// <summary>From here to the speakers, in ms.</summary>
    public double DelayMs { get; private set; }
    /// <summary>How often a block came too late to be played without a tick.</summary>
    public int Late => source?.Late ?? 0;
    public double SlowestRenderMs => source?.SlowestMs ?? 0;
    public double LongestGapMs => source?.LongestGapMs ?? 0;
    /// <summary>The file for the metronome and the band; null if there is none.</summary>
    public string? BandFile { get; set; }

    /// <summary>Another sound is ready, or loading one failed. Raised on any thread.</summary>
    public event Action? Changed;
    /// <summary>The interface has new settings and must be opened again. Raised on any thread.</summary>
    public event Action? RestartNeeded;

    private int loadedCount;

    public SoundStatus Status => new(Running, Problem, Driver, DelayMs, Late, Math.Round(SlowestRenderMs, 2), Math.Round(LongestGapMs, 2), loadedCount);

    /// <param name="driver">Empty = the first one that answers.</param>
    public bool Start(string driver)
    {
        Stop();
        Problem = null;
        var candidates = driver.Length > 0 ? [driver] : AsioOut.GetDriverNames();
        foreach (var name in candidates)
        {
            try
            {
                var rate = CurrentRate(name);
                mixer = new SoundMixer(rate);
                source = new Source(mixer, collect);
                output = new AsioOut(name);
                output.Init(source);
                DelayMs = output.PlaybackLatency * 1000.0 / rate;
                for (var part = 0; part < volumes.Length; part++) mixer.SetVolume((SoundPart)part, volumes[part]);
                output.Play();
                // Not earlier: some drivers also ask for this while they are being opened, every time again
                output.DriverResetRequest += (_, _) => RestartNeeded?.Invoke();
                Driver = name;
                Problem = null;
                foreach (var left in new[] { false, true }) if (wanted[left ? 1 : 0] is { } instrument) Load(left ? SoundPart.Left : SoundPart.Right, instrument);
                if (BandFile is not null) Load(SoundPart.Band, null);
                return true;
            }
            catch (Exception e)
            {
                Stop();
                Problem = $"{name}: {e.Message}";
            }
        }
        Problem ??= "No ASIO audio driver found";
        return false;
    }

    private static int CurrentRate(string name)
    {
        var driver = AsioDriver.GetAsioDriverByName(name);
        try
        {
            if (!driver.Init(0)) throw new InvalidOperationException(driver.GetErrorMessage() is { Length: > 0 } why ? why : "not connected");
            return (int)Math.Round(driver.GetSampleRate());
        }
        finally { driver.ReleaseComAsioDriver(); }
    }

    public void Stop()
    {
        var old = output;
        (output, source, mixer) = (null, null, null);
        try { old?.Stop(); old?.Dispose(); }
        catch (Exception) { } // the interface is already gone, so there is nothing left to stop
    }

    public void SetVolume(SoundPart part, double volume)
    {
        volumes[(int)part] = volume;
        mixer?.SetVolume(part, volume);
    }

    public void SetInstrument(bool left, Instrument instrument)
    {
        if (wanted[left ? 1 : 0] == instrument) return;
        wanted[left ? 1 : 0] = instrument;
        if (mixer is not null) Load(left ? SoundPart.Left : SoundPart.Right, instrument);
    }

    private void Load(SoundPart part, Instrument? instrument)
    {
        var target = mixer!;
        var font = Font(instrument?.File ?? BandFile!);
        Task.Run(async () =>
        {
            try
            {
                var loaded = await font;
                // A newer choice may have been made while this one was loading
                if (target != mixer || (instrument is not null && wanted[(int)part] != instrument)) return;
                if (instrument is null) target.SetBand(loaded); else target.SetInstrument(part, loaded, instrument);
                Problem = null;
                Interlocked.Increment(ref loadedCount);
            }
            catch (Exception e) { Problem = $"{Path.GetFileName(instrument?.File ?? BandFile)}: {e.Message}"; }
            Changed?.Invoke();
        });
    }

    /// <summary>Every file is read once and then stays in memory.</summary>
    private Task<SoundFont> Font(string file)
    {
        lock (fonts)
        {
            if (!fonts.TryGetValue(file, out var font) || font.IsFaulted) fonts[file] = font = Task.Run(() => new SoundFont(file));
            return font;
        }
    }

    public void Dispose() => Stop();

    /// <summary>The driver asks this for a block of sound every few milliseconds, on its own thread.</summary>
    private sealed class Source(SoundMixer mixer, Action<SoundMixer> collect) : IWaveProvider
    {
        private long last;
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(mixer.SampleRate, 2);
        public int Late { get; private set; }
        public double SlowestMs { get; private set; }
        public double LongestGapMs { get; private set; }

        public int Read(byte[] buffer, int offset, int count)
        {
            var start = Stopwatch.GetTimestamp();
            collect(mixer);
            mixer.Render(System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(buffer.AsSpan(offset, count)));
            var available = count / 8 * 1000.0 / mixer.SampleRate;
            var end = Stopwatch.GetTimestamp();
            var took = (end - start) * 1000.0 / Stopwatch.Frequency;
            if (last != 0)
            {
                var gap = (start - last) * 1000.0 / Stopwatch.Frequency;
                if (gap > available * 1.9 || took > available) Late++;
                LongestGapMs = Math.Max(LongestGapMs, gap);
                SlowestMs = Math.Max(SlowestMs, took);
            }
            last = start;
            return count;
        }
    }
}
