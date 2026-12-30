# 1ManBand

Multitrack performance recorder for solo performers, for Windows and (experimentally) Mac.

It records audio through an ASIO audio interface on Windows or Core Audio on a Mac, plays a selected guide video during overdubs, lets you attach the phone video to each take, syncs takes from the recorded tone, and exports a split-screen video with up to 9 parts.

## Download

Get the Windows installer or Mac app from the [latest release](https://github.com/paulmcevoy75/1ManBand/releases/latest). You also need FFmpeg for video; the release page explains how to install it.

## Status

Early and experimental. The code builds and its sync-tone self-test passes, but recording has not yet been confirmed on a real audio interface. Reports of what works and what does not are welcome. See [REVIEW-NOTES.md](REVIEW-NOTES.md) for known problems.

DAW live routing and individual-track export are future features.

## Requirements

- Windows and the .NET 8 SDK
- An ASIO driver and audio interface for recording
- `ffmpeg.exe` on PATH for video sync and export
- Phone video is recorded separately and attached to the take afterward
- Two or more output channels work. With two outputs, the sync beep is audible in the monitor mix. Four or more outputs allow a separate sync-tone pair.

## Mac app (experimental)

The Mac app (`src/OneManBand.Mac`) shares the recording, sync and export code with Windows and has its own window. It records through Core Audio, so it works with built-in or USB devices, needs no ASIO driver, and corrects for the sound delay the devices report. It has not yet been tried with a real performance.

Ready-made versions are on the release page. To build it yourself on a Mac, use `bash installer/mac/build.sh 0.3.1 arm64` (use `x64` for Intel Macs), then open the `.dmg` in `installer/mac/bin` and drag 1ManBand to Applications. FFmpeg is needed for video: `brew install ffmpeg`. On Intel Macs Homebrew may compile it from scratch, which can take over an hour; a ready-made `ffmpeg` placed in `/usr/local/bin` also works.

The app is not signed with an Apple developer account, so macOS blocks it the first time. Open **System Settings > Privacy & Security**, scroll down and choose **Open Anyway**. Allow microphone access when asked, or recordings will be silent.

## Build the Windows installer

```text
powershell -ExecutionPolicy Bypass -File installer/windows/build.ps1 -Version 0.3.1
```

The `.msi` appears in `installer/windows/bin`. It installs for the current user and needs no administrator password.

## Build and open the app

From this folder, run:

```text
dotnet build src/OneManBand.App/OneManBand.App.csproj
dotnet run --project src/OneManBand.App
```

Create or open a project. Choose **Audio interface** to record through a computer interface, or **Phone video audio** to record with your phone and attach the video. For an overdub, add a take and use the guide-video selector; the first attached video is selected by default and plays after the pre-roll. Stop the take, then attach its phone video.

## Command-line tools

```text
dotnet run --project src/OneManBand.Cli -- self-test
dotnet run --project src/OneManBand.Cli -- drivers
dotnet run --project src/OneManBand.Cli -- detect "C:\path\to\phone-video.mp4"
```

## Known limits

- Choose either an ASIO interface or phone-video audio for each take. In phone-audio mode, record video on your phone, then attach it; the app extracts its sound and lines it up using the sync beep. Without a beep, the take is placed at the start of the song. Overdubbing in this mode still needs an ASIO interface to play the backing and beep. The app does not control the phone camera.
- Two-output interfaces place the sync beep in the monitor mix. Extra outputs can keep it separate.
- Live recording still needs to be checked with the target interface and driver.
- Sync and export require FFmpeg.

## Update check and tips

Once a day the app asks GitHub for the latest release number and shows a small note if there is a newer one. It sends nothing about you, never downloads anything, and can be switched off under **Help**. After several days of use, a small card may mention tips; **Don't ask again** hides it for good.

## Contributing

Bug reports and pull requests are welcome. For recording problems, include your Windows version, audio interface, ASIO driver, and input and output channel counts. Please run the self-test before sending a change.

## License

[MIT](LICENSE). The app uses [NAudio](https://github.com/naudio/NAudio), also MIT licensed. FFmpeg is not included; it is a separate program with its own license.

