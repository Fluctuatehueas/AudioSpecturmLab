# Audio Spectrum Lab

**An audio frequency-domain analysis and rhythm visualization workbench, with a reusable analysis library**

[中文](README.md) · [Wiki](https://github.com/Fluctuatehueas/AudioSpecturmLab/wiki) · [Library docs](WallPaperAudioProcessing/Docs/README.md) · [Publishing guide](PUBLISHING.md)

![.NET](https://img.shields.io/badge/.NET-10.0-512BD4)
![Platform](https://img.shields.io/badge/platform-Windows-0078D4)
![License](https://img.shields.io/badge/license-MIT-green)

---

## What it is

Audio Spectrum Lab is a Windows desktop demo that analyzes an audio file offline into spectrum and feature tracks, then presents the result through bar charts, data cards, and a "rhythm disc" preview.

![Audio Spectrum Lab main window](docs/images/screenshot.png)

<img src="docs/images/motion.gif" width="720" alt="Rhythm preview driven by spectrum bars">

The repository contains two projects:

- **`AudioWPFDemo`** — the WPF demo window. Drop in an audio file to play it, inspect spectrum bars, band statistics, and real-time telemetry, and preview scale / offset / rotation motion.
- **`WallPaperAudioProcessing`** — a UI-independent audio analysis library. It handles decoding, framing, windowing, FFT, band mapping, envelope smoothing, percentile normalization, and mapping features to visual motion.

Analysis is **offline**: the whole feature track is computed once when a file is loaded. Playback only interpolates that track by time, so the render loop performs no FFT and allocates nothing — suitable for 60 fps wallpaper or visualization scenarios.

```mermaid
flowchart LR
    A[Audio file] --> B[Decode / downmix]
    B --> C[Frame + window]
    C --> D[FFT + magnitude]
    D --> E[Log band mapping]
    E --> F[Envelope smoothing]
    F --> G[Percentile normalization]
    G --> H[FeatureTrack]
    G --> I[AudioBarData]
    H --> J[TransformMapper<br/>scale / offset / rotation]
    I --> K[Spectrum bars]
```

---

## Features

**Demo application**

- Spectrum bars in **vertical, horizontal, and ring** modes.
- **3 / 6 / 8 / 16 bands**, plus a custom band count from **3 to 64**; bands are spaced logarithmically.
- Window sizes **1024 / 2048 / 4096**; envelope presets for scale, offset, and rotation.
- Play, pause, stop, and seek. The visual clock runs independently of the audio decoder.
- File card: duration, sample rate, channels, bit depth, peak, RMS, crest factor, analysis parameters.
- Band statistics table: live level, max, mean, P95, and a stability marker for each bar.
- Live telemetry: dominant band, average energy, instantaneous peak, current analysis frame.
- "Rhythm disc" preview applying the three-axis transform to an image; inspect one axis at a time.
- Drag-and-drop loading, plus built-in **OGG → WAV** conversion via NVorbis.

**Library**

- `AudioProcessor` facade for decoding, inspection, spectrum analysis, feature extraction, bundles, and three-axis mapping.
- `AudioAnalysisBundle` returns everything a UI needs in one call.
- `AudioBarData.GetInterpolatedFrame(seconds, buffer)` samples bar heights with **zero allocation**.
- Immutable track objects can be read across threads; the mapper keeps no cross-frame state, so seeking is safe.
- Targets `net10.0`. The core pipeline does not depend on WPF; WAV / MP3 / AIFF decode cross-platform, while other formats use Windows Media Foundation on Windows.

---

## Quick start

### Option 1: download a build

Get a package from [Releases](https://github.com/Fluctuatehueas/AudioSpecturmLab/releases):

- `*-win-x64-self-contained.zip` — includes the .NET runtime. Unzip and run `AudioSpectrumLab.exe`. Larger download.
- `*-win-x64-framework-dependent.zip` — small, but requires the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0).

> The executable is not code-signed, so SmartScreen may show "Windows protected your PC". Choose "More info → Run anyway".

### Option 2: build from source

Requirements:

- Windows 10 / 11
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- Visual Studio 2022 17.14+, Rider, or VS Code (optional)

```bash
git clone https://github.com/Fluctuatehueas/AudioSpecturmLab.git
cd AudioSpecturmLab

dotnet restore
dotnet run --project AudioWPFDemo/AudioDemo.WPF.csproj -c Release
```

With Visual Studio, open `AudioWPFDemo.slnx`, set `AudioDemo.WPF` as the startup project, and run.

### First run

1. Click "Select audio", or drag an audio file into the window.
2. Wait for analysis to finish (decode → frame → FFT → band statistics).
3. Switch between vertical, horizontal, and ring bar modes.
4. Adjust band count, window size, and envelope preset on the right.
5. Press play to watch the live spectrum and the rhythm disc.

Supported formats:

| Platform | Formats |
| --- | --- |
| All platforms (library) | WAV, MP3, AIFF / AIF |
| Windows (Media Foundation fallback) | M4A, WMA, FLAC, and other formats supported by system codecs |
| Built-in converter | OGG / OGA (converted to WAV before analysis) |

---

## Build and publish

```bat
rem Debug build
dotnet build AudioWPFDemo.slnx -c Debug

rem Self-contained single file (recommended for end users)
dotnet publish AudioWPFDemo/AudioDemo.WPF.csproj -c Release -r win-x64 ^
  --self-contained true ^
  -p:PublishSingleFile=true ^
  -p:IncludeNativeLibrariesForSelfExtract=true ^
  -o artifacts/win-x64-self-contained

rem Framework-dependent, single file (small)
dotnet publish AudioWPFDemo/AudioDemo.WPF.csproj -c Release -r win-x64 ^
  --self-contained false ^
  -p:PublishSingleFile=true ^
  -o artifacts/win-x64-framework-dependent
```

Or run the packaging script to produce both zips and checksums:

```bat
scripts\publish-release.cmd 1.0.0
```

Outputs land in `artifacts/release/`. See [PUBLISHING.md](PUBLISHING.md) for pushing the repository, publishing the Wiki, and uploading release assets.

---

## Project layout

```
AudioSpecturmLab/
├─ AudioWPFDemo/                 WPF demo application
│  ├─ Controls/                  spectrum bar and energy histogram controls
│  ├─ Services/                  OGG → WAV converter
│  ├─ Themes/                    light theme and chart styles
│  └─ ViewModels/                main view model, rhythm preview
├─ WallPaperAudioProcessing/     reusable audio analysis library
│  ├─ Core/                      decoding, spectrum analysis, feature extraction, DSP
│  ├─ Engine/                    AudioProcessor facade and console reports
│  ├─ Model/                     immutable data structures and options
│  ├─ Docs/                      terminology, formulas, tuning, WPF integration
│  └─ Tests/                     numpy formula verification scripts
├─ wiki/                         GitHub Wiki page sources
├─ scripts/                      release and wiki helper scripts
├─ PUBLISHING.md                 GitHub push, wiki, release guide
└─ LICENSE                       MIT
```

Dependency direction: `AudioWPFDemo → WallPaperAudioProcessing`; inside the library, `Engine → Core → Model`. `Model` depends on neither upper layers nor third-party packages.

---

## Library usage

```csharp
using WallPaperAudioProcessing.Engine;
using WallPaperAudioProcessing.Model.Analysis;
using WallPaperAudioProcessing.Model.Options;

using var processor = new AudioProcessor();

// One call: decode + info + spectrum + features + bar data
var bundle = processor.CreateBundle(path, new SpectrumAnalysisOptions
{
    WindowSizePreset = FftWindowSize.Size2048,
    Bands = BandPreset.SixteenBand,
});

processor.PrintBundleInfo(bundle);   // the one report to read while tuning

// Called every frame; zero allocation
var buffer = new float[bundle.Bars.BandCount];
bundle.Bars.GetInterpolatedFrame(playbackSeconds, buffer);

// Three-axis motion from the default three-band feature track
var mapper = processor.CreateTransformMapper(bundle.Features);
VisualTransform t = mapper.Map(playbackSeconds);
// t.Scale / t.OffsetX / t.OffsetY / t.RotationDegrees
```

Further reading:

- [Library README](WallPaperAudioProcessing/README.md)
- [Documentation index](WallPaperAudioProcessing/Docs/README.md)
- [Wiki: library API guide](https://github.com/Fluctuatehueas/AudioSpecturmLab/wiki/类库-API-指南)

---

## Verification

Five Python scripts under `WallPaperAudioProcessing/Tests/` reproduce the core formulas with numpy and check them against the documentation (200 assertions in total):

```bash
python3 WallPaperAudioProcessing/Tests/verify_formulas.py
python3 WallPaperAudioProcessing/Tests/verify_presets.py
python3 WallPaperAudioProcessing/Tests/verify_envelope.py
python3 WallPaperAudioProcessing/Tests/verify_bundle.py
python3 WallPaperAudioProcessing/Tests/verify_transform.py
```

They verify formulas and preset values, not the C# implementation. Re-run them after changing parameters to make sure docs and code stay aligned.

---

## Known limitations

- The whole PCM stream is loaded into memory. 40 minutes of 44.1 kHz stereo is roughly 800 MB; long files need a streaming rewrite.
- Spectrum results stay in memory too: about 35 MB for three minutes at 24 kHz with a 512-sample window.
- The library does not resample. For 48 kHz material, downsample to 24 kHz first or use a larger window.
- The demo is a Windows WPF app; the library core is cross-platform, but full format coverage relies on Windows Media Foundation.
- The MCI and high-resolution timer helpers in `WinAPI/` are reserved for playback synchronization and are not wired up yet.

---

## Roadmap

- [ ] Publish a NuGet package
- [ ] Streaming analysis for long audio
- [ ] Built-in resampling and more window presets
- [ ] More visualization layouts and export options

---

## Contributing

Issues and pull requests are welcome. Before submitting:

1. Make sure `dotnet build AudioWPFDemo.slnx -c Release` succeeds.
2. If you change DSP formulas or presets, update `WallPaperAudioProcessing/Docs/` and re-run the scripts in `Tests/`.
3. Do not commit `bin/`, `obj/`, `.vs/`, `.commonharness/`, or other machine-local files.

## License

[MIT License](LICENSE). Copyright (c) 2026 Fluctuatehueas.
