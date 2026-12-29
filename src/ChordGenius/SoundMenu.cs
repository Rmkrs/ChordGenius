using ChordGenius.Core;
using ChordGenius.Core.Sound;

namespace ChordGenius;

/// <summary>Everything about the sound of each hand, for the menus of both windows.</summary>
internal sealed class SoundMenu
{
    private const int RecentCount = 10;
    private readonly Settings settings;
    private readonly SoundClient engine;
    private readonly Action<Action> change;
    private readonly List<Instrument> all;

    public static string Folder { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ChordGenius", "sounds");

    /// <param name="change">Runs a change of the settings, saves them and puts them to use.</param>
    public SoundMenu(Settings settings, SoundClient engine, Action<Action> change)
    {
        (this.settings, this.engine, this.change) = (settings, engine, change);
        all = SoundLibrary.Scan(Folder);
        // The band needs a file with the complete General MIDI list
        engine.BandFile = all.GroupBy(i => i.File).Where(f => f.Count() >= 128).MaxBy(f => f.Count())?.Key;
    }

    public bool HasSounds => all.Count > 0;

    private Instrument? Find(string key) => all.FirstOrDefault(i => i.Key == key);

    public Instrument? Chosen(bool left)
    {
        const int synthStrings = 50;
        return Find(left ? settings.LeftSound : settings.RightSound) ?? (left ? all.FirstOrDefault(i => i.Patch == synthStrings) : null) ?? all.FirstOrDefault();
    }

    /// <summary>Gives the engine the sounds and volumes from the settings.</summary>
    public void Apply()
    {
        foreach (var left in new[] { false, true }) if (Chosen(left) is { } instrument) engine.SetInstrument(left, instrument);
        engine.SetVolume(SoundPart.Right, settings.RightVolume / 100.0);
        engine.SetVolume(SoundPart.Left, settings.LeftVolume / 100.0);
        engine.SetVolume(SoundPart.Band, settings.BandVolume / 100.0);
        engine.SetVolume(SoundPart.Click, settings.BandVolume / 100.0);
        ApplyVolume();
    }

    /// <summary>The Windows volume mixer has no say over ASIO, so we need a volume of our own.</summary>
    public int MasterVolume
    {
        get => settings.Volume;
        set
        {
            settings.Volume = value;
            ApplyVolume();
        }
    }

    private void ApplyVolume() => engine.Master = Math.Pow(settings.Volume / 70.0, 2);

    public static string OctaveName(int octave) => octave == 0 ? "normal octave" : $"{octave:+0;-0} octave{(Math.Abs(octave) > 1 ? "s" : "")}";

    public string Title(bool left)
    {
        var octave = left ? settings.LeftOctave : settings.RightOctave;
        var sound = settings.OwnSound ? Chosen(left)?.Name ?? "no sounds" : "other software";
        return $"{(left ? "Left" : "Right")}: {sound}, {OctaveName(octave)}";
    }

    private static ToolStripMenuItem Item(string text, bool isChecked, Action click) => new(text, null, (_, _) => click()) { Checked = isChecked };

    public void Fill(ToolStripItemCollection items, bool left)
    {
        items.Clear();
        if (settings.OwnSound && all.Count > 0)
        {
            var chosen = Chosen(left);
            ToolStripMenuItem Sound(Instrument sound) => Item(sound.Name, sound == chosen, () => change(() =>
            {
                if (left) settings.LeftSound = sound.Key; else settings.RightSound = sound.Key;
                if (!settings.RecentSounds.Contains(sound.Key)) settings.RecentSounds = [sound.Key, .. settings.RecentSounds.Take(RecentCount - 1)];
            }));
            foreach (var recent in settings.RecentSounds.Select(Find).OfType<Instrument>()) items.Add(Sound(recent));
            items.Add(new ToolStripSeparator());
            foreach (var group in all.GroupBy(i => i.GroupIndex).OrderBy(g => g.Key))
            {
                var menu = new ToolStripMenuItem(group.First().Group) { Checked = group.Contains(chosen) };
                foreach (var sound in group) menu.DropDownItems.Add(Sound(sound));
                items.Add(menu);
            }
            items.Add(new ToolStripSeparator());
            items.Add(Volume("Volume", left ? settings.LeftVolume : settings.RightVolume, v => { if (left) settings.LeftVolume = v; else settings.RightVolume = v; }));
        }
        var octaves = new ToolStripMenuItem("Octave");
        var current = left ? settings.LeftOctave : settings.RightOctave;
        for (var o = MidiRouter.HighestOctave; o >= MidiRouter.LowestOctave; o--)
        {
            var octave = o;
            octaves.DropDownItems.Add(Item(OctaveName(octave), octave == current, () => change(() => { if (left) settings.LeftOctave = octave; else settings.RightOctave = octave; })));
        }
        items.Add(octaves);
        items.Add(Source());
    }

    private ToolStripMenuItem Volume(string name, int current, Action<int> set)
    {
        var menu = new ToolStripMenuItem($"{name}: {current}%");
        foreach (var percent in new[] { 200, 150, 125, 100, 85, 70, 60, 50, 35, 20 })
            menu.DropDownItems.Add(Item($"{percent}%", percent == current, () => change(() => set(percent))));
        return menu;
    }

    /// <summary>Who makes the sound, and through which driver.</summary>
    public ToolStripMenuItem Source()
    {
        var menu = new ToolStripMenuItem("Sound comes from");
        menu.DropDownItems.Add(Item("ChordGenius itself", settings.OwnSound, () => change(() => settings.OwnSound = true)));
        menu.DropDownItems.Add(Item("Other software, through MIDI (Ableton Live...)", !settings.OwnSound, () => change(() => settings.OwnSound = false)));
        if (!settings.OwnSound) return menu;
        menu.DropDownItems.Add(new ToolStripSeparator());
        menu.DropDownItems.Add(Volume("Band and metronome", settings.BandVolume, v => settings.BandVolume = v));
        var drivers = new ToolStripMenuItem("Audio driver");
        drivers.DropDownItems.Add(Item("First one that works", settings.AudioDriver.Length == 0, () => change(() => settings.AudioDriver = "")));
        foreach (var name in NAudio.Wave.AsioOut.GetDriverNames()) drivers.DropDownItems.Add(Item(name, settings.AudioDriver == name, () => change(() => settings.AudioDriver = name)));
        menu.DropDownItems.Add(drivers);
        menu.DropDownItems.Add(Item("Open the sounds folder (add your own .sf2 files)", false, () =>
        {
            Directory.CreateDirectory(Folder);
            System.Diagnostics.Process.Start("explorer.exe", $"\"{Folder}\"");
        }));
        menu.DropDownItems.Add(new ToolStripMenuItem(Status()) { Enabled = false });
        return menu;
    }

    public string Status() => engine.Running
        ? $"{engine.Driver}: {engine.DelayMs:0.0} ms delay, {(engine.Late == 0 ? "no hiccups" : $"{engine.Late} hiccup{(engine.Late == 1 ? "" : "s")}")}"
        : engine.Problem ?? "not running";
}
