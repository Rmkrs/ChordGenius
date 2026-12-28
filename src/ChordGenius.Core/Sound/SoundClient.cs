using System.Diagnostics;
using System.Text.Json;

namespace ChordGenius.Core.Sound;

/// <summary>The sound program as seen from the windows. Starts it when needed; if it ever stops, the next <see cref="Start"/> brings it back.</summary>
public sealed class SoundClient : IDisposable
{
    private const string ProgramName = "ChordGenius.Sound.exe";
    private readonly Instrument?[] instruments = new Instrument?[2];
    private readonly double?[] volumes = new double?[3];
    private readonly Lock sending = new();
    private Process? program;
    private volatile NoteRing? ring;
    private volatile SoundStatus status = new(false, null, "", 0, 0, 0, 0, 0);

    public bool Running => status.Running;
    public string? Problem => status.Problem;
    public string Driver => status.Driver;
    /// <summary>From here to the speakers, in ms.</summary>
    public double DelayMs => status.DelayMs;
    /// <summary>How often a block came too late to be played without a tick.</summary>
    public int Late => status.Late;
    public double SlowestRenderMs => status.SlowestMs;
    public double LongestGapMs => status.LongestGapMs;
    /// <summary>The file for the metronome and the band; null if there is none.</summary>
    public string? BandFile { get; set; }
    public bool HasBand => Running && BandFile is not null;

    /// <summary>It started or stopped, has a problem, or another sound is ready. Raised on any thread.</summary>
    public event Action? Changed;

    /// <summary>The answer comes through <see cref="Changed"/>.</summary>
    public void Start(string driver)
    {
        try
        {
            if (program is null || program.HasExited) Launch();
            if (BandFile is not null) Send(new SoundCommand(SoundCommandKind.Band, Text: BandFile));
            for (var part = 0; part < volumes.Length; part++) if (volumes[part] is { } volume) Send(new SoundCommand(SoundCommandKind.Volume, (SoundPart)part, volume));
            for (var hand = 0; hand < instruments.Length; hand++) if (instruments[hand] is { } instrument) Send(new SoundCommand(SoundCommandKind.Instrument, (SoundPart)hand, Instrument: instrument));
            Send(new SoundCommand(SoundCommandKind.Start, Text: driver));
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Tell(status with { Running = false, Problem = e.Message });
        }
    }

    public void Stop() => Send(new SoundCommand(SoundCommandKind.Stop));

    /// <summary>What goes to the instruments of the hands: melody on channel 1, chords on 2, drum pads on 10.</summary>
    public void Play(int message)
    {
        const int drums = 9;
        switch (message & 0x0F)
        {
            case 0: ring?.Write(SoundPart.Right, message); break;
            case 1: ring?.Write(SoundPart.Left, message); break;
            case drums: ring?.Write(SoundPart.Band, message); break;
        }
    }

    public void PlayBand(int message) => ring?.Write(SoundPart.Band, message);

    public void SetVolume(SoundPart part, double volume)
    {
        if (volumes[(int)part] == volume) return;
        volumes[(int)part] = volume;
        Send(new SoundCommand(SoundCommandKind.Volume, part, volume));
    }

    public void SetInstrument(bool left, Instrument instrument)
    {
        var part = left ? SoundPart.Left : SoundPart.Right;
        if (instruments[(int)part] == instrument) return;
        instruments[(int)part] = instrument;
        Send(new SoundCommand(SoundCommandKind.Instrument, part, Instrument: instrument));
    }

    private void Launch()
    {
        Close();
        var name = $"ChordGenius-{Guid.NewGuid():N}";
        var notes = new NoteRing(name, create: true);
        ring = notes;
        var started = new Process
        {
            StartInfo = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, ProgramName), name)
            {
                UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, CreateNoWindow = true,
            },
            EnableRaisingEvents = true,
        };
        started.OutputDataReceived += (_, e) =>
        {
            if (started != program || e.Data is not ['{', ..]) return; // a driver may have something to say too
            if (JsonSerializer.Deserialize<SoundStatus>(e.Data) is { } news) Tell(news);
        };
        started.Exited += (_, _) => { if (started == program) Tell(status with { Running = false, Problem = "the sound program stopped" }); };
        program = started;
        started.Start();
        started.BeginOutputReadLine();
    }

    private void Tell(SoundStatus news)
    {
        var old = status;
        status = news;
        if ((old.Running, old.Problem, old.Loaded, old.Driver) != (news.Running, news.Problem, news.Loaded, news.Driver)) Changed?.Invoke();
    }

    private void Send(SoundCommand command)
    {
        lock (sending)
        {
            if (program is null) return;
            try
            {
                if (program.HasExited) return;
                program.StandardInput.WriteLine(JsonSerializer.Serialize(command));
                program.StandardInput.Flush();
            }
            catch (IOException) { } // it just stopped; Exited tells
        }
    }

    /// <summary>The sound program stops by itself when nobody talks to it any more.</summary>
    private void Close()
    {
        var old = program;
        program = null;
        ring?.Dispose();
        ring = null;
        if (old is null) return;
        try { old.StandardInput.Close(); }
        catch (Exception e) when (e is IOException or InvalidOperationException) { }
        old.Dispose();
    }

    public void Dispose() => Close();
}
