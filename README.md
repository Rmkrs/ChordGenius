# ChordGenius

Learn songs and play full chords with one finger, on any MIDI keyboard, on Windows 11.

- **Chords with one finger**, the way home keyboards with auto accompaniment do it: the left hand presses one to three keys, you hear the whole chord.
- **Falling notes** for any MIDI or MusicXML song, with a learn mode that waits for you and a play mode that keeps score.
- **Loops** for the hard bits: slowly at first, faster as you get it right. It finds your trouble spots by itself.
- **Karaoke**: the words light up as you go, and singing in tune earns points, in any octave.
- **History** of every round, with exact replay.
- **Its own sound**, a different instrument for each hand, or use it with your own music software.
- Extras for a ROLI Piano: the next keys light up, and its buttons control the practice window.

![The practice window: notes falling towards the keyboard](docs/practice.png)
![The history of a song, with a piece selected to practise](docs/history.png)

This began as one evening's project to get back to playing music. It works well for its maker, on his equipment
(a ROLI Piano 49 and an Arturia MiniLab mkII, with a Universal Audio interface); other equipment is untested.

## Single-finger chords

| Keys | Chord |
|---|---|
| G | G |
| G + the black key to its left | Gm |
| G + the white key to its left | G7 |
| G + both | Gm7 |

## Getting started

You need Windows 11 and, for its own sound, an audio interface with an ASIO driver.

1. Put at least one SoundFont in `%LocalAppData%\ChordGenius\sounds`; without one it is silent. GeneralUser GS (see [Sound](#sound)) has everything, including the band and the metronome.
2. Download the zip from [Releases](https://github.com/Rmkrs/ChordGenius/releases), unpack it anywhere and start `ChordGenius.exe`. It runs in the tray.
   The program is not signed, so Windows may warn you the first time.
3. Click **Practice a song**. Two songs are built in; drop your own on the window.

To build it yourself you need the .NET 11 SDK: `dotnet publish src/ChordGenius -c Release -o publish`.

### With other music software

The left-hand side of the keyboard becomes chords, everything else passes straight through. The result comes out of a virtual MIDI port called **ChordGenius**.

1. Choose Left or Right > Sound comes from > Other software.
2. In the music software, use **ChordGenius** as MIDI input *instead of* the keyboard itself. With both enabled you hear every note twice.
   In Ableton Live: Preferences > Link/Tempo/MIDI, turn **Track** on for input ChordGenius and off for the keyboard.
3. For a different sound per hand, use two tracks: the melody comes in on channel 1 and the chords on channel 2.
4. Right-click the window or the tray icon for the split point, octave of each hand, bass note, hold, touch, chord strength, timing and Start with Windows.

Closing the window keeps it running in the tray. Settings are stored in `%AppData%\ChordGenius\settings.json`.

## Sound

ChordGenius makes its own sound, with a separate instrument for each hand, or sends the notes to other software (Ableton Live...)
through the MIDI port `ChordGenius`: melody on channel 1, chords on channel 2. Choose under "Left" and "Right".

- Sounds are SoundFont files (`.sf2`) in `%LocalAppData%\ChordGenius\sounds`. Add your own there and restart. They are not in this repository:
  - Salamander Grand Piano V3 by Alexander Holm, [CC BY 3.0](http://creativecommons.org/licenses/by/3.0/), from https://freepats.zenvoid.org/Piano/acoustic-grand-piano.html
  - GeneralUser GS by S. Christian Collins, free to use, from https://github.com/mrbumpy409/GeneralUser-GS
- `ChordGenius.Sound.exe` does the work, so that nothing the windows do can interrupt the sound. It uses ASIO at the sample rate and
  buffer size that the audio interface already has, and never changes those.
- All sounds are brought to about the same loudness when they are chosen, and so is the band of every song.

## Practice window

"Practice a song" shows the notes falling towards the keyboard: melody in blue, one-finger chords in orange. Songs come from
MIDI (`.mid`) or MusicXML (`.musicxml`, `.mxl`) files; drop one on the window. Chord names in the sheet music are used, otherwise
the chords are worked out from the notes.

- **Learn** freezes until you press the right keys. **Play** keeps going: a miss costs you the points of your streak, and holding long notes earns extra. **Listen** plays it for you.
- **Sing** (K) is karaoke: the band plays, the melody is yours, and every word is at its own note. The microphone is an input of the ASIO audio interface; it is only open in
  this mode, and the sound itself is never kept.
  Of your latest round of a song, the measured pitch and loudness are stored next to its history (`latest.voice`), on your own computer only. Only the pitch counts, in any octave, and only where there are words;
  a voice that is a moment behind the beat, as voices are, loses nothing. If the microphone also picks up the band from the loudspeakers, let only louder sounds count: drag the line on the level meter.
  Notes with the right pitch that stayed below that line say "too soft".
- **Lyrics** come from the file (karaoke MIDI, MusicXML), or paste the words: ChordGenius works out which word belongs to which note.
  If it guesses wrong, let it play the song and press Enter at the beginning of every line.
- **Melody > Easy** gives one note at a time without quick ornaments, and simple chords. Where the melody rests for long, you take over the lead instrument, simplified.
- Points count in time of the song, multiplied by the speed. The score of a round is its best streak; a miss starts you at 0 again.
- **Press**: how long before a note touches the line you want to press it. Only moves the picture, not the sound or the judging.
- **Metronome** (M) clicks on every beat, also during the count-in.
- **Loop** (L) repeats a piece: slowly at first, faster after every clean round, until one is clean at full speed.
  Pick one of the trouble spots that it found in your latest rounds, the last bars, or drag over a piece in the history.
  A trouble spot goes away once it goes right in a whole round; until then a check mark shows that you have mastered it as a loop.
- **History** (H) lists every round of a song that was played to the end in Play mode, shows where the points went, and plays it
  back exactly as it was. Rounds are files in `%AppData%\ChordGenius\history`, removed ones go to the recycle bin.
  In Sing mode it shows the rounds that you sang to the end, with the lines to work on. It opens by itself at the end of a song.
  **Compare** puts two rounds next to each other: which lines (or bars) got better, and which got worse.
- On a ROLI Piano: `>` = play/pause, `<` = back to the beginning or stop the loop, both together = loop the last two bars, `-` and `+` = octave of the right hand.
  After "Loop done": `<` = once more, `>` = the next trouble spot, or the whole song when none are left.
- **Volume** is in the toolbar, or - and + on the computer keyboard. The Windows volume mixer has no say over ASIO sound.
- K = karaoke and back, Space = play/pause, Home = restart, left/right = one bar, up/down = speed, mouse wheel = zoom, F11 = full screen.
- The split point moves down by itself when the melody needs the room, and melodies outside the keyboard move by whole octaves.
- A ROLI Piano lights up the next keys just before their time. Until you come in, the first keys of both hands pulse.
- Songs can also be written by hand in a small text format, see `TextSong.cs`.

## How it works

- `SoundClient` / `SoundHost`: the two ends of the sound program. Notes go through shared memory, everything else as lines of JSON.
- `SoundMixer`: one synthesizer (MeltySynth) per hand and one for the band and the metronome.
- `ChordEngine`: fingering to chord. The highest key is the root. Because fingers never land together it waits 20 ms for
  the others; a finger that lands just after that only swaps the wrong notes. Adding a finger to a chord that is already held strikes the whole new chord.
- `MidiRouter`: split point, pass-through (including pedal, wheels and pads on channel 10).
  Keyboards that use a channel per key (Roli) are folded into one channel, without the per-finger bend, pressure and slide.
- `ChordService`: one high-priority thread between the MIDI input and output.
- `RoliLights`: brightness and key colours of a ROLI Piano (menu Roli lights). The original settings are kept in the settings file.
- `PitchDetector`: hears which note a voice sings (YIN), `SingJudge` compares it with the melody, `LyricFitter` puts pasted words on the notes.
- `LoopbackPort`: creates the virtual port through the MIDI service built into Windows 11, without a driver. This uses the
  service's own interface, because Microsoft's SDK is still a preview. If a Windows update ever breaks it, this is the file to look at.

## Releases

A push to `main` is built and tested. A tag such as `v0.1.0` also makes a release with a zip that needs nothing installed.

## Tests

- `dotnet test tests/ChordGenius.Tests`: chord and routing logic.
- `dotnet run -c Release --project tests/ChordGenius.Preview`: draws the practice window to pictures in `artifacts`.
- `dotnet run -c Release --project tests/ChordGenius.LoopTest`: end to end through temporary Windows MIDI ports, with timings. Makes no sound.

## Licence and credits

MIT, see [LICENSE](LICENSE); what the download contains is in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md). Built with [SkiaSharp](https://github.com/mono/SkiaSharp), [MeltySynth](https://github.com/sinshu/meltysynth)
and [NAudio](https://github.com/naudio/NAudio), all MIT. What is known about the messages of the ROLI Piano comes from
[roli_blocks_basics](https://github.com/WeAreROLI/roli_blocks_basics), [ROLI-for-Live](https://github.com/ehsuun/ROLI-for-Live)
and [GRAB](https://github.com/demixme/GRAB).

Not connected to or endorsed by ROLI, Yamaha, Arturia, Ableton or Universal Audio; their names are only used to say what it works with.
The code was written by Claude, an AI model by Anthropic, together with Hurons.
