# 类库 API 指南

`WallPaperAudioProcessing` 是与界面解耦的分析库。本页按“我要做什么”组织，给出可以直接抄的代码。

---

## 引用类库

目前还没有发布 NuGet 包。在同一个解决方案里，用项目引用：

```xml
<ItemGroup>
  <ProjectReference Include="..\WallPaperAudioProcessing\WallPaperAudioProcessing.csproj" />
</ItemGroup>
```

类库目标 `net10.0`，依赖 NAudio 3.3.0 与 FftSharp 2.2.0。核心分析链路不依赖 WPF。

---

## 生命周期

```csharp
using WallPaperAudioProcessing.Engine;

using var processor = new AudioProcessor();
```

`AudioProcessor` 背后是进程级单例 `AudioProcessCore`，`Dispose()` 会关闭共享引擎。

- **整个进程创建一个就够了**，不要每个控件、每个文件 new 一个。
- 可以在多个线程并发调用分析 API；每次频谱分析占几十 MB，并发度自己控制。
- `Dispose` 之后再调用会抛 `ObjectDisposedException`。

---

## API 速查

| 方法 | 返回 | 用途 |
| --- | --- | --- |
| `Analyze(path)` | `AudioAnalysis` | 解码 + 信息统计 |
| `Load(path)` | `AudioClip` | 只要样本 |
| `Inspect(path)` | `AudioFileInfo` | 只要信息 |
| `AnalyzeAndPrint(path)` | `AudioAnalysis` | 解码 + 统计 + 打印 |
| `AnalyzeSpectrum(path, options?)` | `SpectrumTrack` | 频谱分析 |
| `AnalyzeSpectrum(clip, options?)` | `SpectrumTrack` | 对已解码样本做频谱 |
| `ExtractFeatures(path, ...)` | `FeatureTrack` | 一步完成频谱 + 平滑 + 归一化 |
| `ExtractFeatures(spectrum, ...)` | `FeatureTrack` | 复用频谱，只重做特征 |
| `CreateBundle(path, ...)` | `AudioAnalysisBundle` | 🎯 一次拿到界面需要的全部数据 |
| `CreateBundle(clip, path, ...)` | `AudioAnalysisBundle` | 复用已解码样本 |
| `CreateTransformMapper(track, options?)` | `TransformMapper` | 特征 → 缩放 / 位移 / 旋转 |
| `PrintInfo` / `PrintSpectrumInfo` / `PrintFeatureInfo` / `PrintBundleInfo` / `PrintTransformInfo` | — | 控制台核对 |

所有 `options` 参数都可以传 `null` 使用默认值。

---

## 场景 1：只想知道音频信息

```csharp
using var processor = new AudioProcessor();

AudioFileInfo info = processor.Inspect(path);
Console.WriteLine($"{info.SampleRate} Hz, {info.ChannelCount} ch, {info.Duration}");

processor.PrintInfo(info);   // 表格形式打印全部字段
```

`AudioFileInfo` 包含时长、采样率、声道布局、解码位深、文件大小、峰值、RMS、峰值因子、源编码等信息。

---

## 场景 2：做频谱分析

```csharp
using WallPaperAudioProcessing.Model.Analysis;
using WallPaperAudioProcessing.Model.Options;

var options = new SpectrumAnalysisOptions
{
    WindowSizePreset = FftWindowSize.Size2048,
    Bands = BandPreset.SixteenBand,
    WindowFunction = WindowType.Hann,
    Overlap = OverlapRatio.Half,
};

SpectrumTrack spectrum = processor.AnalyzeSpectrum(path, options);
processor.PrintSpectrumInfo(spectrum);

// 按帧读取
for (int i = 0; i < spectrum.FrameCount; i++)
{
    ReadOnlySpan<float> bandLevels = spectrum.GetBandLevels(i);
    ReadOnlySpan<double> magnitudes = spectrum.GetMagnitudes(i);
}
```

`SpectrumTrack` 的常用成员：

| 成员 | 含义 |
| --- | --- |
| `SampleRate` / `WindowSize` / `HopSize` / `FftSize` | 实际分析参数 |
| `FrameCount` / `BandCount` / `BinCount` | 数据维度 |
| `FrequencyResolution` | `SampleRate / WindowSize`，真实频率分辨率 |
| `FrameRate` | `SampleRate / HopSize`，分析帧率 |
| `Duration` | 轨道覆盖的时长 |
| `GetBandLevels(frame)` | 该帧各频带电平 |
| `GetMagnitudes(frame)` | 该帧单边幅度谱 |
| `GetFrameCenterTime(frame)` | 帧中心时刻，对齐播放用 |
| `GetBinFrequency(bin)` | bin 对应的频率 |

---

## 场景 3：提取特征（平滑 + 归一化）

一步到位：

```csharp
FeatureTrack features = processor.ExtractFeatures(path);
processor.PrintFeatureInfo(features);
```

三轴需要不同时间常数时，**算一次频谱，调三次特征**：

```csharp
SpectrumTrack spectrum = processor.AnalyzeSpectrum(path);   // 耗时大头，只算一次

FeatureTrack scale    = processor.ExtractFeatures(spectrum, EnvelopeOptions.ForScale);
FeatureTrack offset   = processor.ExtractFeatures(spectrum, EnvelopeOptions.ForOffset);
FeatureTrack rotation = processor.ExtractFeatures(spectrum, EnvelopeOptions.ForRotation);
```

`FeatureTrack` 保存三份数据：

| 方法 | 内容 |
| --- | --- |
| `GetLevels(frame)` | 归一化前的频带电平 |
| `GetEnvelopes(frame)` | 平滑后的包络 |
| `GetValues(frame)` | 归一化后的最终值（0–1） |
| `CopyBandSeries(band, span)` | 取某个频带的完整时间序列 |
| `SampleValues(seconds, span)` | 按播放时间插值取样 |
| `SampleBandValue(band, seconds)` | 取单个带在某一时刻的值 |
| `GetFrameCenterTime(frame)` | 帧中心时刻 |

> ⚠ 不要直接对 `GetValues(i)` 返回的 `ReadOnlySpan` 做切片保存——内部是跳跃存储。需要完整序列时用 `CopyBandSeries`。

---

## 场景 4：一次拿到界面需要的全部数据

```csharp
using WallPaperAudioProcessing.Model.Analysis;
using WallPaperAudioProcessing.Model.Options;

var bundle = processor.CreateBundle(path, new SpectrumAnalysisOptions
{
    WindowSizePreset = FftWindowSize.Size2048,
    Bands = BandPreset.SixteenBand,
});

processor.PrintBundleInfo(bundle);
```

`AudioAnalysisBundle` 成员：

| 成员 | 用途 |
| --- | --- |
| `Clip` / `Mono` | 原始声道 / 单声道样本 |
| `Info` | 文件信息 |
| `Spectrum` | 频谱轨道 |
| `Features` | 特征轨道 |
| `Bars` | 🎯 `AudioBarData`，画柱子直接用 |
| `SpectrumOptions` / `EnvelopeOptions` / `NormalizationOptions` | 本次参数 |
| `Summary` | 一行摘要 |

想换包络参数但保留频谱：

```csharp
var scaleBundle    = bundle.WithEnvelope(EnvelopeOptions.ForScale);
var offsetBundle   = bundle.WithEnvelope(EnvelopeOptions.ForOffset);
var rotationBundle = bundle.WithEnvelope(EnvelopeOptions.ForRotation);
```

`Clip`、`Info`、`Spectrum` 是共享的，只重算 `Features` 和 `Bars`，几毫秒完成。

---

## 场景 5：在渲染循环里画柱子

```csharp
float[] buffer = new float[bundle.Bars.BandCount];

// 每帧调用，零分配
bundle.Bars.GetInterpolatedFrame(playbackSeconds, buffer);

for (int i = 0; i < buffer.Length; i++)
{
    double height = buffer[i] * maxHeight;
    // 画第 i 根柱子
}
```

`AudioBarData` 常用成员：

| 成员 | 含义 |
| --- | --- |
| `BandCount` / `FrameCount` / `FrameRate` / `Duration` | 数据维度 |
| `Labels` | 每根柱子的频率标签 |
| `Summaries` | 每根柱子的 `Max` / `Mean` / `P95` / `IsUnstable` |
| `GetFrame(frame)` | 原始帧（`ReadOnlySpan<float>`） |
| `GetFrameCopy(frame)` | 原始帧的数组副本 |
| `GetBandSeries(band)` | 某个带的完整序列 |
| `GetFrameTime(frame)` | 帧中心时刻 |
| `GetFrameIndexAt(seconds)` | 时间 → 帧号 |
| `GetInterpolatedFrame(seconds, span)` | 🎯 按时间插值，零分配 |
| `GetInterpolatedFrame(seconds)` | 同上，返回新数组（方便但会分配） |

`Summaries[i].IsUnstable` 表示该频带覆盖的 bin 数不足，视觉上必然抖动。调频带数时先看这个标记。

---

## 场景 6：三轴律动

```csharp
using WallPaperAudioProcessing.Model.Records;

var mapper = processor.CreateTransformMapper(bundle.Features);
processor.PrintTransformInfo(mapper);

// 渲染循环里
VisualTransform t = mapper.Map(playbackSeconds);

// 缩放 + 位移合成仿射矩阵（位移单位是视口比例，记得乘上实际尺寸）
var (m11, m12, m21, m22, ox, oy) = t.ToAffineMatrix();
image.RenderTransformOrigin = new Point(0.5, 0.5);
image.RenderTransform = new MatrixTransform(
    new Matrix(m11, m12, m21, m22, ox * viewportWidth, oy * viewportHeight));

// 旋转不含在仿射矩阵里，单独用 RotateTransform 绕中心旋转。
// t.RotationDegrees
```

自定义映射：

```csharp
using WallPaperAudioProcessing.Model.Options;

var options = new TransformMappingOptions
{
    Scale = AxisMapping.ForScale with { Amplitude = 0.08f, BandIndex = 0 },
    OffsetX = AxisMapping.ForOffsetX with { Amplitude = 0.03f, BandIndex = 1 },
    OffsetY = AxisMapping.ForOffsetY with { Amplitude = 0.03f, BandIndex = 1 },
    Rotation = AxisMapping.ForRotation with { Amplitude = 6f, BandIndex = 2 },
};

var mapper = processor.CreateTransformMapper(bundle.Features, options);
```

> ⚠ **不要拿十六带轨道直接驱动相机**。默认索引 0/1/2 在十六带下全是低频，三个轴会一起抽搐。要么用默认三带 `bundle`，要么用 `TransformMappingOptions.ForBandCount(16)` 重新分配索引。

---

## 场景 7：自定义频带

```csharp
var options = new SpectrumAnalysisOptions
{
    WindowSizePreset = FftWindowSize.Size2048,
    BandEdgesHertz = new[] { 20.0, 60, 120, 250, 500, 1000, 2000, 4000, 8000 },
};
```

边界必须严格递增，左闭右开。也可以直接用 `BandPresets.MakeLogarithmicEdges(60, 8000, 32)` 生成 32 个几何等分的频带。

---

## 异常处理

| 异常 | 触发条件 |
| --- | --- |
| `AudioLoadException` | 文件不存在、格式不支持、解码失败 |
| `ArgumentException` | 参数非法（窗长不是 2 的幂、频带边界不递增、音频过短等） |
| `ObjectDisposedException` | `AudioProcessor` 已释放 |
| `IOException` | 文件被占用或读写失败 |

建议在加载入口统一捕获并显示可读消息：

```csharp
try
{
    var bundle = processor.CreateBundle(path, options);
}
catch (AudioLoadException ex)
{
    status = "无法读取音频：" + ex.Message;
}
catch (ArgumentException ex)
{
    status = "分析参数不合法：" + ex.Message;
}
```

---

## 线程约定

- `Load` / `Analyze` / `AnalyzeSpectrum` / `ExtractFeatures` / `CreateBundle` 可并发调用，没有共享可变状态。
- 特征提取内部串行，别指望它按帧并行。
- `AudioClip` 可跨线程传递；`GetChannel` / `MixToMono` 每次分配新数组，热路径先缓存。
- `SpectrumTrack` / `FeatureTrack` / `AudioBarData` 构造后不可变，读取零分配、可跨线程。
- `TransformMapper.Map` 无跨帧状态，可以并发调用，跳转与循环播放安全。

---

## 进一步阅读

- [类库 README](https://github.com/Fluctuatehueas/AudioSpecturmLab/blob/main/WallPaperAudioProcessing/README.md)
- [参数枚举速查](https://github.com/Fluctuatehueas/AudioSpecturmLab/blob/main/WallPaperAudioProcessing/Docs/OptionsAndEnums.md)
- [平滑与归一化](https://github.com/Fluctuatehueas/AudioSpecturmLab/blob/main/WallPaperAudioProcessing/Docs/SmoothingAndNormalization.md)
- [三轴映射](https://github.com/Fluctuatehueas/AudioSpecturmLab/blob/main/WallPaperAudioProcessing/Docs/TransformMapping.md)
- [WPF 集成](WPF-集成)
