using System.Collections.Concurrent;
using MeltySynth;

namespace ChordGenius.Core.Sound;

public enum SoundPart { Right, Left, Band, Click }

/// <summary>
/// Turns MIDI messages into sound: a synthesizer for each hand and one each for the band and the metronome. <see cref="Render"/> runs on
/// the audio thread, which must never wait, so everything reaches it through queues and swapped references.
/// </summary>
public sealed class SoundMixer(int sampleRate)
{
    private const int Parts = 4, DrumChannel = 9;
    /// <summary>Loudness of one ordinary note after levelling. Leaves room for two full hands.</summary>
    private const double WantedLevel = 0.055;

    private sealed class Voice(Synthesizer synth, float gain)
    {
        public Synthesizer Synth { get; } = synth;
        public float Gain { get; } = gain;
    }

    private readonly Voice?[] voices = new Voice?[Parts];
    private readonly ConcurrentQueue<int>[] queues = [new(), new(), new(), new()];
    private readonly float[] volumes = [1, 1, 1, 1], reached = [1, 1, 1, 1];
    private float[] left = [], right = [];

    public int SampleRate { get; } = sampleRate;

    public void SetVolume(SoundPart part, double volume) => volumes[(int)part] = (float)Math.Clamp(volume, 0, 16);

    /// <summary>For the band the channels of the messages stay as they are; a hand always plays its one instrument.</summary>
    public void Play(SoundPart part, int message)
    {
        if ((message & 0xFF) < 0xF0) queues[(int)part].Enqueue(message);
    }

    public bool HasSound(SoundPart part) => Volatile.Read(ref voices[(int)part]) is not null;

    /// <summary>Prepares an instrument and then swaps it in. Takes a moment, so call it in the background.</summary>
    public void SetInstrument(SoundPart part, SoundFont font, Instrument instrument)
    {
        var level = MeasureLevel(font, instrument);
        var gain = level > 0 ? Math.Clamp(WantedLevel / level, 0.05, 12) : 1;
        var synth = Create(font);
        Select(synth, instrument);
        Volatile.Write(ref voices[(int)part], new Voice(synth, (float)gain));
    }

    /// <summary>The band chooses its own instruments with program changes. The metronome is levelled by itself, the band for each song (see BandLevel).</summary>
    public void SetBand(SoundFont font)
    {
        const double woodBlock = 0.16; // how loud a normal metronome click is
        var synth = Create(font);
        synth.NoteOn(DrumChannel, 77, 80);
        var (l, r) = (new float[synth.SampleRate / 5], new float[synth.SampleRate / 5]);
        synth.Render(l, r);
        var peak = l.Concat(r).Max(Math.Abs);
        synth.Reset();
        Volatile.Write(ref voices[(int)SoundPart.Click], new Voice(synth, (float)(peak > 0 ? Math.Clamp(woodBlock / peak, 0.1, 8) : 1)));
        Volatile.Write(ref voices[(int)SoundPart.Band], new Voice(Create(font), 1));
    }

    /// <summary>Fills a block with left and right samples in turn.</summary>
    public void Render(Span<float> output)
    {
        var frames = output.Length / 2;
        if (left.Length < frames) (left, right) = (new float[frames], new float[frames]);
        output.Clear();
        for (var part = 0; part < Parts; part++)
        {
            var voice = Volatile.Read(ref voices[part]);
            while (queues[part].TryDequeue(out var message))
                voice?.Synth.ProcessMidiMessage(part >= (int)SoundPart.Band ? message & 0x0F : 0, message & 0xF0, (message >> 8) & 0x7F, (message >> 16) & 0x7F);
            if (voice is null) continue;
            var l = left.AsSpan(0, frames);
            var r = right.AsSpan(0, frames);
            voice.Synth.Render(l, r);
            // Glide to a new volume within the block: a jump would tick
            var gain = voice.Gain * reached[part];
            var step = frames == 0 ? 0 : (voice.Gain * volumes[part] - gain) / frames;
            reached[part] = volumes[part];
            for (var i = 0; i < frames; i++)
            {
                gain += step;
                output[2 * i] += l[i] * gain;
                output[2 * i + 1] += r[i] * gain;
            }
        }
        for (var i = 0; i < output.Length; i++) output[i] = Soften(output[i]);
    }

    /// <summary>Leaves everything below 0.7 alone and bends what is above it, so that it never reaches 1: loud, but no crackling.</summary>
    private static float Soften(float x)
    {
        const float knee = 0.7f, room = 1 - knee;
        var size = Math.Abs(x);
        return size <= knee ? x : Math.Sign(x) * (knee + room * MathF.Tanh((size - knee) / room));
    }

    private Synthesizer Create(SoundFont font) =>
        new(font, new SynthesizerSettings(SampleRate) { BlockSize = 64, MaximumPolyphony = 160, EnableReverbAndChorus = true });

    private static void Select(Synthesizer synth, Instrument instrument)
    {
        synth.ProcessMidiMessage(0, 0xB0, 0, instrument.Bank);
        synth.ProcessMidiMessage(0, 0xC0, instrument.Patch, 0);
    }

    /// <summary>Every sound is recorded at another level. Plays a few notes in silence and measures the loudest stretch of each.</summary>
    public double MeasureLevel(SoundFont font, Instrument instrument)
    {
        const int velocity = 85;
        const double seconds = 1.2;
        var synth = Create(font);
        var window = SampleRate / 10;
        var (l, r) = (new float[window], new float[window]);
        double sum = 0;
        var heard = 0;
        foreach (var note in new[] { 52, 60, 67, 72 })
        {
            synth.Reset();
            Select(synth, instrument);
            synth.NoteOn(0, note, velocity);
            double loudest = 0;
            for (var i = 0; i < seconds * 10; i++)
            {
                synth.Render(l, r);
                double power = 0;
                for (var s = 0; s < window; s++) power += l[s] * l[s] + r[s] * r[s];
                loudest = Math.Max(loudest, Math.Sqrt(power / (2 * window)));
            }
            if (loudest < 1e-5) continue; // nothing recorded for this key
            sum += loudest;
            heard++;
        }
        return heard == 0 ? 0 : sum / heard;
    }
}
