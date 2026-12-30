# 1ManBand review notes

## Setup
- Review of this repo (https://github.com/paulmcevoy75/1ManBand), done 2026-10-30
  starting from `main` at commit 1043b71.

## The app
Windows C# / .NET 8 (WPF) multitrack recorder for solo performers: records over ASIO,
plays a guide video, syncs phone video using a tone, and exports split-screen video with ffmpeg.
3 projects (App, Cli, Core), 16 code files, about 1,800 lines.

## Things to check later
- General review of the code (bugs, audio/ASIO handling, ffmpeg export)

## First look, 2026-10-30
- Builds cleanly (0 warnings, 0 errors). `self-test` passes all 12 sync-tone checks.
- Sync-tone detection and the video export timing math look right.

### Problems found
1. FIXED - HIGH - No sound to headphones when recording with an audio interface.
   DuplexAudioEngine.cs:52 calls `InitRecordAndPlayback(null, ...)`. With `null`, NAudio
   creates 0 output channels, so the backing tracks, metronome and sync tone never play.
   Fix: give it a silent placeholder with the right number of output channels.
   (Can only be confirmed on real hardware.)
2. FIXED - HIGH - Phone-audio takes land in the wrong place in time.
   The phone's audio is extracted from the start of the phone video (MainWindow.xaml.cs:279),
   but the playback mix and the export put every take's audio at the song's start.
   They'll be off by however early the phone started recording, plus the 4 s pre-roll.
   Fix: trim/offset the phone audio using the sync tone, like the video already is.
3. MEDIUM - Interface recordings aren't corrected for the interface's own delay, so overdubs
   come out a few ms late. LatencyCompensationMs only moves the video, not the audio.
4. LOW - If starting the interface fails, the half-open WAV file stays locked
   (RecordingSession.cs:31-35), so retrying the same take can fail.
5. LOW - The recording callback creates new memory and writes to disk on the audio thread
   (RecordingSession.cs:50-52), which can cause clicks/dropouts on slower machines.
6. FIXED - LOW - Drift calibration could pick a phone-audio take and compare the phone with itself.

## Fixes made, 2026-10-30 (branch `fixes`)
- DuplexAudioEngine.cs: gives NAudio a silent placeholder output, so the headphone mix,
  metronome and sync beep actually play. NEEDS A REAL TEST with the audio interface.
- New PhoneAudio.cs: when a phone video is attached in phone-audio mode, its sound is found
  using the sync beep and saved already lined up with the song. Tested with a fake phone
  video: the test click landed within 1 ms of where it should.
  If no beep is found (e.g. a first take recorded on the phone alone), the video and its
  sound are placed at the start of the song.
- MainWindow: Record now works in phone-audio mode when an interface is selected, so you can
  hear the backing and the phone can pick up the beep. Without an interface, it explains why.
- Drift calibration skips phone-audio takes (App and CLI).
- Ffmpeg.cs: replaced the WAV extraction with raw extraction (avoids a WAV format NAudio
  may not read).
- Build: clean. Self-test: all passed.

## How to test when you come back
1. Build and open the app (see README).
2. Interface take: pick your interface, record a short take with the metronome on.
   You should hear the click and a short beep in the pre-roll. (This tests fix 1.)
3. Record a second take with headphones on and check you hear take 1.
4. Phone-audio take: set "Phone video audio", record with the phone running and the
   beep reaching the phone's mic, attach the video. The status should say "lined up using
   the sync beep".
5. Export and check everything lines up.

## Still open
- Item 3 above (interface delay not corrected for audio).
- Items 4 and 5 (locked file on failed start, audio-thread work).
- Phone-audio takes get no drift correction (small: tens of ms at most over a 3-minute song).
- The phone only hears the beep if it reaches its mic: with a 2-output interface the beep
  is in the headphones, so use speakers on outputs 3-4 or hold the phone near the headphones.

## Fixes in 0.2.0
- Recording two takes added in advance could make the second overwrite the first. Takes now keep
  their own number and never reuse an existing file name.
- A failed start no longer leaves the WAV file locked or marks the take as recorded (item 4 above).
- Record was still greyed out in phone-audio mode, despite the note above. It is now enabled.
- The guide video started from the phone's first frame instead of from the start of the song.
- `self-test` now also checks recording, using a pretend audio interface.
- New Mac app (experimental).

## 0.3.0
- Daily update check, tip card and a Help menu, on Windows and Mac.
- Song length and tempo can now be set in the Windows window too.

## 0.3.1
- Builds no longer contain the folder path of the computer they were built on.
