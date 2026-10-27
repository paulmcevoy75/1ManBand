# 1ManBand

Windows-native multitrack performance recorder — a higher-quality alternative to the Acapella mobile app.

Record a base take with an audio interface and phone camera. The app plays back audio in headphones and video on the computer while you overdub more audio and video takes. Before each overdub it emits a short sync tone on a dedicated output channel. The phone captures it in its video, and the app auto-aligns takes from that tone. Camera-clock drift is measured from a calibration take. Export supports up to 9 split-screen parts, plus full-quality WAV files for DAW processing.

## Status

v0.1 — Core + CLI. A WPF GUI is planned.

## Requirements

- Windows and the .NET 8 SDK
- `ffmpeg.exe` on PATH for `detect`, `sync`, and `export`
- An ASIO driver and audio interface for live recording
- At least four configured output channels to keep the sync tone on a separate output pair from the first two headphone channels. The default is `OutputChannels = 4`, `ToneChannel = 2` (zero-based channels 3 and 4).

## Build and basic check

From this folder, run:

```text
dotnet build src/OneManBand.Cli/OneManBand.Cli.csproj
dotnet run --project src/OneManBand.Cli -- self-test
```

The self-test exercises the sync detector with synthetic audio. Live ASIO recording needs real audio hardware and cannot be checked here.

## CLI examples

```text
dotnet run --project src/OneManBand.Cli -- new C:\MySong "My Song"
dotnet run --project src/OneManBand.Cli -- info C:\MySong\project.json
dotnet run --project src/OneManBand.Cli -- detect C:\MySong\take1.mp4
dotnet run --project src/OneManBand.Cli -- sync C:\MySong\project.json
dotnet run --project src/OneManBand.Cli -- export C:\MySong\project.json
```

FFmpeg can also be placed at `src/OneManBand.Cli/bin/Debug/net8.0/tools/ffmpeg/ffmpeg.exe`.

## Known limits

- ASIO capture/playback needs testing with the target interface and driver.
- Float WAV output uses IEEE-float WAV encoding; confirm import behavior in your specific DAW.
- `ffprobe.exe` is resolved by the code but is not currently used.
- With only two output channels, there is no isolated channel pair for the sync tone; recording setup now stops with an explanatory error instead of silently routing the tone into the headphone mix.


## Publish with GitHub Desktop

1. Extract `OneManBand-GitHub-package.zip` to a folder you can find again.
2. Open GitHub Desktop and sign in to your GitHub account.
3. Choose **File → New repository**. Name it `1ManBand`, choose a location such as your Documents folder, and leave **Initialize this repository with a README** unchecked. Select **Create repository**.
4. In GitHub Desktop, choose **Repository → Show in Explorer**. Copy everything inside the extracted `OneManBand-GitHub` folder into the new repository folder, including `.gitignore` and the `src` folder. If asked, replace the README with the package's README.
5. Return to GitHub Desktop. Enter `Prepare 1ManBand v0.1` as the summary, select **Commit to main**, then select **Publish repository**. Choose whether the repository should be public or private.


