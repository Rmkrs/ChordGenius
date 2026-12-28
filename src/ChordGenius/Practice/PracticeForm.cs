using System.Diagnostics;
using ChordGenius.Core;
using ChordGenius.Core.Practice;
using ChordGenius.Core.Sound;
using SkiaSharp.Views.Desktop;

namespace ChordGenius.Practice;

/// <summary>The window with the falling notes. Redraws at the full speed of the monitor.</summary>
internal sealed class PracticeForm : Form
{
    private const string Filter = "Songs|*.mid;*.midi;*.kar;*.musicxml;*.mxl;*.xml;*.txt|All files|*.*";
    private readonly ChordService service;
    private readonly PracticeSettings settings;
    private readonly PracticePlayer player;
    private readonly SoundClient engine;
    private readonly SoundMenu sounds;
    private readonly PracticeView view = new();
    private readonly SKGLControl canvas = new() { Dock = DockStyle.Fill };
    private readonly ToolStrip bar = new() { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(8, 4, 8, 4), Font = new Font("Segoe UI", 10.5f) };
    private readonly ToolStripButton playButton = new("Play");
    private readonly ToolStripDropDownButton songMenu = new("Song"), modeMenu = new(), speedMenu = new(), trackMenu = new("Melody"), handsMenu = new("Hands"), leftMenu = new(), rightMenu = new(), timingMenu = new(), loopMenu = new();
    private readonly ToolStripButton historyButton = new("History");
    private readonly ToolStripButton backingButton = new() { CheckOnClick = true };
    private readonly ToolStripSplitButton metronomeMenu = new();
    private readonly HistoryView history = new();
    private readonly TakeStore store = new(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ChordGenius", "history"),
        file => Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(file, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin));
    private List<Take> takes = [];
    private List<MasteredLoop> mastered = [];
    private Take? selected, replaying;
    private bool showHistory;
    private Song? song;
    private int melodyTrack;
    private string? openedKeyboard;
    private string? problem;
    private const int NextFrameMessage = 0x8000 + 77; // from the range that Windows leaves to programs
    private bool inStepWithScreen, nextFrameAsked;
    private int shownOctave = int.MinValue;
    private readonly Stopwatch frameClock = Stopwatch.StartNew();
    private int frames;

    public PracticeForm(ChordService service, PracticeSettings settings, SoundClient engine, SoundMenu sounds)
    {
        (this.engine, this.sounds) = (engine, sounds);
        this.service = service;
        this.settings = settings;
        player = new PracticePlayer(service, engine);
        Text = "ChordGenius - Practice";
        MinimumSize = new Size(900, 560);
        ClientSize = new Size(1500, 860);
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;
        AllowDrop = true;

        foreach (ToolStripItem item in new ToolStripItem[] { songMenu, new ToolStripSeparator(), playButton, new ToolStripButton("Restart", null, (_, _) => Restart()), new ToolStripSeparator(), modeMenu, speedMenu, loopMenu, timingMenu, handsMenu, trackMenu, leftMenu, rightMenu, backingButton, metronomeMenu, new ToolStripSeparator(), historyButton })
        {
            item.DisplayStyle = ToolStripItemDisplayStyle.Text;
            item.Margin = new Padding(2, 0, 2, 0);
            bar.Items.Add(item);
        }
        playButton.Click += (_, _) => TogglePause();
        historyButton.Click += (_, _) => ToggleHistory();
        player.TakeFinished += take => { if (IsHandleCreated && !IsDisposed) BeginInvoke(() => Keep(take)); };
        ShowOnOff(backingButton, "Backing");
        backingButton.Checked = settings.Backing;
        backingButton.CheckedChanged += (_, _) => { settings.Backing = backingButton.Checked; ApplyOptions(); };
        metronomeMenu.ButtonClick += (_, _) => ToggleMetronome();
        metronomeMenu.DropDownOpening += (_, _) => FillMetronome();
        FillMetronome();
        foreach (var (menu, fill) in new (ToolStripDropDownButton, Action)[] { (songMenu, FillSongs), (modeMenu, FillModes), (speedMenu, FillSpeeds), (timingMenu, FillTimings), (loopMenu, FillLoops), (trackMenu, FillTracks), (handsMenu, FillHands), (leftMenu, () => sounds.Fill(leftMenu.DropDownItems, left: true)), (rightMenu, () => sounds.Fill(rightMenu.DropDownItems, left: false)) })
        {
            fill();
            menu.DropDownOpening += (_, _) => fill();
        }
        Controls.Add(canvas);
        Controls.Add(bar);
        bar.Dock = DockStyle.Top;

        canvas.PaintSurface += (_, e) => Draw(e.Surface.Canvas, e.BackendRenderTarget.Width, e.BackendRenderTarget.Height);
        canvas.MouseWheel += (_, e) =>
        {
            if (showHistory) history.Scroll(Math.Sign(e.Delta));
            else view.Ahead = settings.Ahead = Math.Clamp(view.Ahead * (e.Delta > 0 ? 0.9 : 1.1), 1, 10);
        };
        canvas.MouseDown += (_, e) => { if (showHistory) history.StartDrag(e.X, e.Y); };
        canvas.MouseUp += (_, _) => { if (history.EndDrag() is { } piece && showHistory) StartLoop(piece); };
        canvas.MouseClick += (_, e) =>
        {
            if (!showHistory) TogglePause();
            else if (!history.Dragging) ClickHistory(e.X, e.Y);
        };
        player.LoopDone += round => { if (IsHandleCreated && !IsDisposed) BeginInvoke(() => ShowRound(round)); };
        canvas.MouseMove += (_, e) =>
        {
            history.Mouse = new SkiaSharp.SKPoint(e.X, e.Y);
            canvas.Cursor = showHistory && history.At(e.X, e.Y) is not null ? Cursors.Hand : Cursors.Default;
        };
        canvas.MouseLeave += (_, _) => history.Mouse = new SkiaSharp.SKPoint(-1, -1);
        DragEnter += (_, e) => e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true ? DragDropEffects.Copy : DragDropEffects.None;
        DragDrop += (_, e) => { if (e.Data?.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files) OpenFile(files[0]); };
        view.Ahead = settings.Ahead;
        WindowPlace.Remember(this, settings.Window, place => { settings.Window = place; settings.Save(); });
        service.RoliButton += OnRoliButton;

        if (settings.LastSong is { Length: > 0 } last && File.Exists(last)) OpenFile(last);
        if (song is null) OpenSong(BuiltInSongs.All.FirstOrDefault(s => s.Title == settings.LastSong) ?? BuiltInSongs.All[0], null);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (showHistory)
        {
            switch (keyData)
            {
                case Keys.Escape: ToggleHistory(); return true;
                case Keys.Up: SelectNext(-1); return true;
                case Keys.Down: SelectNext(1); return true;
                case Keys.Enter when selected is not null: StartReplay(selected, null); return true;
                case Keys.Delete when selected is not null: Remove(selected); return true;
            }
        }
        switch (keyData)
        {
            case Keys.H: ToggleHistory(); return true;
            case Keys.M: ToggleMetronome(); return true;
            case Keys.L: if (Looping) StopLoop(); else LoopHere(2); return true;
            case Keys.Escape when replaying is not null: ToggleHistory(); return true;
            case Keys.Escape when Looping: StopLoop(); return true;
            case Keys.Space: TogglePause(); return true;
            case Keys.Home: Restart(); return true;
            case Keys.Left: Jump(-1); return true;
            case Keys.Right: Jump(1); return true;
            case Keys.Up: SetSpeed(Math.Min(1.5, ShownSpeed + 0.05)); return true;
            case Keys.Down: SetSpeed(Math.Max(0.25, ShownSpeed - 0.05)); return true;
            case Keys.F11: ToggleFullScreen(); return true;
            case Keys.Escape when FormBorderStyle == FormBorderStyle.None: ToggleFullScreen(); return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        service.RoliButton -= OnRoliButton;
        player.Dispose();
        settings.Save();
        view.Dispose();
        history.Dispose();
        base.OnFormClosed(e);
    }

    private void Draw(SkiaSharp.SKCanvas target, int width, int height)
    {
        if (!inStepWithScreen && canvas.Context is { } context)
        {
            context.SwapInterval = 1; // wait for the monitor instead of drawing as fast as possible
            inStepWithScreen = true;
        }
        if (settings.RightOctave() != shownOctave)
        {
            if (shownOctave != int.MinValue) view.Notice($"Right hand: {SoundMenu.OctaveName(settings.RightOctave())}");
            shownOctave = settings.RightOctave();
            ShowSounds();
        }
        view.OnRoli = service.InputName is { } name && RoliLights.Supports(name);
        // Another keyboard was plugged in: lay the song out again for its size
        if (service.InputName is { } keyboard && keyboard != openedKeyboard && song is not null) Arrange();
        if (problem is not null) view.DrawMessage(target, width, height, "That didn't work", problem);
        else if (showHistory) history.Draw(target, width, height, song?.Title ?? "", takes, selected, DateTime.Now, song?.Bars ?? []);
        else player.With((session, now) => { session.Update(now); view.Draw(target, width, height, session, now); });
        if (replaying is not null && !showHistory && player.With((s, _) => s.Finished)) ShowHistory(replaying);
        var playing = player.With((s, _) => !s.Paused && !s.Finished);
        var text = playing ? "Pause" : "Play";
        if (playButton.Text != text) playButton.Text = text;
        Obey(roli.Due(service.Now));
        frames++;
        if (Environment.GetEnvironmentVariable("CHORDGENIUS_FPS") is not null && frameClock.ElapsedMilliseconds > 1000)
        {
            Text = $"{song?.Title} - ChordGenius - {frames * 1000.0 / frameClock.ElapsedMilliseconds:0} fps";
            frames = 0;
            frameClock.Restart();
        }
        if (WindowState != FormWindowState.Minimized && IsHandleCreated && !nextFrameAsked)
        {
            nextFrameAsked = true; // one at a time, also when Windows wants a picture in between
            FairTurns.Later(this, NextFrameMessage);
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg != NextFrameMessage)
        {
            base.WndProc(ref m);
            return;
        }
        nextFrameAsked = false;
        FairTurns.Give();
        if (!nextFrameAsked) canvas.Invalidate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        canvas.Invalidate(); // drawing stops while minimised
    }

    private void OpenFile(string path)
    {
        try { OpenSong(Song.Load(path), path); }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or FormatException or OverflowException or ArgumentException)
        {
            problem = $"{Path.GetFileName(path)}: {e.Message}";
        }
    }

    private void OpenSong(Song opened, string? path)
    {
        problem = null;
        song = opened;
        melodyTrack = opened.GuessMelody();
        settings.LastSong = path ?? opened.Title;
        if (path is not null) settings.Recent = [path, .. settings.Recent.Where(r => r != path).Take(9)];
        settings.Save();
        try { takes = store.Load(song); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { takes = []; }
        mastered = store.LoadLoops(song);
        selected = takes.FirstOrDefault();
        history.Open();
        ShowRecord();
        Arrange();
    }

    private void ShowRecord() => view.Record = takes.Count > 0 ? takes.Max(t => t.Card.Score) : 0;

    /// <summary>A round is complete: add it to the history.</summary>
    private void Keep(Take take)
    {
        if (song is null) return;
        view.IsNewRecord = take.Card.Score > view.Record;
        takes.Insert(0, take);
        selected = take;
        ShowRecord();
        try { store.Save(song, take); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { view.Notice($"This round could not be saved: {e.Message}"); }
    }

    private void ToggleHistory()
    {
        if (showHistory) CloseHistory(); else ShowHistory(replaying ?? selected);
    }

    private void ShowHistory(Take? take)
    {
        if (replaying is not null) Arrange(); // back to the player's own round
        else player.With((s, now) => { if (!s.Finished) s.SetPaused(true, now); });
        problem = null;
        selected = take is not null && takes.Contains(take) ? take : takes.FirstOrDefault();
        showHistory = true;
    }

    private void CloseHistory()
    {
        showHistory = false;
        canvas.Cursor = Cursors.Default;
    }

    private void SelectNext(int step)
    {
        if (selected is null || takes.Count == 0) return;
        selected = takes[Math.Clamp(takes.IndexOf(selected) + step, 0, takes.Count - 1)];
    }

    private void ClickHistory(int x, int y)
    {
        if (history.At(x, y) is not { } clicked) return;
        switch (clicked.Action)
        {
            case HistoryAction.Close: CloseHistory(); break;
            case HistoryAction.Select: selected = clicked.Take; break;
            case HistoryAction.Remove when clicked.Take is not null: Remove(clicked.Take); break;
            case HistoryAction.RemoveAll:
                if (MessageBox.Show(this, $"Remove all {takes.Count} rounds of {song?.Title}? They go to the recycle bin.", "ChordGenius", MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.OK)
                    foreach (var take in takes.ToList()) if (!Remove(take)) break;
                break;
            case HistoryAction.Replay when clicked.Take is not null: StartReplay(clicked.Take, clicked.At > 0 ? clicked.At : null); break;
        }
    }

    private bool Remove(Take take)
    {
        try { store.Remove(take); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            MessageBox.Show(this, e.Message, "ChordGenius", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
        var index = takes.IndexOf(take);
        takes.Remove(take);
        if (selected == take) selected = takes.Count == 0 ? null : takes[Math.Clamp(index, 0, takes.Count - 1)];
        ShowRecord();
        return true;
    }

    private void StartReplay(Take take, double? from)
    {
        if (song is null) return;
        CloseHistory();
        replaying = take;
        view.ReplayTitle = $"{HistoryView.When(take.At, DateTime.Now)}  ·  {HistoryView.SpeedOf(take)}  ·  {take.Card.Score:N0} points";
        player.Open(take.Arrange(song), take);
        player.With((s, now) =>
        {
            s.BackingLead = BackingLead;
            s.PictureDelay = settings.PressBeforeLineMs / 1000.0;
            if (from is { } position) s.Seek(position);
            s.SetPaused(false, now);
        });
        SetBacking();
        FillSpeeds();
    }

    private double ShownSpeed => replaying is not null ? player.With((s, _) => s.ReplayPace) : Looping ? player.With((s, _) => s.Speed) : settings.Speed;

    private bool Looping => player.With((s, _) => s.Loop is not null);

    /// <summary>Repeats a piece of the song: slowly at first, and faster every time it goes well.</summary>
    private void StartLoop(LoopRange piece)
    {
        CloseHistory();
        EndReplay();
        if (settings.Mode == PracticeMode.Listen) settings.Mode = PracticeMode.Learn;
        ApplyOptions();
        player.With((s, now) =>
        {
            s.SetLoop(piece, settings.LoopSpeed);
            s.SetPaused(false, now);
        });
        FillSpeeds();
        FillLoops();
    }

    private bool LoopIsDone => player.With((s, _) => s is { LoopMastered: true, Paused: true });

    private void OnceMore()
    {
        CloseHistory();
        player.With((s, now) => s.SetPaused(false, now));
    }

    private TroubleSpot? NextSpot()
    {
        if (song is null || takes.Count == 0 || player.With((s, _) => s.Loop) is not { } loop) return null;
        return TroubleSpots.Next(TroubleSpots.Find(takes, song.Bars, song.Length), mastered, takes[0].At, loop);
    }

    /// <summary>On to the next trouble spot. When there are none left: the whole song, to prove it.</summary>
    private void AfterLoop()
    {
        if (NextSpot() is { } next)
        {
            StartLoop(next.Range);
            return;
        }
        StopLoop();
        player.With((s, now) =>
        {
            s.Restart();
            s.SetPaused(false, now);
        });
    }

    private void StopLoop()
    {
        player.With((s, now) =>
        {
            s.SetPaused(true, now);
            s.SetLoop(null, settings.Speed);
        });
        FillSpeeds();
        FillLoops();
    }

    private void LoopHere(int count)
    {
        if (song is null || song.Bars.Count == 0) return;
        var here = player.With((s, _) => Math.Max(0, s.Position));
        // What just went wrong lies behind us, so the bar before this one comes along
        var bar = Math.Max(0, song.Bars.Count(b => b <= here + 0.05) - 1 - (count - 1));
        StartLoop(new LoopRange(song.Bars[bar], bar + count < song.Bars.Count ? song.Bars[bar + count] : song.Length));
    }

    private void ShowRound(LoopRound round)
    {
        if (!Looping || round.Total == 0) return;
        var how = round.Good == round.Total ? round.NextSpeed > round.Speed ? $"Clean!  Now {round.NextSpeed * 100:0}%" : round.Speed >= 1 ? $"All {round.Total} at full speed!" : "Clean!"
            : round.NextSpeed < round.Speed ? $"{round.Good} of {round.Total}  ·  a bit slower, {round.NextSpeed * 100:0}%" : $"{round.Good} of {round.Total}  ·  once more";
        view.Notice(how);
        FillSpeeds();
        if (round.Good < round.Total || round.Speed < 1 || song is null || player.With((s, _) => s.Loop) is not { } piece) return;
        try { mastered = store.SaveLoop(song, new MasteredLoop(piece.From, piece.To, DateTime.Now)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            mastered.Add(new MasteredLoop(piece.From, piece.To, DateTime.Now)); // still counts for now
            view.Notice($"This loop could not be saved: {e.Message}");
        }
        view.NextLoop = NextSpot()?.Range.Name(song.Bars);
    }

    private void FillLoops()
    {
        loopMenu.DropDownItems.Clear();
        var loop = player.With((s, _) => s.Loop);
        loopMenu.Text = $"Loop: {(loop is null || song is null ? "off" : loop.Name(song.Bars))}";
        if (loop is not null)
        {
            loopMenu.DropDownItems.Add(Item("Stop (L)", false, StopLoop));
            loopMenu.DropDownItems.Add(new ToolStripSeparator());
        }
        if (song is null || song.Bars.Count == 0) return;
        loopMenu.DropDownItems.Add(Item("The last 2 bars (L)", false, () => LoopHere(2)));
        loopMenu.DropDownItems.Add(Item("The last 4 bars", false, () => LoopHere(4)));
        var spots = TroubleSpots.Find(takes, song.Bars, song.Length);
        if (spots.Count > 0) loopMenu.DropDownItems.Add(new ToolStripSeparator());
        foreach (var spot in spots)
        {
            var done = MasteredLoop.Latest(mastered, spot.Range);
            // The spot is still here, so a round that was played after the loop went wrong again
            var again = done is not null && done.At < takes[0].At;
            var item = Item($"Trouble spot: {spot.Range.Name(song.Bars)}  (missed {spot.Missed} of {spot.Played} notes)" +
                (done is null ? "" : again ? "   looped, but missed again" : $"   \u2713 looped {HistoryView.When(done.At, DateTime.Now)}"), loop == spot.Range, () => StartLoop(spot.Range));
            if (done is not null) item.ForeColor = again ? Color.Orange : Color.FromArgb(0x6C, 0xF2, 0x9A);
            loopMenu.DropDownItems.Add(item);
        }
        if (spots.Count == 0 && takes.Count > 0)
            loopMenu.DropDownItems.Add(new ToolStripMenuItem("No trouble spots: you missed nothing in the last round") { Enabled = false });
        loopMenu.DropDownItems.Add(new ToolStripSeparator());
        var begin = new ToolStripMenuItem($"Begin at {settings.LoopSpeed * 100:0}%");
        foreach (var percent in new[] { 40, 50, 60, 70, 80, 100 })
            begin.DropDownItems.Add(Item($"{percent}%", Math.Abs(settings.LoopSpeed * 100 - percent) < 0.5, () => { settings.LoopSpeed = percent / 100.0; settings.Save(); FillLoops(); }));
        loopMenu.DropDownItems.Add(begin);
    }

    /// <summary>Where the right hand starts in this song.</summary>
    public int? SongSplit => player.With((s, _) => (int?)s.Arrangement.Split);

    private void Arrange()
    {
        if (song is null) return;
        replaying = null;
        openedKeyboard = service.InputName;
        player.Open(new Arrangement(song, melodyTrack, KeyRange.Of(openedKeyboard), settings.Split, settings.TopNoteOnly, settings.Easy));
        FillTracks();
        ApplyOptions();
        FillLoops();
        Text = $"{song.Title} - ChordGenius";
    }

    private void SetBacking()
    {
        player.With((s, _) => s.MetronomeLevel = settings.MetronomeLevel);
        player.SetBacking(settings.Backing, settings.Metronome);
        if (player.BackingProblem is { } silent) view.Notice($"No backing or metronome: {silent}");
    }

    private void ApplyOptions()
    {
        player.LightsOn = settings.KeyLights;
        player.With((s, _) => (s.PictureDelay, s.BackingLead) = (settings.PressBeforeLineMs / 1000.0, BackingLead));
        if (replaying is not null)
        {
            SetBacking();
            settings.Save();
            return;
        }
        player.With((s, _) =>
        {
            s.Configure(settings.Mode, settings.RightIsMine, settings.LeftIsMine);
            if (s.Loop is null) s.Speed = settings.Speed; // a loop looks after its own speed
        });
        SetBacking();
        FillModes();
        FillSpeeds();
        settings.Save();
    }

    /// <summary>With both hands on the piano the space bar is far away: > starts and pauses, < goes back to the beginning.</summary>
    private readonly RoliTransport roli = new();

    private void Obey(RoliCommand command)
    {
        switch (command)
        {
            case RoliCommand.PlayPause: TogglePause(); break;
            case RoliCommand.Back when LoopIsDone: OnceMore(); break;
            case RoliCommand.Back when Looping: StopLoop(); break;
            case RoliCommand.Back: CloseHistory(); player.With((s, _) => s.Restart()); break;
            case RoliCommand.Loop: if (Looping) StopLoop(); else LoopHere(2); break;
        }
    }

    private void OnRoliButton(int button)
    {
        if (!IsHandleCreated || IsDisposed) return;
        var now = service.Now;
        BeginInvoke(() => Obey(roli.Press(button, now)));
    }

    private void TogglePause()
    {
        if (problem is not null) { problem = null; return; }
        if (!showHistory && LoopIsDone) { AfterLoop(); return; }
        CloseHistory();
        player.With((s, now) => s.SetPaused(!(s.Paused || s.Finished), now));
    }

    private void Restart()
    {
        if (!showHistory && LoopIsDone) { OnceMore(); return; }
        CloseHistory();
        player.With((s, now) => { s.Restart(); s.SetPaused(false, now); });
    }

    private void Jump(int bars) => player.With((s, _) =>
    {
        var all = s.Arrangement.Song.Bars;
        var current = all.Count(b => b <= s.Position + 0.05) - 1;
        // Going back: first to the start of this bar, then to the one before
        if (bars < 0 && current >= 0 && s.Position - all[current] > 0.6) bars++;
        var wanted = current + bars;
        s.Seek(wanted < 0 || all.Count == 0 ? -PracticeSession.CountIn * s.Speed : all[Math.Min(wanted, all.Count - 1)] - 0.02);
    });

    private void SetSpeed(double speed)
    {
        speed = Math.Round(speed, 2);
        if (Looping)
        {
            player.With((s, _) => s.Speed = speed);
            FillSpeeds();
            return;
        }
        if (replaying is null)
        {
            settings.Speed = speed;
            ApplyOptions();
            return;
        }
        player.With((s, _) => s.ReplayPace = speed); // only how fast you watch it
        FillSpeeds();
    }

    /// <summary>Changing what you play ends a replay.</summary>
    private void EndReplay() { if (replaying is not null) Arrange(); }

    private void ToggleFullScreen()
    {
        var on = FormBorderStyle != FormBorderStyle.None;
        WindowState = FormWindowState.Normal;
        FormBorderStyle = on ? FormBorderStyle.None : FormBorderStyle.Sizable;
        bar.Visible = !on;
        if (on) WindowState = FormWindowState.Maximized;
    }

    private static void ShowState(ToolStripItem item, string name, bool on)
    {
        item.Text = $"{name}: {(on ? "on" : "off")}";
        item.ForeColor = on ? Color.FromArgb(0x6D, 0xF2, 0x9C) : Color.FromArgb(0x9A, 0xA0, 0xB0);
    }

    private void ToggleMetronome() => SetMetronome(!settings.Metronome, settings.MetronomeLevel);

    private void SetMetronome(bool on, double level)
    {
        (settings.Metronome, settings.MetronomeLevel) = (on, level);
        ApplyOptions();
        FillMetronome();
    }

    private void FillMetronome()
    {
        ShowState(metronomeMenu, "Metronome", settings.Metronome);
        metronomeMenu.DropDownItems.Clear();
        // Choosing a level also switches it on: nobody picks how loud something should be to hear nothing
        foreach (var (name, level) in new[] { ("Very loud", 1.6), ("Louder", 1.25), ("Normal", 1.0), ("Softer", 0.7), ("Quiet", 0.45), ("Very quiet", 0.28) })
            metronomeMenu.DropDownItems.Add(Item(name, Math.Abs(settings.MetronomeLevel - level) < 0.01, () => SetMetronome(true, level)));
    }

    /// <summary>In words and colour: under the mouse, Windows draws a button that is off just like one that is on.</summary>
    private static void ShowOnOff(ToolStripButton button, string name)
    {
        void Show()
        {
            ShowState(button, name, button.Checked);
        }
        button.CheckedChanged += (_, _) => Show();
        Show();
    }

    private static ToolStripMenuItem Item(string text, bool isChecked, Action click) => new(text, null, (_, _) => click()) { Checked = isChecked };

    private void FillSongs()
    {
        songMenu.DropDownItems.Clear();
        songMenu.DropDownItems.Add(Item("Open a file...", false, () =>
        {
            using var dialog = new OpenFileDialog { Filter = Filter };
            if (dialog.ShowDialog(this) == DialogResult.OK) OpenFile(dialog.FileName);
        }));
        songMenu.DropDownItems.Add(new ToolStripSeparator());
        foreach (var built in BuiltInSongs.All) songMenu.DropDownItems.Add(Item(built.Title, ReferenceEquals(built, song), () => OpenSong(built, null)));
        var recent = settings.Recent.Where(File.Exists).ToList();
        if (recent.Count > 0) songMenu.DropDownItems.Add(new ToolStripSeparator());
        foreach (var path in recent) songMenu.DropDownItems.Add(Item(Path.GetFileNameWithoutExtension(path), path == settings.LastSong, () => OpenFile(path)));
    }

    private void FillModes()
    {
        (PracticeMode Mode, string Name, string Description)[] modes =
        [
            (PracticeMode.Learn, "Learn", "Learn: waits until you press the right key"),
            (PracticeMode.Play, "Play", "Play: keeps going, a miss costs your points"),
            (PracticeMode.Listen, "Listen", "Listen: the computer plays"),
        ];
        modeMenu.Text = $"Mode: {modes.First(m => m.Mode == settings.Mode).Name}";
        modeMenu.DropDownItems.Clear();
        foreach (var mode in modes) modeMenu.DropDownItems.Add(Item(mode.Description, settings.Mode == mode.Mode, () => { settings.Mode = mode.Mode; EndReplay(); ApplyOptions(); }));
    }

    private void FillSpeeds()
    {
        var speed = ShownSpeed;
        speedMenu.Text = $"Speed: {speed * 100:0}%";
        speedMenu.DropDownItems.Clear();
        foreach (var percent in new[] { 25, 40, 50, 60, 70, 80, 90, 100, 110, 125 })
            speedMenu.DropDownItems.Add(Item($"{percent}%", Math.Abs(speed * 100 - percent) < 0.5, () => SetSpeed(percent / 100.0)));
    }

    private static string TimingName(int ms) => ms == 0 ? "on the line" : $"{Math.Abs(ms)} ms {(ms > 0 ? "before" : "after")} the line";

    private void FillTimings()
    {
        const int step = 10, latest = -60, earliest = 150, rounds = 5;
        void Set(int ms) { settings.PressBeforeLineMs = ms; ApplyOptions(); FillTimings(); }
        timingMenu.Text = $"Press: {TimingName(settings.PressBeforeLineMs)}";
        timingMenu.DropDownItems.Clear();
        if (takes.Count > 0)
        {
            var usual = Math.Clamp((int)Math.Round(takes.Take(rounds).Average(t => t.PressedBeforeLineMs)), latest, earliest);
            timingMenu.DropDownItems.Add(Item($"What I usually do: {TimingName(usual)}", false, () => Set(usual)));
            timingMenu.DropDownItems.Add(new ToolStripSeparator());
        }
        for (var ms = earliest; ms >= latest; ms -= step)
        {
            var value = ms;
            timingMenu.DropDownItems.Add(Item(TimingName(value), value == settings.PressBeforeLineMs, () => Set(value)));
        }
    }

    private void ShowSounds() => (leftMenu.Text, rightMenu.Text) = (sounds.Title(left: true), sounds.Title(left: false));

    /// <summary>Another sound, volume or octave was chosen, or the sound now comes from somewhere else.</summary>
    public void SoundChanged()
    {
        ShowSounds();
        ApplyOptions();
    }

    /// <summary>Our own band sounds immediately; the synthesizer of Windows needs its notes early.</summary>
    private double BackingLead => engine.HasBand ? 0 : settings.SynthDelayMs / 1000.0;

    private void FillHands()
    {
        handsMenu.DropDownItems.Clear();
        handsMenu.DropDownItems.Add(Item("Right hand: I play the melody", settings.RightIsMine, () => { settings.RightIsMine = !settings.RightIsMine; EndReplay(); ApplyOptions(); }));
        handsMenu.DropDownItems.Add(Item("Left hand: I play the chords", settings.LeftIsMine, () => { settings.LeftIsMine = !settings.LeftIsMine; EndReplay(); ApplyOptions(); }));
        handsMenu.DropDownItems.Add(new ToolStripSeparator());
        handsMenu.DropDownItems.Add(Item("Light up the next key on the Roli", settings.KeyLights, () => { settings.KeyLights = !settings.KeyLights; ApplyOptions(); }));
    }

    private void FillTracks()
    {
        trackMenu.DropDownItems.Clear();
        if (song is null) return;
        var several = song.Tracks.Count(t => !t.IsDrums) > 1;
        trackMenu.Text = $"Melody: {(several && melodyTrack >= 0 ? song.Tracks[melodyTrack].Name + ", " : "")}{(settings.Easy ? "easy" : "as written")}";
        trackMenu.DropDownItems.Add(Item("Easy: one note at a time, simple chords", settings.Easy, () => { settings.Easy = true; Arrange(); }));
        trackMenu.DropDownItems.Add(Item("As written, with every note", !settings.Easy, () => { settings.Easy = false; Arrange(); }));
        trackMenu.DropDownItems.Add(new ToolStripSeparator());
        for (var i = 0; i < song.Tracks.Count; i++)
        {
            var (track, index) = (song.Tracks[i], i);
            if (track.IsDrums) continue;
            trackMenu.DropDownItems.Add(Item($"{track.Name}  ({track.Notes.Count} notes)", i == melodyTrack, () => { melodyTrack = index; Arrange(); }));
        }
        if (settings.Easy) return;
        trackMenu.DropDownItems.Add(new ToolStripSeparator());
        trackMenu.DropDownItems.Add(Item("Only the highest note at a time", settings.TopNoteOnly, () => { settings.TopNoteOnly = !settings.TopNoteOnly; Arrange(); }));
    }
}
