using System.Drawing.Drawing2D;
using ChordGenius.Core;
using ChordGenius.Core.Practice;
using ChordGenius.Core.Sound;
using ChordGenius.Practice;
using Microsoft.Win32;

namespace ChordGenius;

/// <summary>Small window with the current chord. Closing it keeps the program running in the tray.</summary>
internal sealed class MainForm : Form
{
    private const string PortName = "ChordGenius";
    private const string InternalPortName = "ChordGenius internal";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private static readonly Guid PortId = new("b0f3a7c2-52d4-4c0b-8f43-2f6f6f0d9a11");
    private static readonly string[] NoteNames = ["C", "C#", "D", "Eb", "E", "F", "F#", "G", "Ab", "A", "Bb", "B"];

    private readonly Settings settings = Settings.Load();
    private readonly ChordService service = new();
    private readonly SoundClient engine = new();
    private readonly SoundMenu sounds;
    private string openedDriver = "";
    private long nextSoundTry;
    private int soundNews;
    private bool soundOn;
    private readonly NotifyIcon tray;
    // Not a Windows Forms timer: those never get a turn while the practice window is drawing non-stop
    private readonly System.Threading.Timer watch;
    private readonly System.Threading.Timer? soundLog;
    private readonly Label chordLabel = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI Semibold", 54), Text = "–" };
    private readonly Label statusLabel = new() { Dock = DockStyle.Bottom, Height = 52, TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI", 9.5f) };
    private bool assistOn = true;
    private bool learning;
    private bool exiting;
    private PracticeForm? practice;
    private bool openingPractice;
    private string? problem;
    private string? lightsProblem;
    private readonly Lock lightsLock = new();

    public MainForm(bool openPractice)
    {
        if (openPractice) Shown += (_, _) => OpenPractice();
        Text = "ChordGenius";
        Icon = DrawIcon();
        ClientSize = new Size(320, 240);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        var practiceButton = new Button { Text = "Practice a song", Dock = DockStyle.Bottom, Height = 40, FlatStyle = FlatStyle.System };
        practiceButton.Click += (_, _) => OpenPractice();
        Controls.Add(chordLabel);
        Controls.Add(practiceButton);
        Controls.Add(statusLabel);

        var menu = new ContextMenuStrip();
        menu.Opening += (_, e) => { BuildMenu(menu); e.Cancel = false; };
        ContextMenuStrip = menu;
        tray = new NotifyIcon { Icon = Icon, Text = "ChordGenius", Visible = true, ContextMenuStrip = menu };
        tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowWindow(); };

        sounds = new SoundMenu(settings, engine, Change);
        engine.Changed += () => { if (IsHandleCreated && Interlocked.Exchange(ref soundNews, 1) == 0) OnUi(SoundChanged); };

        service.ChordChanged += chord => OnUi(() => chordLabel.Text = chord?.Name ?? "–");
        Apply();
        // The router has already changed; applying the settings again would cut off the notes being played
        service.RightOctaveChanged += octave => OnUi(() => { settings.RightOctave = octave; settings.Save(); ShowStatus(); });
        WindowPlace.Remember(this, settings.MainWindow, place => { settings.MainWindow = place; settings.Save(); });
        Connect();
        watch = new System.Threading.Timer(_ => OnUi(Connect), null, 2000, 2000);
        // For looking for hiccups: a line every few seconds about how the sound is doing
        if (Environment.GetEnvironmentVariable("CHORDGENIUS_SOUNDLOG") is { Length: > 0 } log)
            soundLog = new System.Threading.Timer(_ => File.AppendAllText(log, $"{DateTime.Now:HH:mm:ss} {sounds.Status()}, slowest block {engine.SlowestRenderMs:0.00} ms, longest gap {engine.LongestGapMs:0.00} ms, band {engine.HasBand}, gen0 {GC.CollectionCount(0)} gen2 {GC.CollectionCount(2)}, {engine.Problem}\n"), null, 1000, 3000);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing && !exiting)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        watch.Dispose();
        soundLog?.Dispose();
        practice?.Close();
        tray.Dispose();
        service.Dispose();
        engine.Dispose();
        base.OnFormClosing(e);
    }

    /// <summary>Makes sure our port exists and the keyboard is open; also picks up replugged keyboards.</summary>
    private void Connect()
    {
        problem = null;
        try
        {
            if (!WinMidi.Outputs().Contains(InternalPortName))
            {
                var answer = LoopbackPort.Create(PortId, InternalPortName, PortName, "CHORDGENIUS");
                if (!LoopbackPort.Succeeded(answer) && !WinMidi.Outputs().Contains(InternalPortName))
                    throw new InvalidOperationException("Windows would not create the MIDI port: " + answer);
            }
            if (!service.OutputOpen && WinMidi.Outputs().Contains(InternalPortName)) service.OpenOutput(InternalPortName);

            ConnectSound();

            var keyboards = Keyboards();
            var wanted = settings.Keyboard.Length > 0 ? keyboards.FirstOrDefault(k => k == settings.Keyboard) : keyboards.FirstOrDefault();
            if (service.InputName != wanted)
            {
                service.CloseInput();
                if (wanted is not null)
                {
                    service.OpenInput(wanted);
                    UpdateLights();
                    _ = NormaliseOctave();
                }
            }
        }
        catch (Exception e)
        {
            problem = e.Message; // shown in the window; the next tick tries again
        }
        ShowStatus();
    }

    /// <summary>Starts the sound if we make it ourselves, and tries again later if that failed.</summary>
    private void ConnectSound()
    {
        const int pause = 10_000;
        sounds.Apply();
        if (engine.Running != soundOn) SoundChanged(); // the news may have come before there was a window
        var wanted = settings.OwnSound && sounds.HasSounds;
        if (!wanted)
        {
            if (engine.Running) engine.Stop();
            return;
        }
        if (openedDriver != settings.AudioDriver) nextSoundTry = 0;
        else if (engine.Running) return;
        if (Environment.TickCount64 < nextSoundTry) return;
        nextSoundTry = Environment.TickCount64 + pause;
        openedDriver = settings.AudioDriver;
        engine.Start(settings.AudioDriver);
    }

    private void SoundChanged()
    {
        soundNews = 0;
        soundOn = engine.Running;
        service.SendTo(engine.Running ? engine.Play : null);
        practice?.SoundChanged();
        ShowStatus();
    }

    private static List<string> Keyboards() => WinMidi.Inputs().Where(n => !n.StartsWith("ChordGenius", StringComparison.Ordinal)).Distinct().ToList();

    private void ShowStatus() => statusLabel.Text =
        problem ?? (settings.OwnSound && engine.Problem is { } silent ? $"Sound: {silent}" : null) ?? lightsProblem ?? (learning ? "Press the first key for your right hand"
        : service.InputName is null ? (settings.Keyboard.Length > 0 ? $"Waiting for {settings.Keyboard}" : "No MIDI keyboard found")
        : assistOn ? $"{service.InputName}\nChords below {KeyName(settings.Split)}  ·  {(settings.RightOctave == 0 ? "right-click for options" : $"right hand {settings.RightOctave:+0;-0} octave")}"
        : $"{service.InputName}\nChord assist is off");

    private static string KeyName(int note) => $"{NoteNames[note % 12]}{note / 12 - 1}";

    private void Apply()
    {
        // A song being practised may need the split point somewhere else
        var (split, bass, hold, settle, on) = (practice?.SongSplit ?? settings.Split, settings.Bass, settings.Hold, settings.SettleMs, assistOn);
        var (leftOctave, rightOctave) = (settings.LeftOctave, settings.RightOctave);
        var (maxTouch, chordPercent) = (settings.MaxTouch, settings.ChordPercent);
        service.Configure(router =>
        {
            router.SetEnabled(on);
            router.LeftOctave = leftOctave;
            router.RightOctave = rightOctave;
            router.Split = split;
            router.MaxTouch = maxTouch;
            router.ChordPercent = chordPercent;
            router.Chords.Bass = bass;
            router.Chords.Hold = hold;
            router.Chords.SettleMs = settle;
        });
    }

    private void Change(Action change)
    {
        change();
        settings.Save();
        Apply();
        Connect();
        practice?.SoundChanged();
    }

    /// <summary>Runs in the background, because asking the keyboard for its settings takes a moment.</summary>
    private void UpdateLights()
    {
        if (service.InputName is not { } keyboard || !RoliLights.Supports(keyboard)) return;
        var (look, brightness, original) = (settings.RoliLook, settings.RoliBrightness, settings.RoliOriginal.ToDictionary());
        Task.Run(() =>
        {
            lock (lightsLock)
            {
                try
                {
                    using var lights = new RoliLights(keyboard);
                    if (original.Count < RoliLights.Items.Count)
                    {
                        original = lights.Read(RoliLights.Items);
                        if (original.Count < RoliLights.Items.Count) throw new InvalidOperationException("the Roli did not report its light settings");
                        OnUi(() => { settings.RoliOriginal = original; settings.Save(); });
                    }
                    var wanted = look switch
                    {
                        "Off" => RoliLights.Look(keys: 0x000000, roots: 0x000000, brightness),
                        "Dark" => RoliLights.Look(keys: 0x000000, roots: 0x401808, brightness),
                        "Dim" => RoliLights.Look(keys: 0x1C1812, roots: 0x601C08, brightness),
                        _ => original,
                    };
                    if (!lights.Apply(wanted)) throw new InvalidOperationException("the Roli did not confirm its new light settings");
                    OnUi(() => { lightsProblem = null; ShowStatus(); });
                }
                catch (Exception e)
                {
                    OnUi(() => { lightsProblem = $"Lights: {e.Message}"; ShowStatus(); });
                }
            }
        });
    }

    private void ChangeLights(Action change)
    {
        change();
        settings.Save();
        UpdateLights();
    }

    /// <summary>Puts a Roli back in its normal octave. The split point moves along, so it stays on the same physical key.</summary>
    private async Task NormaliseOctave()
    {
        if (service.InputName is not { } keyboard || !RoliLights.Supports(keyboard)) return;
        try
        {
            var moved = await Task.Run(() =>
            {
                lock (lightsLock) return service.ResetRoliOctave();
            });
            if (moved == 0) return;
            var range = KeyRange.Of(keyboard);
            if (range.Contains(settings.Split + moved) && !range.Contains(settings.Split)) Change(() => settings.Split += moved);
        }
        catch (InvalidOperationException e)
        {
            lightsProblem = $"Octave: {e.Message}";
            ShowStatus();
        }
    }

    private async void OpenPractice()
    {
        if (openingPractice) return;
        openingPractice = true;
        try
        {
            if (practice is null) await NormaliseOctave();
            ShowPractice();
        }
        finally { openingPractice = false; }
    }

    private void ShowPractice()
    {
        if (practice is not null)
        {
            if (practice.WindowState == FormWindowState.Minimized) practice.WindowState = FormWindowState.Normal;
            practice.Activate();
            return;
        }
        settings.Practice.Split = settings.Split;
        settings.Practice.Save = settings.Save;
        settings.Practice.RightOctave = () => settings.RightOctave;
        practice = new PracticeForm(service, settings.Practice, engine, sounds) { Icon = Icon };
        practice.FormClosed += (_, _) =>
        {
            practice = null;
            Apply(); // the song may have moved the split point
        };
        practice.Show();
    }

    private void LearnSplit()
    {
        learning = true;
        ShowWindow();
        ShowStatus();
        service.Configure(router => router.LearnSplit = key => OnUi(() => { learning = false; Change(() => settings.Split = key); }));
    }

    private void BuildMenu(ContextMenuStrip menu)
    {
        menu.Items.Clear();
        ToolStripMenuItem Item(string text, bool isChecked, Action click) => new(text, null, (_, _) => click()) { Checked = isChecked };

        menu.Items.Add(Item("Practice a song...", false, OpenPractice));
        menu.Items.Add(Item("Show window", false, ShowWindow));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Item("Chord assist", assistOn, () => Change(() => assistOn = !assistOn)));
        menu.Items.Add(Item("Add bass note", settings.Bass, () => Change(() => settings.Bass = !settings.Bass)));
        menu.Items.Add(Item("Keep chord sounding after release", settings.Hold, () => Change(() => settings.Hold = !settings.Hold)));
        menu.Items.Add(Item($"Set split point (now {KeyName(settings.Split)})...", false, LearnSplit));

        foreach (var left in new[] { false, true })
        {
            var hand = new ToolStripMenuItem(sounds.Title(left));
            sounds.Fill(hand.DropDownItems, left);
            menu.Items.Add(hand);
        }

        var touch = new ToolStripMenuItem("Hardest key press");
        foreach (var (text, max) in new[] { ("Full strength", 127), ("Normal", 100), ("Soft", 85) })
            touch.DropDownItems.Add(Item(text, settings.MaxTouch == max, () => Change(() => settings.MaxTouch = max)));
        menu.Items.Add(touch);

        var chordStrength = new ToolStripMenuItem("Chord strength");
        foreach (var percent in new[] { 100, 80, 65, 50 })
            chordStrength.DropDownItems.Add(Item($"{percent}%", settings.ChordPercent == percent, () => Change(() => settings.ChordPercent = percent)));
        menu.Items.Add(chordStrength);

        var timing = new ToolStripMenuItem("Wait for all fingers");
        foreach (var (text, ms) in new[] { ("Not at all, correct afterwards", 0), ("Short (10 ms)", 10), ("Normal (20 ms)", 20), ("Long (35 ms)", 35) })
            timing.DropDownItems.Add(Item(text, settings.SettleMs == ms, () => Change(() => settings.SettleMs = ms)));
        menu.Items.Add(timing);

        var keyboard = new ToolStripMenuItem("Keyboard");
        keyboard.DropDownItems.Add(Item("First one found", settings.Keyboard.Length == 0, () => Change(() => settings.Keyboard = "")));
        foreach (var name in Keyboards())
            keyboard.DropDownItems.Add(Item(name, settings.Keyboard == name, () => Change(() => settings.Keyboard = name)));
        menu.Items.Add(keyboard);

        if (service.InputName is { } name0 && RoliLights.Supports(name0))
        {
            var lights = new ToolStripMenuItem("Roli lights");
            foreach (var (text, look) in new[] { ("Off, only pressed keys light up", "Off"), ("Dark, only the C's glow", "Dark"), ("Dim", "Dim"), ("As Roli had it", "Original") })
                lights.DropDownItems.Add(Item(text, settings.RoliLook == look, () => ChangeLights(() => settings.RoliLook = look)));
            lights.DropDownItems.Add(new ToolStripSeparator());
            foreach (var percent in new[] { 100, 50, 25, 10 })
            {
                var item = Item($"Brightness {percent}%", settings.RoliBrightness == percent, () => ChangeLights(() => settings.RoliBrightness = percent));
                item.Enabled = settings.RoliLook != "Original";
                lights.DropDownItems.Add(item);
            }
            menu.Items.Add(lights);
        }

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Item("Start with Windows", StartsWithWindows(), ToggleStartWithWindows));
        menu.Items.Add(Item("Exit", false, () => { exiting = true; Close(); }));
    }

    private static bool StartsWithWindows()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue("ChordGenius") is not null;
    }

    private static void ToggleStartWithWindows()
    {
        var on = !StartsWithWindows();
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) key.SetValue("ChordGenius", $"\"{Environment.ProcessPath}\"");
        else key.DeleteValue("ChordGenius", throwOnMissingValue: false);
    }

    private void ShowWindow()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    private void OnUi(Action action)
    {
        if (IsHandleCreated && !IsDisposed) BeginInvoke(action);
    }

    /// <summary>Three piano keys, one of them pressed.</summary>
    private static Icon DrawIcon()
    {
        using var bitmap = new Bitmap(64, 64);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var accent = new SolidBrush(Color.FromArgb(124, 92, 255));
            using var dark = new SolidBrush(Color.FromArgb(28, 28, 36));
            g.FillRectangle(dark, 2, 4, 60, 56);
            g.FillRectangle(Brushes.White, 5, 7, 17, 50);
            g.FillRectangle(accent, 24, 7, 17, 50);
            g.FillRectangle(Brushes.White, 43, 7, 16, 50);
            g.FillRectangle(dark, 17, 4, 12, 32);
            g.FillRectangle(dark, 36, 4, 12, 32);
        }
        return Icon.FromHandle(bitmap.GetHicon());
    }
}
