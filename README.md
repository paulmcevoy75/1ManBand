# 1ManBand

Windows-native multitrack performance recorder for solo performers.

The early Windows interface records audio through an ASIO audio interface, plays a selected guide video during overdubs, lets you attach the phone video to each take, syncs takes from the recorded tone, and exports a split-screen video.

## Status

Early WPF recording interface. DAW live routing and individual-track export are future features.

## Requirements

- Windows and the .NET 8 SDK
- An ASIO driver and audio interface for recording
- `ffmpeg.exe` on PATH for video sync and export
- Phone video is recorded separately and attached to the take afterward
- Two or more output channels work. With two outputs, the sync beep is audible in the monitor mix. Four or more outputs allow a separate sync-tone pair.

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

- Choose either an ASIO interface or phone-video audio for each take. In phone-audio mode, record video on your phone, then attach it; the app extracts its sound. The app does not control the phone camera.
- Two-output interfaces place the sync beep in the monitor mix. Extra outputs can keep it separate.
- Live recording still needs to be checked with the target interface and driver.
- Sync and export require FFmpeg.

## Upload changes to GitHub

In GitHub Desktop, review the changed files, enter a short summary, click **Commit to main**, then click **Push origin**.

