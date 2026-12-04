# WallPaperAudioProcessing 使用说明书

本文档面向**使用这个类库的人**，按「我想做什么」组织，每一种用法都给出可直接照着写的代码。它和 `Docs/` 下的其它文档分工不同：

| 文档 | 用途 |
| --- | --- |
| [index.html](index.html) | 可视化总览：结构、路线、参数与 API 速查 |
| 本文档 UsageGuide | 查「这个场景怎么写代码」 |
| [OptionsAndEnums.md](OptionsAndEnums.md) | 参数枚举速查 |
| [FramingAndWindows.md](FramingAndWindows.md) | 窗长、帧移、频带怎么选 |
| [SmoothingAndNormalization.md](SmoothingAndNormalization.md) | 平滑与归一化怎么调 |
| [TransformMapping.md](TransformMapping.md) | 三轴映射的算法背景 |
| [WpfIntegration.md](WpfIntegration.md) | WPF 绘制细节 |

本文档对应仓库当前代码（.NET 10 / C# 14），所有示例都假定使用下列命名空间：

```csharp
using WallPaperAudioProcessing.Engine;        // AudioProcessor
using WallPaperAudioProcessing.Core;          // AudioProcessCore（静态轴配置）
using WallPaperAudioProcessing.Core.Dsp;      // TransformMapper
using WallPaperAudioProcessing.Model;         // AudioAnalysisBundle / AudioBarData
using WallPaperAudioProcessing.Model.Analysis; // AudioClip / AudioFileInfo / 枚举
using WallPaperAudioProcessing.Model.Error;    // AudioLoadException
using WallPaperAudioProcessing.Model.Options;  // 各种 Options / AxisMapping
using WallPaperAudioProcessing.Model.Records;  // AudioAnalysis / VisualTransform
using WallPaperAudioProcessing.Model.Track;    // SpectrumTrack / FeatureTrack
using WallPaperAudioProcessing.Playback;       // IAudioPlayback / 事件参数
using WallPaperAudioProcessing.Rhythm;         // RhythmSession / RhythmBehaviour
using WallPaperAudioProcessing.Utils;          // BandPresets
```

---

## 0. 五分钟上手

### 0.1 项目引用

类库本身是普通类库（`net10.0`），演示是 WPF（`net10.0-windows`）。在宿主项目里加项目引用：

```xml
<ItemGroup>
  <ProjectReference Include="..\WallPaperAudioProcessing\WallPaperAudioProcessing.csproj" />
</ItemGroup>
```

### 0.2 最小可运行示例

```csharp
using WallPaperAudioProcessing.Engine;

using var processor = new AudioProcessor();

var analysis = processor.Analyze(@"D:\music\test.mp3");
processor.PrintInfo(analysis.Info);

Console.WriteLine($"峰值 {analysis.Info.PeakDbfs:0.0} dBFS，时长 {analysis.Info.Duration}");
Console.WriteLine($"样本数 {analysis.Clip.SampleFrames}，采样率 {analysis.Clip.SampleRate}");
```

`AudioProcessor` 是**门面**：分析、播放、律动都从它进。它背后是一个进程级共享引擎，所以一个进程里只应创建一个实例，窗口关闭时 `Dispose` 一次即可（见 [第 9 节](#9-线程生命周期与共享引擎)）。

### 0.3 三条典型路线

```mermaid
flowchart LR
    A[只想读文件/看信息] --> A1[Analyze / Load / Inspect]
    B[只想画频谱柱状图] --> B1[CreateBundle → Bars]
    C[想让画面跟着音乐动] --> C1[Open → Play → Update → RhythmSource]
    C1 --> C2[可选：自定义 IAudioPlayback]
```

后面的章节按这三条路线展开，并补齐所有公开 API 的用法。

---

## 1. 用例总览

| 编号 | 我想做什么 | 主要 API | 章节 |
| --- | --- | --- | --- |
| 1 | 读音频、拿样本和文件信息 | `Analyze` / `Load` / `Inspect` / `PrintInfo` / `AnalyzeAndPrint` | [2](#2-用例一读取音频与信息) |
| 2 | 做频谱分析、看频带电平 | `AnalyzeSpectrum` / `SpectrumTrack` | [3](#3-用例二频谱分析) |
| 3 | 把频谱变成 0~1 的视觉特征 | `ExtractFeatures` / `EnvelopeOptions` / `NormalizationOptions` | [4](#4-用例三特征提取与平滑归一化) |
| 4 | 一次拿到可直接画图的数据包 | `CreateBundle` / `AudioAnalysisBundle` / `AudioBarData` | [5](#5-用例四完整数据包与柱状图) |
| 5 | 把特征变成缩放/位移/旋转 | `TransformMapper` / `TransformMappingOptions` / `AxisMapping` | [6](#6-用例五三轴映射) |
| 6 | 播放、暂停、跳转、拿播放位置 | `Open` / `Play` / `Pause` / `Stop` / `Seek` / `Update` | [7](#7-用例六播放控制) |
| 7 | 接收律动事件 | `RhythmSource` / `RhythmSession` / `RhythmBehaviour` / `RhythmBinding` | [8](#8-用例七律动事件) |
| 8 | 快捷调整轴参数（白名单） | `AudioProcessCore.ConfigureAxis` 等静态函数 | [8.6](#86-用例轴参数快捷配置白名单) |
| 9 | 接到 WPF 渲染循环 | `DispatcherTimer` + `Update` + 事件 | [10](#10-用例八wpf-渲染循环集成) |
| 10 | 换一个播放后端 | `IAudioPlayback` + `AudioProcessor(playback)` | [7.7](#77-自定义播放后端) |
| 11 | 不接播放器，只离线逐帧导出律动 | `RhythmSession.Create` + `Update` | [8.5](#85-独立使用-rhythmsession不接播放器) |
| 12 | 对照演示项目 | `AudioWPFDemo` | [11](#11-演示项目对照audio-spectrum-lab) |

---

## 2. 用例一：读取音频与信息

### 2.1 读取样本 + 信息：`Analyze`

```csharp
using var processor = new AudioProcessor();

AudioAnalysis analysis = processor.Analyze(path);
AudioClip clip = analysis.Clip;
AudioFileInfo info = analysis.Info;
```

`AudioAnalysis` 是 `(Clip, Info)` 的记录。两个成员来自**同一次解码**，所以需要样本又需要信息时不要分别调 `Load` 和 `Inspect`。

`AudioClip` 的公开成员：

| 成员 | 含义 |
| --- | --- |
| `SourcePath` | 来源文件路径 |
| `SampleRate` | 采样率（Hz） |
| `ChannelCount` | 声道数 |
| `InterleavedSamples` | 交错样本，`ReadOnlyMemory<float>` |
| `SampleFrames` | 每声道的样本数 |
| `Duration` | 时长 `TimeSpan` |
| `IsMono` / `IsStereo` | 声道判断 |
| `GetChannel(int)` | 取某个声道的独立数组 |
| `ToMono()` | 返回单声道 `AudioClip`；本来就是单声道时返回自身 |
| `MixToMono()` | 返回下混后的 `float[]`，不包成 `AudioClip` |

### 2.2 只要样本 / 只要信息

```csharp
AudioClip clip = processor.Load(path);       // 不做全量电平统计
AudioFileInfo info = processor.Inspect(path); // 内部仍要解码一次
```

### 2.3 打印到控制台

```csharp
processor.PrintInfo(info);                       // 默认 Console.Out
processor.PrintInfo(info, writer);               // 测试时传 StringWriter
AudioAnalysis analysis = processor.AnalyzeAndPrint(path); // Analyze + PrintInfo
```

`PrintInfo` 输出采样率、声道、时长、峰值、RMS、峰均比、源格式等。中文控制台如果乱码，在 `Program.Main` 里加：

```csharp
Console.OutputEncoding = System.Text.Encoding.UTF8;
```

库不会擅改全局编码。

### 2.4 `AudioFileInfo` 字段

| 属性 | 含义 |
| --- | --- |
| `FilePath` / `FileName` | 路径与文件名 |
| `FileSizeBytes` | 文件字节数 |
| `SourceFormat` | 容器、编码、位深、码率（见下） |
| `SampleRate` / `ChannelCount` / `SampleFrames` | 解码后的音频参数 |
| `Duration` | 时长 |
| `DecodedBitsPerSample` | 解码后位深，NAudio 统一为 32 位浮点 |
| `Peak` / `Rms` | 全声道线性峰值与 RMS |
| `ChannelPeaks` | 每声道峰值 |
| `PeakDbfs` / `RmsDbfs` / `CrestFactorDb` | 分贝换算与峰均比 |
| `ChannelLayout` | `"单声道"` / `"立体声"` 等可读描述 |
| `IsSilent` | 是否整体静音（`Peak <= 1e-6`） |
| `ToDbfs(float)` | 静态换算函数 |

`SourceFormatInfo`：`Container`、`Encoding`、`BitsPerSample?`、`BitrateKbps?`。

### 2.5 错误处理

```csharp
try
{
    var analysis = processor.Analyze(path);
}
catch (AudioLoadException ex)
{
    // ex.FilePath 保留原始路径，适合直接显示给用户
    Console.WriteLine($"读不了 {ex.FilePath}：{ex.Message}");
}
```

`AudioLoadException` 只表示「文件读不了」（不存在、格式不支持、被占用、损坏）。参数错误、空引用仍是标准 .NET 异常。

---

## 3. 用例二：频谱分析

### 3.1 从文件

```csharp
var spectrum = processor.AnalyzeSpectrum(
    path,
    new SpectrumAnalysisOptions
    {
        WindowSizePreset = FftWindowSize.Size1024,
        Overlap = OverlapRatio.Half,
        Bands = BandPreset.SixteenBand,
        WindowFunction = WindowType.Hann,
    });
```

### 3.2 从已解码样本

```csharp
AudioClip clip = processor.Load(path);

var spectrum = processor.AnalyzeSpectrum(clip, new SpectrumAnalysisOptions
{
    WindowSizePreset = FftWindowSize.Size512,
    Bands = BandPreset.ThreeBand,
});
```

### 3.3 查询结果

```csharp
Console.WriteLine($"帧数 {spectrum.FrameCount}，帧率 {spectrum.FrameRate:0.#} Hz");
Console.WriteLine($"真实分辨率 {spectrum.FrequencyResolution:0.#} Hz");
Console.WriteLine($"bin 间隔 {spectrum.BinFrequencySpacing:0.#} Hz");

ReadOnlySpan<float> levels = spectrum.GetBandLevels(0);     // 第 0 帧各频带电平
ReadOnlySpan<double> mags = spectrum.GetMagnitudes(0);      // 第 0 帧单边幅度谱
double t = spectrum.GetFrameCenterTime(0);                  // 用中心时刻对齐播放

foreach (FrequencyBand band in spectrum.Bands)
{
    Console.WriteLine($"{band.Name}  实际覆盖 {band.CoveredLowHertz:0.#}-{band.CoveredHighHertz:0.#} Hz");
}
```

`SpectrumTrack` 的要点：

- `GetBandLevels` / `GetMagnitudes` 返回内部数组切片，**只读、零分配**，不要跨帧长期持有。
- 数值是物理量（未归一化），画图请走 `Features` / `Bars`。
- `GetFrameCenterTime` 才是对齐播放用的时间；`GetFrameStartTime` 只用于区间计算。
- `FrequencyResolution` 由窗长决定，`BinFrequencySpacing` 受补零影响；两者不要混用。

### 3.4 打印摘要

```csharp
processor.PrintSpectrumInfo(spectrum);
```

输出窗长、帧移、FFT 点数、窗函数、分辨率、每带的 bin 覆盖情况。如果某个带的 `CoveredLowHertz` 远高于名义下限，说明窗长不够。

### 3.5 参数怎么填

`SpectrumAnalysisOptions` 的关键字段：

| 字段 | 默认 | 说明 |
| --- | --- | --- |
| `WindowSize` | 512 | 窗长（样本）。仅当 `WindowSizePreset` 为 null 时生效 |
| `WindowSizePreset` | null | 推荐用法，2 的幂 |
| `HopSize` | 256 | 帧移。仅当 `Overlap` 为 null 时生效 |
| `Overlap` | null | 推荐用法，自动算帧移 |
| `FftSize` | 0 | 0 表示等于窗长；补零不提高真实分辨率 |
| `BandEdgesHertz` | 三带边界 | 仅当 `Bands` 为 null 时生效 |
| `Bands` | null | 频带预设，优先于边界数组 |
| `WindowFunction` | `Hann` | 调参期间不要中途换 |
| `ApplyWindow` | true | 旧开关；等价于 `WindowType.Rectangular` 表达不加窗 |
| `DownmixToMono` | true | 关掉时要求输入本来就是单声道 |

两套参数不要混填：预设优先。律动建议 `ThreeBand + 512 + Half`；画柱子建议 `SixteenBand + 2048 + Half`。

### 3.6 自定义频带边界

预设不够用时，用 `BandPresets` 生成对数等分边界（演示项目的自定义频带数就是这么做的）：

```csharp
double[] edges = BandPresets.MakeLogarithmicEdges(
    lowHertz: 60,
    highHertz: 8000,
    bandCount: 12);

var options = new SpectrumAnalysisOptions
{
    WindowSizePreset = FftWindowSize.Size2048,
    Overlap = OverlapRatio.Half,
    BandEdgesHertz = edges,   // 注意不要再设 Bands，否则预设会覆盖它
};
```

`BandPresets.GetEdges(BandPreset)` 取预设边界，`GetBandCount(BandPreset)` 取预设频带数。边界必须严格递增、至少两个值。

---

## 4. 用例三：特征提取与平滑、归一化

### 4.1 一步到位

```csharp
FeatureTrack features = processor.ExtractFeatures(
    path,
    new SpectrumAnalysisOptions
    {
        WindowSizePreset = FftWindowSize.Size512,
        Overlap = OverlapRatio.Half,
        Bands = BandPreset.ThreeBand,
    },
    EnvelopeOptions.ForScale,
    new NormalizationOptions { Percentile = 95 });
```

### 4.2 算一次频谱，提取多次（推荐）

```csharp
var spectrum = processor.AnalyzeSpectrum(path);

FeatureTrack scale    = processor.ExtractFeatures(spectrum, EnvelopeOptions.ForScale);
FeatureTrack offset   = processor.ExtractFeatures(spectrum, EnvelopeOptions.ForOffset);
FeatureTrack rotation = processor.ExtractFeatures(spectrum, EnvelopeOptions.ForRotation);
```

平滑和归一化只要几毫秒，FFT 是几十到几百毫秒。换包络参数**不要**重新分析频谱。

### 4.3 `EnvelopeOptions`

| 字段 | 默认 | 含义 |
| --- | --- | --- |
| `AttackTimeConstantMs` | 30 | 上升时间常数 |
| `ReleaseTimeConstantMs` | 250 | 下降时间常数 |
| `Asymmetric` | true | 上升/下降使用不同常数 |
| `InitializeFromFirstSample` | true | 避免开头假「渐入」 |

预设：

| 预设 | Attack | Release | 适用 |
| --- | --- | --- | --- |
| `ForScale` | 30 ms | 250 ms | 缩放，打击感 |
| `ForOffset` | 90 ms | 500 ms | 位移，慢速浮沉 |
| `ForRotation` | 250 ms | 800 ms | 旋转，缓慢转动 |

### 4.4 `NormalizationOptions`

| 字段 | 默认 | 含义 |
| --- | --- | --- |
| `Enabled` | true | 关掉后保留原始电平 |
| `Percentile` | 95 | 用分位数定满刻度 |
| `Floor` / `Ceiling` | 0 / 1 | 输出区间 |
| `SilenceGate` | 1e-6 | 低于此值的频带整带归 0，防噪声放大 |

`NormalizationOptions.Disabled` 表示不归一化。

### 4.5 读取特征

```csharp
ReadOnlySpan<float> values = features.GetValues(frameIndex);   // 已平滑、已归一化（给渲染用）
ReadOnlySpan<float> env    = features.GetEnvelopes(frameIndex); // 平滑后、未归一化（判断平滑是否过头）
ReadOnlySpan<float> raw    = features.GetLevels(frameIndex);    // 原始电平（判断上游有没有信号）

float v = features.SampleBandValue(bandIndex: 0, seconds: 12.34); // 单带插值，零分配

var buffer = new float[features.BandCount];
features.SampleValues(seconds, buffer);                          // 整行插值，需 buffer.Length >= BandCount

var series = new float[features.FrameCount];
features.CopyBandSeries(bandIndex: 0, series);                   // 单带整条时间序列

ReadOnlySpan<float> pivots = features.NormalizationPivots;       // 每带的归一化基准
```

`FeatureTrack` 还提供 `SampleRate`、`WindowSize`、`HopSize`、`FrameCount`、`BandCount`、`Bands`、`FrameRate`、`Duration`、`EnvelopeOptions`、`NormalizationOptions`、`GetFrameCenterTime`。

### 4.6 打印诊断

```csharp
processor.PrintFeatureInfo(features);
```

看每带的 P95 与归一化分布：超过 30% 的帧在 0.9 以上说明太松（调高 `Percentile`），超过 50% 在 0.1 以下说明太紧（调低 `Percentile`）。

---

## 5. 用例四：完整数据包与柱状图

### 5.1 创建数据包

```csharp
AudioAnalysisBundle bundle = processor.CreateBundle(
    path,
    new SpectrumAnalysisOptions
    {
        WindowSizePreset = FftWindowSize.Size2048,
        Overlap = OverlapRatio.Half,
        Bands = BandPreset.SixteenBand,
    },
    EnvelopeOptions.ForScale,
    new NormalizationOptions { Percentile = 95 });
```

已有解码样本时不要重读文件：

```csharp
AudioClip clip = processor.Load(path);
AudioAnalysisBundle bundle = processor.CreateBundle(
    clip, path, spectrumOptions, envelopeOptions, normalizationOptions);
```

### 5.2 数据包里有什么

| 成员 | 用途 |
| --- | --- |
| `Clip` | 原始交错样本 |
| `Mono` | 惰性下混的单声道样本 |
| `Info` | 文件与电平信息 |
| `Spectrum` | 频谱物理量 |
| `Features` | 平滑归一化后的特征 |
| `Bars` | 柱状图绑定视图 |
| `SpectrumOptions` / `EnvelopeOptions` / `NormalizationOptions` | 本次参数 |
| `Summary` | 一行摘要 |
| `WithEnvelope(env, norm?)` | 复用频谱，重建特征与柱数据 |
| `CreateTransformMapper(options?)` | 用本包特征建映射器 |

`WithEnvelope` 共享 `Clip`、`Info`、`Spectrum`，只重算 `Features` 和 `Bars`，换包络不会重新解码或 FFT。

### 5.3 画柱状图

```csharp
AudioBarData bars = bundle.Bars;
var buffer = new float[bars.BandCount];

// 渲染循环里逐帧调用，零分配
void OnRendering(double playbackSeconds)
{
    bars.GetInterpolatedFrame(playbackSeconds, buffer);
    // buffer 就是这一帧每根柱子的高度（0~1，顺序与 bars.Labels 一致）
}
```

需要独立数组时：

```csharp
float[] frame = bars.GetInterpolatedFrame(seconds); // 每次分配
float[] copy  = bars.GetFrameCopy(frameIndex);      // 某一分析帧的副本
```

其它有用成员：

```csharp
int bandCount = bars.BandCount;
int frameCount = bars.FrameCount;
double frameRate = bars.FrameRate;
IReadOnlyList<string> labels = bars.Labels;         // "60-81 Hz" 之类
IReadOnlyList<BarSummary> summaries = bars.Summaries;
double centerTime = bars.GetFrameTime(frameIndex);
int nearest = bars.GetFrameIndexAt(seconds);        // 最近帧，不插值
float[] series = bars.GetBandSeries(bandIndex);     // 单根柱子的整条时间序列
```

`BarSummary` 提供 `Max`、`Mean`、`P95`、`BinCount`、`IsUnstable`、`Description`。`IsUnstable == true` 表示该带 bin 数少于 3，数值会明显抖动，不是数据错误。

### 5.4 打印摘要

```csharp
processor.PrintBundleInfo(bundle);
```

一次打印文件信息、频谱参数、特征参数与每根柱子的统计，并标出 bin 数不足的柱子。

---

## 6. 用例五：三轴映射

### 6.1 创建映射器

```csharp
var mapper = processor.CreateTransformMapper(
    bundle.Features,
    TransformMappingOptions.ForBandCount(bundle.Features.BandCount));

// 或者等价的便利方法
var mapper2 = bundle.CreateTransformMapper(mappingOptions);
```

映射器必须在渲染循环**外层**创建一次，不要每帧 `new`。

### 6.2 每帧取变换

```csharp
void OnRendering(double playbackSeconds)
{
    VisualTransform t = mapper.Map(playbackSeconds);

    // t.Scale          缩放倍率，1.0 为原尺寸
    // t.OffsetX        视口宽度比例
    // t.OffsetY        视口高度比例
    // t.RotationDegrees 角度，正值顺时针
}
```

逐帧导出用 `mapper.MapFrame(frameIndex)`，等价于 `Map(track.GetFrameCenterTime(frameIndex))`。

`VisualTransform` 是 `readonly record struct`：

```csharp
VisualTransform.Identity;              // (1, 0, 0, 0)
t.IsIdentity;
t.ToAffineMatrix();                    // (M11,M12,M21,M22,OffsetX,OffsetY)，不含旋转
t.GetAxis(RhythmAxis.Scale);           // 按轴取值
```

WPF 里要注意：缩放和位移可以走上面的矩阵；**旋转必须绕画面中心**，用 `RotateTransform` 配合 `RenderTransformOrigin="0.5,0.5"`，不要硬塞进 3×2 矩阵（`ToAffineMatrix` 的注释写了原因）。

### 6.3 `TransformMappingOptions`

```csharp
var mapping = new TransformMappingOptions
{
    Scale    = AxisMapping.ForScale,
    OffsetX  = AxisMapping.ForOffsetX,
    OffsetY  = AxisMapping.ForOffsetY,
    Rotation = AxisMapping.ForRotation,
};
```

常用工厂：

| 工厂 | 含义 |
| --- | --- |
| `new TransformMappingOptions()` | 默认三轴配置 |
| `TransformMappingOptions.ForBandCount(n)` | 按频带数自动挑索引 |
| `TransformMappingOptions.ScaleOnly` | 只开缩放 |
| `TransformMappingOptions.None` | 全关，输出恒为静止状态 |

`Validate(bandCount)` 会检查每个 `BandIndex` 是否越界、参数是否合法。

### 6.4 `AxisMapping` 字段

| 字段 | 含义 |
| --- | --- |
| `Enabled` | 关掉后输出恒为 `Neutral` |
| `BandIndex` | 驱动的频带索引 |
| `Mode` | `Unipolar`（只有大小）或 `Derivative`（有正负方向） |
| `Amplitude` | 满量程幅度，单位随轴变化 |
| `Neutral` | 静息输出值 |
| `DeadZone` | 软死区，`[0,1)` |
| `DerivativeWindowSeconds` | 导数采样间隔；0 表示自动取 3 个分析帧 |
| `ReferenceRate` | 导数模式下的「多快算满量程」 |
| `Min` / `Max` | 输出夹取范围 |

默认预设的实际数值：

| 轴 | BandIndex | Mode | Amplitude | Neutral | DeadZone | Min | Max |
| --- | --- | --- | --- | --- | --- | --- | --- |
| `ForScale` | 0 | Unipolar | 0.20 | 1.0 | 0.05 | 1.0 | 1.35 |
| `ForOffsetX` | 1 | Derivative | 0.035 | 0 | 0.05 | −0.10 | 0.10 |
| `ForOffsetY` | 2 | Derivative | 0.025 | 0 | 0.05 | −0.07 | 0.07 |
| `ForRotation` | 2 | Unipolar | 8 | 0 | 0.08 | −10 | 10 |

注意 `ForOffsetY` 默认 `Enabled = false`：上下摆动比左右更容易晕。要二维漂移时手动打开，并给它一条独立频带。

`AxisMapping.Disabled(neutral: 1f)` 用于关闭某轴；缩放的关闭值必须给 1，否则画面会缩到原尺寸以下。

### 6.5 常见错误：拿 16 带轨道直接驱动三轴

默认索引 0/1/2 在十六带下**全是低频**，三个轴会一起抽搐。不会报错，但观感是错的。两种正解：

1. 律动单独做一次 `ThreeBand / 512` 分析（`AudioProcessor.Open` 就是这么做的）；
2. 或使用 `TransformMappingOptions.ForBandCount(16)`，它会选 0 / 5 / 10 这样的分散索引。

### 6.6 打印映射统计

```csharp
processor.PrintTransformInfo(mapper);
```

输出每个轴的幅度、实际最小/最大值/均值，以及多少帧贴着极限。完全不动的轴会被直接标出来。

---

## 7. 用例六：播放控制

### 7.1 打开并播放

```csharp
using var processor = new AudioProcessor();

processor.Open(@"D:\music\song.mp3");   // 构建律动包并切换当前会话
processor.Play();                        // 第一次调用时惰性打开默认 MCI 后端

// 渲染循环里每帧调用；不调用就没有律动事件，播放本身不受影响
processor.Update();
```

`Open` **只**构建律动分析（默认三带 / 512 / Hann）。画柱子的数据仍由 `CreateBundle` 单独构建，两套参数互不影响。

### 7.2 用已经建好的律动包打开

适合「已经为可视化解码过一次，顺手用同一个 `AudioClip` 建了三带包」：

```csharp
AudioClip clip = processor.Load(path);

AudioAnalysisBundle visual = processor.CreateBundle(clip, path, new SpectrumAnalysisOptions
{
    WindowSizePreset = FftWindowSize.Size2048,
    Bands = BandPreset.SixteenBand,
});

AudioAnalysisBundle motion = processor.CreateBundle(clip, path, new SpectrumAnalysisOptions
{
    WindowSizePreset = FftWindowSize.Size512,
    Bands = BandPreset.ThreeBand,
}, EnvelopeOptions.ForScale);

processor.Open(motion);   // 不重复解码、不重复分析
```

播放路径取自 `motion.Info.FilePath`。

### 7.3 播放控制

```csharp
processor.Play();         // 开始或继续
processor.Pause();        // 暂停并保留位置
processor.Stop();         // 停止并把位置归零
processor.Seek(42.5);     // 跳到 42.5 秒，越界自动夹到 [0, 时长]
processor.Close();        // 停止播放、释放设备、清空当前会话
```

行为细节：

- `Pause()` 在非播放状态是空操作；暂停失败也会把逻辑状态置为暂停，避免界面卡在「播放中」。
- `Seek` 在播放后端尚未打开时会记下位置，等第一次 `Play` 生效。
- 播到结尾后再次 `Play` 会从 0 开始。
- `Play / Pause / Stop / Seek` 内部都会顺带调一次 `Update()`，所以控制之后立刻能收到一帧事件。

### 7.4 状态查询

```csharp
processor.CurrentMotionBundle;   // 当前律动包
processor.CurrentInfo;           // 当前文件信息
processor.CurrentFilePath;       // 当前路径
processor.PositionSeconds;       // 当前播放位置
processor.DurationSeconds;       // 当前音频时长
processor.PlaybackState;         // Stopped / Playing / Paused
processor.IsPlaying;             // PlaybackState == Playing
processor.IsReady;               // 引擎是否可用
```

### 7.5 播放事件

```csharp
processor.AudioOpened += (_, e) =>
    Console.WriteLine($"已打开 {e.Info.FileName}，时长 {e.DurationSeconds:0.0}s");

processor.AudioClosed += (_, _) => Console.WriteLine("已关闭");

processor.PlaybackStateChanged += (_, e) =>
    Console.WriteLine($"{e.PreviousState} → {e.State} @ {e.PositionSeconds:0.00}s");

processor.PositionChanged += (_, e) =>
{
    // 当前有音频时，每次 Update 都会触发；暂停时也触发（位置不变）
    ProgressBar.Value = e.Progress;      // 0~1
    TimeText.Text = $"{e.PositionSeconds:0.0}s / {e.DurationSeconds:0.0}s";
};

processor.PlaybackEnded += (_, _) => Console.WriteLine("自然播放结束");
```

`Update()` 里的触发顺序是：`PlaybackEnded` → `PlaybackStateChanged` → `PositionChanged`。

`PlaybackEnded` 在自然播放到结尾时触发一次；往回 seek 后再次播到结尾会再次触发。结束判定有 200 ms 稳定期（避免后端刚起播时状态查询滞后），并且会把位置统一记为时长，不会因为后端结束后归零而跳回开头。

### 7.6 默认播放后端：MCI

默认后端是 Windows MCI，由核心在第一次 `Play` 时惰性创建：

- 仅 Windows；非 Windows 平台在 `Open` 时抛 `PlatformNotSupportedException`。
- WAV 走 `waveaudio`，MP3 走 `mpegvideo`，其它格式交给 MCI 自动选择。
- 位置精度约几十毫秒，够视觉跟随，不适合严格音画同步。
- OGG 等系统编解码器不认识的格式请先转 WAV（演示项目的 `OggToWavConverter` 就是干这个的）。

### 7.7 自定义播放后端

实现 `IAudioPlayback`：

```csharp
public interface IAudioPlayback : IDisposable
{
    bool IsOpen { get; }
    bool IsPlaying { get; }
    TimeSpan Position { get; }
    void Open(string filePath);
    void Play();
    void Pause();
    void Stop();
    void Seek(TimeSpan position);
    void Close();
}
```

注入：

```csharp
var processor = new AudioProcessor(myPlayback);
```

注意事项：

- 后端是**进程级共享**的；新实例会替换并 `Dispose` 旧实例，所有权交给 Core，不要再自行释放。
- `Close` 只释放当前文件，对象仍可再次 `Open`；`Dispose` 表示彻底不用。
- 未打开时，属性应返回零值，控制命令应抛 `InvalidOperationException`。
- 实现内部要自己加锁；Core 会串行访问，但事件处理期间可能被间接查询。
- 需要音量、系统解码器、严格同步时，换成自己的实现。演示的 `AudioWPFDemo/Services/MediaPlayerAudioPlayback.cs` 是一个完整参考：用 WPF `MediaPlayer`，处理异步 `MediaOpened`、待定 seek、播放失败事件。

`MediaPlayer` 是 `DispatcherObject`，所有调用必须在创建它的 UI 线程上；Core 的 `Update` 也应在同一线程调用。

### 7.8 异步打开

```csharp
AudioAnalysisBundle motion = await processor.OpenAsync(
    path,
    cancellationToken: token);
```

分析在后台线程完成，事件回到调用时的上下文触发。取消令牌只保证「还没开始就不开始」；一旦分析开始，会做完并切换会话。

### 7.9 播放状态机

```
Stopped ──Play()──► Playing ──Pause()──► Paused ──Play()──► Playing
   ▲                     │                  │
   └────Stop()───────────┴──────────────────┘
   ▲
   └── 自然结束（Update 检测到）
```

`Stop` 一定回到 0；自然结束停在时长位置；`Pause` 保留位置。

---

## 8. 用例七：律动事件

### 8.1 订阅稳定的律动源

```csharp
using var processor = new AudioProcessor();
processor.Open(path);

IRhythmEventSource rhythm = processor.RhythmSource;   // 进程级代理，换歌不失效

rhythm.Frame += (_, e) =>
{
    VisualTransform t = e.Transform;
    // e.Time / e.DeltaTime / e.Progress / e.IsFirstFrame / e.IsSeek
};

rhythm.AxisChanged += (_, e) =>
{
    // e.Axis / e.PreviousValue / e.Value / e.Delta / e.Transform
};

rhythm.Impulse += (_, e) =>
{
    // e.Axis / e.Strength（0~1）/ e.Value / e.Time / e.Transform
};

rhythm.Seeked += (_, e) =>
{
    // e.FromSeconds → e.ToSeconds
};

rhythm.Completed += (_, _) => { /* 播放到结尾 */ };
```

`RhythmSource` 是 `RhythmSessionProxy`。消费者只订阅一次；Core 换歌时只切换代理目标，外部订阅保持不变。当前没有音频时订阅也安全，只是不会收到事件。

### 8.2 事件语义

| 事件 | 触发条件 | 备注 |
| --- | --- | --- |
| `Frame` | 每个有新数据的帧 | 暂停时反复 `Update` 不会重复刷（`SkipDuplicateFrames`） |
| `AxisChanged` | 某轴变化超过 `ChangeEpsilon` | 位移 X / Y 各自触发 |
| `Impulse` | 某轴变化速率超过阈值 | 不是节拍检测，只表示「猛地推了一下」 |
| `Seeked` | 时间不连续（拖动、回绕） | 向后跳 1 ms 以上或向前超过阈值 |
| `Completed` | 到达结尾附近 | 往回跳后重新武装 |

首帧和 seek 帧只发 `Frame`（seek 时另发 `Seeked`），**不发** `AxisChanged` / `Impulse`，避免一开播所有轴闪一下。

### 8.3 三种消费方式

**方式 A：直接订阅事件**（适合少量逻辑）

见 8.1。

**方式 B：继承 `RhythmBehaviour`**（适合「对象自己会律动」）

```csharp
public sealed class AlbumCover : RhythmBehaviour
{
    // 无参构造自动接入进程级代理；换歌不用重建
    public AlbumCover() { }

    protected override void OnScaleChanged(double scale)
        => CoverScale = scale;

    protected override void OnRotationChanged(double degrees)
        => CoverAngle = degrees;

    protected override void OnImpulse(in RhythmImpulseEventArgs e)
        => Glow = Math.Max(Glow, e.Strength);
}
```

（`CoverScale` / `CoverAngle` / `Glow` 是示意属性，按你的对象自己定义。）

可用钩子：`OnFrame(in RhythmFrameEventArgs)`、`OnAxisChanged(in RhythmAxisChangedEventArgs)`、`OnScaleChanged`、`OnOffsetChanged(offsetX, offsetY)`、`OnRotationChanged`、`OnImpulse(in)`、`OnSeek(in)`、`OnCompleted`。

注意事项：

- 只重写自己关心的钩子；钩子只在值**变化**时调用，初始状态请自己设好。
- 必须 `Dispose`（或 `using`），否则事件源会一直持有对象。
- 需要独立会话（测试、多音轨预览）时，用保护构造 `RhythmBehaviour(IRhythmEventSource source)` 显式传入。

**方式 C：`RhythmBinding` 组合绑定**（不继承）

```csharp
using RhythmBinding scale = processor.RhythmSource.Bind(
    RhythmAxis.Scale,
    value => cover.Scale = value);

using RhythmBinding offset = processor.RhythmSource.Bind(
    RhythmAxis.OffsetX,
    value => cover.OffsetX = value * viewportWidth,
    value => value);   // transform 可选：先换算再交给 apply
```

`Bind` 是 `RhythmEventSourceExtensions` 的扩展方法，等价于 `RhythmBinding.Bind(source, axis, apply, transform)`。

一个会话可以挂任意多个绑定，每个只管一根轴。绑定同样只在轴变化时回调，且不会补初始值。

### 8.4 `RhythmEventOptions`

| 字段 | 默认 | 含义 |
| --- | --- | --- |
| `ChangeEpsilon` | 1e-4 | 轴变化阈值 |
| `ImpulseThreshold` | 2.0 | 瞬态阈值（每秒多少个满幅度）；≤0 关闭 |
| `ImpulseCooldownSeconds` | 0.12 | 同轴瞬态冷却 |
| `SeekThresholdSeconds` | 0.35 | 向前跳变判定为 seek 的阈值 |
| `CompletionEpsilonSeconds` | 0.02 | 完成判定容差 |
| `SkipDuplicateFrames` | true | 重复帧不发 `Frame` |

一般不用改。事件太密就调大 `ChangeEpsilon` / `ImpulseThreshold`，太疏就反过来。

### 8.5 独立使用 `RhythmSession`（不接播放器）

`AudioProcessor` 已经替你管理会话，但如果你有自己的时钟（Unity、离线导出、多个预览），可以直接建会话：

```csharp
AudioAnalysisBundle motion = processor.CreateBundle(
    clip,
    path,
    new SpectrumAnalysisOptions
    {
        WindowSizePreset = FftWindowSize.Size512,
        Bands = BandPreset.ThreeBand,
    });

RhythmSession session = RhythmSession.Create(
    motion,
    mapping: null,                       // null → 按频带数自动选
    eventOptions: new RhythmEventOptions());

session.Frame += (_, e) => Apply(e.Transform);
session.Completed += (_, _) => Loop();

// 你自己的循环
void Tick(double seconds)
{
    session.Update(seconds);             // 返回 VisualTransform
}
```

`RhythmSession` 的公开成员：

| 成员 | 说明 |
| --- | --- |
| `Duration` | 覆盖时长（秒） |
| `Position` | 上一次 `Update` 的时间（已夹取） |
| `Progress` | 播放进度 0~1 |
| `Current` | 最近一帧的变换 |
| `IsCompleted` | 是否已触发 `Completed` |
| `Mapping` / `Options` | 本次使用的配置 |
| `Update(double seconds)` | 推进并触发事件，返回这一帧的变换 |
| `Reset()` | 清空状态；循环播放回绕时调用 |

`Create` 要求频带数 ≥ 3，内部会按 `ForScale / ForOffset / ForRotation` 重新提取三套包络，复用同一份频谱。传 16 带包也能用，但建议传专门的三带包；不指定映射时按频带数自动选索引。

### 8.6 用例：轴参数快捷配置（白名单）

用户只被允许通过快捷接口修改 `AxisMapping` 的五个字段：`Amplitude`、`Neutral`、`DeadZone`、`Min`、`Max`。`BandIndex`、`Mode`、`DerivativeWindowSeconds`、`ReferenceRate` 等仍用 `with` 显式构造。

接口在 `AudioProcessCore` 上（静态、纯工厂、返回新 record）：

```csharp
using WallPaperAudioProcessing.Core;
using WallPaperAudioProcessing.Model.Options;
using WallPaperAudioProcessing.Rhythm;

// 1) 单个轴
AxisMapping scaleAxis = AudioProcessCore.ConfigureAxis(
    AxisMapping.ForScale,
    amplitude: 0.28f,
    deadZone: 0.03f,
    max: 1.45f);

AxisMapping offsetAxis = AudioProcessCore.SetAxisRange(
    AxisMapping.ForOffsetX, -0.08f, 0.08f);

// 2) 完整映射上的某一根轴
TransformMappingOptions mapping = TransformMappingOptions.ForBandCount(3);

mapping = AudioProcessCore.ConfigureAxis(
    mapping,
    RhythmAxis.Scale,
    amplitude: 0.28f,
    deadZone: 0.03f,
    max: 1.45f);

mapping = AudioProcessCore.SetAxisRange(mapping, RhythmAxis.OffsetX, -0.08f, 0.08f);

// 3) 应用到当前音频
processor.Open(path, mappingOptions: mapping);
```

其余函数：

| 函数 | 说明 |
| --- | --- |
| `ConfigureAxis(AxisMapping, float?...×5)` | 批量改一个轴的五个白名单字段 |
| `SetAxisAmplitude / Neutral / DeadZone / Range(AxisMapping, ...)` | 单项快捷设置 |
| `GetAxis(TransformMappingOptions, RhythmAxis)` | 读某轴 |
| `SetAxis(TransformMappingOptions, RhythmAxis, AxisMapping)` | 替换某轴 |
| `ConfigureAxis(TransformMappingOptions, RhythmAxis, ...)` | 在完整映射上改某轴的白名单字段 |
| `SetAxisAmplitude / Neutral / DeadZone / Range(TransformMappingOptions, ...)` | 完整映射上的单项快捷设置 |
| `CreateMapping(scale, offsetX, offsetY, rotation)` | 四轴拼成完整映射 |

校验规则：

- `Amplitude` 必须非负且有限；
- `Neutral` 必须有限；
- `DeadZone` 必须在 `[0, 1)`；
- `Min` / `Max` 允许 ±∞，但不能是 NaN，且 `Max >= Min`。

这些函数**不会**自动应用到正在播放的会话。要让新参数生效，把返回的映射传给 `AudioProcessor.Open`（重新打开音频）。

---

## 9. 线程、生命周期与共享引擎

### 9.1 共享引擎

`AudioProcessor` 的每个实例都共享同一个 `AudioProcessCore.Instance`：

- 多个线程可以各建一个实例做分析，但 `Dispose` 会关停整个引擎，之后所有实例都失效。
- 实际项目里把它当宿主级单例：只创建一次，只在退出时 `Dispose`。
- 不要每个控件 `new` 一个。
- `AudioProcessCore` 本身也是 `public` 的（静态轴配置必须写在它上面），但它暴露的是共享引擎本体：需要自己管理 `Initialize` / `Shutdown`，一般业务代码仍应通过 `AudioProcessor` 进入。

### 9.2 线程约定

| 操作 | 线程 |
| --- | --- |
| `Analyze` / `Load` / `Inspect` / `CreateBundle` / `ExtractFeatures` | 可并发；适合 `Task.Run` |
| `PrintInfo` / `PrintBundleInfo` 等 | 非线程安全（写同一个 `TextWriter`） |
| `Open` / `Play` / `Pause` / `Stop` / `Seek` | 建议 UI 线程；内部有串行化 |
| `Update` | 只由一个渲染线程调用 |
| 律动事件 | 在调用 `Update` 的线程上同步触发 |
| 自定义 `IAudioPlayback` | 遵守该后端自己的线程要求（如 WPF `MediaPlayer` 必须 UI 线程） |

在律动事件处理器里调用 `Seek` / `Play` / `Stop` 是安全的：嵌套的会话推进会跳过，新位置从下一帧生效。不要在事件处理器里阻塞等待另一个线程再调用本类。

### 9.3 释放顺序

```csharp
// 先退订自己挂的事件，再 Dispose 门面
processor.RhythmSource.Frame -= OnFrame;
processor.PlaybackEnded -= OnPlaybackEnded;
processor.Dispose();
```

`Dispose` 会停止并释放播放后端、清空当前会话、把律动代理目标置空。重复调用无害。

---

## 10. 用例八：WPF 渲染循环集成

下面的骨架和 `AudioWPFDemo` 的做法一致，只是去掉了界面细节。

```csharp
using CommunityToolkit.Mvvm.ComponentModel;
using System.Windows.Threading;
using WallPaperAudioProcessing.Engine;
using WallPaperAudioProcessing.Model;
using WallPaperAudioProcessing.Model.Options;
using WallPaperAudioProcessing.Model.Records;

public sealed partial class PlayerViewModel : ObservableObject, IDisposable
{
    private readonly AudioProcessor _processor;
    private readonly DispatcherTimer _timer;

    private AudioAnalysisBundle? _bundle;
    private float[] _barBuffer = Array.Empty<float>();

    // 真实项目里应改成 [ObservableProperty]；这里为了突出接线只保留取值
    public VisualTransform Transform { get; private set; } = VisualTransform.Identity;

    public PlayerViewModel()
    {
        _processor = new AudioProcessor();

        // 一次订阅，换歌不失效
        _processor.RhythmSource.Frame += OnRhythmFrame;
        _processor.PositionChanged += OnPositionChanged;
        _processor.PlaybackStateChanged += OnPlaybackStateChanged;
        _processor.PlaybackEnded += OnPlaybackEnded;

        _timer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(16),
        };
        _timer.Tick += OnTick;
    }

    public async Task LoadAsync(string path)
    {
        // 1) 后台分析：一次解码，两套参数
        var result = await Task.Run(() =>
        {
            var analysis = _processor.Analyze(path);

            var visualBundle = _processor.CreateBundle(analysis.Clip, path,
                new SpectrumAnalysisOptions
                {
                    WindowSizePreset = FftWindowSize.Size2048,
                    Overlap = OverlapRatio.Half,
                    Bands = BandPreset.SixteenBand,
                },
                EnvelopeOptions.ForScale);

            var motionBundle = _processor.CreateBundle(analysis.Clip, path,
                new SpectrumAnalysisOptions
                {
                    WindowSizePreset = FftWindowSize.Size512,
                    Overlap = OverlapRatio.Half,
                    Bands = BandPreset.ThreeBand,
                },
                EnvelopeOptions.ForScale);

            return (visualBundle, motionBundle);
        });

        // 2) 回 UI 线程切换会话
        _processor.Open(result.motionBundle);
        _bundle = result.visualBundle;
        _barBuffer = new float[result.visualBundle.Bars.BandCount];
        _processor.Update();          // 让新会话先产出一帧
    }

    private void OnTick(object? sender, EventArgs e)
    {
        _processor.Update();          // 轮询位置 → 推进律动 → 触发事件

        if (_bundle is { } bundle)
        {
            // 复用缓冲，零分配；buffer 直接交给柱状图控件
            bundle.Bars.GetInterpolatedFrame(_processor.PositionSeconds, _barBuffer);
        }
    }

    private void OnRhythmFrame(object? sender, RhythmFrameEventArgs e)
    {
        Transform = e.Transform;      // 直接改绑定属性
    }

    public void Dispose()
    {
        _timer.Stop();
        _timer.Tick -= OnTick;
        _processor.RhythmSource.Frame -= OnRhythmFrame;
        _processor.PositionChanged -= OnPositionChanged;
        _processor.PlaybackStateChanged -= OnPlaybackStateChanged;
        _processor.PlaybackEnded -= OnPlaybackEnded;
        _processor.Dispose();
    }
}
```

`OnPositionChanged` / `OnPlaybackStateChanged` / `OnPlaybackEnded` 只负责把位置、按钮状态和结束提示写到绑定属性，这里省略。它们分别对应 [7.5](#75-播放事件) 里的事件参数。

要点：

- 16 ms 的 `DispatcherTimer` 只是心跳；真正的播放位置由 Core 向后端查询，不靠计时器推算。
- 暂停、停止、自然结束时停表；恢复播放时重新启动。
- 拖动进度条期间用一个 `IsUserSeeking` 标志阻止事件回写滑块，松手后再 `Seek`。
- 柱状图用 `bundle.Bars.GetInterpolatedFrame(seconds, buffer)`，每帧复用缓冲。
- 律动盘（缩放/位移/旋转）直接用 `e.Transform`，不要再自己维护时钟或映射器。

---

## 11. 演示项目对照（Audio Spectrum Lab）

`AudioWPFDemo` 是本文档所有用例的完整落地版本，建议对照阅读：

| 文件 | 作用 | 对应章节 |
| --- | --- | --- |
| `AudioWPFDemo/ViewModels/MainViewModel.cs` | 注入后端、加载、播放控制、每帧 `Update`、事件接线 | [7](#7-用例六播放控制)、[10](#10-用例八wpf-渲染循环集成) |
| `AudioWPFDemo/Services/MediaPlayerAudioPlayback.cs` | 自定义 `IAudioPlayback`（WPF `MediaPlayer`） | [7.7](#77-自定义播放后端) |
| `AudioWPFDemo/ViewModels/RhythmViewModel.cs` | 消费 `Frame`，把三轴变换转成缩放/位移/旋转 | [8](#8-用例七律动事件) |
| `AudioWPFDemo/Controls/AudioBarChart.cs` | 用 `AudioBarData` 画柱状图 | [5](#5-用例四完整数据包与柱状图) |
| `AudioWPFDemo/Services/OggToWavConverter.cs` | OGG → WAV 预处理 | [7.6](#76-默认播放后端mci) |

演示的加载流程值得单独看一眼：它只 `Analyze` 一次，然后用同一个 `Clip` 建 visual（16 带 / 2048）和 motion（3 带 / 512）两个包，最后 `_processor.Open(motion)`。这样文件只解码一次，两套参数互不影响。

如果想改用默认 MCI 后端，删掉 `MediaPlayerAudioPlayback`，把 `new AudioProcessor(_playback)` 改成 `new AudioProcessor()` 即可；其余播放控制代码不用改。代价是失去音量滑块（MCI 后端接口不暴露音量）以及部分格式依赖系统解码器。

---

## 12. 常见问题

### 12.1 调用了 `Play()`，但画面完全不动

按顺序检查：

1. 是否每帧调用了 `processor.Update()`？没有 `Update` 就没有律动事件，播放本身仍然会出声。
2. 是否 `Open` 过音频？`RhythmSource` 在没有音频时不会发事件。
3. 是否订阅的是 `processor.RhythmSource`，而不是某个已经失效的旧会话？

### 12.2 三个轴一起抽搐

大概率是拿 16 带特征轨道配了默认索引 0/1/2。改 `TransformMappingOptions.ForBandCount(16)`，或者律动单独做三带分析。

### 12.3 暂停后画面还在动 / 暂停后事件停了

暂停时 `Update` 仍会发 `PositionChanged`（位置不变），但 `RhythmSession` 的 `SkipDuplicateFrames` 会跳过重复 `Frame`。把定时器停掉是演示层的选择，不是库的要求。

### 12.4 播放结束后位置跳回 0

Core 在检测到自然结束时会统一把位置记为时长，并在下一帧进入 `Stopped`。如果你看到跳回 0，通常是后端在结束后归零而宿主直接读了后端；请用 `processor.PositionSeconds` 或 `PlaybackEnded` 事件，不要自己查后端。

### 12.5 OGG / 某些格式打不开

默认 MCI 依赖系统编解码器。OGG 建议先用演示里的 `OggToWavConverter`（NVorbis）转成 WAV，再交给类库。`AudioLoadException` 会给出失败路径。

### 12.6 自定义 `MediaPlayer` 后端没有声音

WPF `MediaPlayer.Open` 是异步的。实现里要先记下「播放意图」，在 `MediaOpened` 里真正 `Play`；`Seek` 在打开前也要记成待定位置。演示的 `MediaPlayerAudioPlayback` 已经处理了这些，可直接参考。

### 12.7 换歌后旧对象收不到事件

如果你直接订阅了 `RhythmSession`，换歌后必须重新订阅。用 `processor.RhythmSource` 或 `RhythmBehaviour` 的无参构造即可避免。

### 12.8 `Dispose` 之后别的窗口也不能用了

这是共享引擎的设计：`AudioProcessor.Dispose` 关停的是整个进程的引擎。只在宿主退出时释放一次。

### 12.9 播放位置有点「跳」

默认 MCI 的位置精度约几十毫秒；视觉跟随够用，严格对口型不够。需要更高精度时注入自己的 `IAudioPlayback`（例如 WASAPI）。

### 12.10 `ArgumentException`：`BandIndex` 越界

换频带预设后索引含义变了。三带下 0/1/2 是低/中/高，十六带下 0/1/2 全是低频。改映射时一起改 `BandIndex`，或改用 `ForBandCount`。

---

## 13. API 速查

### 13.1 `AudioProcessor`（`WallPaperAudioProcessing.Engine`）

分析：

| 成员 | 返回 |
| --- | --- |
| `Analyze(string)` | `AudioAnalysis` |
| `Load(string)` | `AudioClip` |
| `Inspect(string)` | `AudioFileInfo` |
| `AnalyzeAndPrint(string, TextWriter?)` | `AudioAnalysis` |
| `PrintInfo(AudioFileInfo, TextWriter?)` | — |
| `AnalyzeSpectrum(string, SpectrumAnalysisOptions?)` | `SpectrumTrack` |
| `AnalyzeSpectrum(AudioClip, SpectrumAnalysisOptions?)` | `SpectrumTrack` |
| `ExtractFeatures(string, ..., ...)` | `FeatureTrack` |
| `ExtractFeatures(SpectrumTrack, EnvelopeOptions?, NormalizationOptions?)` | `FeatureTrack` |
| `CreateBundle(string, ...)` | `AudioAnalysisBundle` |
| `CreateBundle(AudioClip, string, ...)` | `AudioAnalysisBundle` |
| `CreateTransformMapper(FeatureTrack, TransformMappingOptions?)` | `TransformMapper` |
| `PrintBundleInfo` / `PrintTransformInfo` / `PrintFeatureInfo` / `PrintSpectrumInfo` | — |

播放：

| 成员 | 说明 |
| --- | --- |
| `Open(string, motionOptions?, mappingOptions?, rhythmEventOptions?)` | 构建律动包并切换会话 |
| `Open(AudioAnalysisBundle, mappingOptions?, rhythmEventOptions?)` | 用现成律动包切换 |
| `OpenAsync(string, ..., CancellationToken)` | 异步版本 |
| `Close()` | 关闭当前音频 |
| `Play()` / `Pause()` / `Stop()` / `Seek(double)` / `Update()` | 播放控制与心跳 |
| `RhythmSource` | 稳定律动事件源 |
| `CurrentMotionBundle` / `CurrentInfo` / `CurrentFilePath` | 当前音频 |
| `PositionSeconds` / `DurationSeconds` / `PlaybackState` / `IsPlaying` | 状态 |
| 事件 `AudioOpened` / `AudioClosed` / `PlaybackStateChanged` / `PositionChanged` / `PlaybackEnded` | — |

### 13.2 `AudioProcessCore` 静态轴配置（`WallPaperAudioProcessing.Core`）

`ConfigureAxis`（两个重载）、`SetAxisAmplitude` / `SetAxisNeutral` / `SetAxisDeadZone` / `SetAxisRange`（各两个重载）、`GetAxis`、`SetAxis`、`CreateMapping`。详见 [8.6](#86-用例轴参数快捷配置白名单)。

### 13.3 `Rhythm` 命名空间

| 类型 | 用途 |
| --- | --- |
| `IRhythmEventSource` | 事件契约（Frame/AxisChanged/Impulse/Seeked/Completed） |
| `RhythmSession` | 一段音频的律动会话 |
| `RhythmBehaviour` | 继承式消费基类 |
| `RhythmBinding` | 组合式单轴绑定 |
| `RhythmEventSourceExtensions.Bind` | `RhythmBinding.Bind` 的链式写法 |
| `RhythmAxis` | Scale / OffsetX / OffsetY / Rotation |
| `RhythmEventOptions` | 事件判定参数 |
| `RhythmFrameEventArgs` / `RhythmAxisChangedEventArgs` / `RhythmImpulseEventArgs` / `RhythmSeekEventArgs` | 事件参数 |
| `VisualTransformExtensions.GetAxis` | 按轴取值 |

### 13.4 `Playback` 命名空间

| 类型 | 用途 |
| --- | --- |
| `IAudioPlayback` | 播放后端接口 |
| `AudioPlaybackState` | Stopped / Playing / Paused |
| `PlaybackPositionEventArgs` | 位置、时长、`Progress` |
| `PlaybackStateChangedEventArgs` | 前后状态与位置 |

### 13.5 `Model` 命名空间

| 类型 | 用途 |
| --- | --- |
| `AudioAnalysisBundle` | 解码 + 频谱 + 特征 + 柱数据的完整包 |
| `AudioBarData` | 柱状图绑定视图 |
| `AudioAnalysis` | `(Clip, Info)` |
| `AudioClip` | 样本容器 |
| `AudioFileInfo` | 文件与电平信息 |
| `SpectrumTrack` / `FeatureTrack` | 频谱 / 特征轨道 |
| `TransformMapper` | 三轴映射器（`Core.Dsp`） |
| `VisualTransform` | 一帧的三轴变换 |
| `BarSummary` / `FrequencyBand` / `SourceFormatInfo` | 辅助记录 |

---

## 14. 参数默认值总表

| 场景 | 参数 |
| --- | --- |
| 默认频谱分析 | 512 窗长 / 256 帧移 / Hann / 三带（20/250/2000/8000 Hz） |
| `AudioProcessor.Open` 律动包 | 三带 / 512 / 50% 重叠 / Hann，包络 `ForScale` |
| 画 16 带柱状图 | 2048 / 50% / Hann / `SixteenBand` |
| 缩放包络 | attack 30 ms / release 250 ms |
| 位移包络 | attack 90 ms / release 500 ms |
| 旋转包络 | attack 250 ms / release 800 ms |
| 归一化 | 95 分位数，输出 0~1，静音门限 1e-6 |
| 律动事件 | epsilon 1e-4，瞬态阈值 2.0，冷却 0.12 s，seek 阈值 0.35 s，完成容差 0.02 s |
| 缩放轴 | 0.20 幅度 / 1.0 静息 / 死区 0.05 / [1.0, 1.35] |
| 水平位移轴 | 0.035 幅度 / 导数模式 / 死区 0.05 / [−0.10, 0.10] |
| 垂直位移轴 | 默认关闭 / 0.025 幅度 / [−0.07, 0.07] |
| 旋转轴 | 8° 幅度 / 死区 0.08 / [−10, 10] |
| 演奏结束判定 | 200 ms 稳定期，位置记为时长 |

---

## 15. 相关文档

- 术语：[Glossary.md](Glossary.md)
- 分帧与窗长：[FramingAndWindows.md](FramingAndWindows.md)
- 参数枚举：[OptionsAndEnums.md](OptionsAndEnums.md)
- 平滑与归一化：[SmoothingAndNormalization.md](SmoothingAndNormalization.md)
- 三轴映射算法：[TransformMapping.md](TransformMapping.md)
- WPF 绘制：[WpfIntegration.md](WpfIntegration.md)
- 指标定义：[Metrics.md](Metrics.md)
