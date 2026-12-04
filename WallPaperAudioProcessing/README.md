# WallPaperAudioProcessing

通用音频分析类库。把音频文件离线分析成可按时间采样的特征轨道，供任意视觉系统做律动，也可直接驱动频谱柱状图。

当前阶段：**解码 → 频谱分析 → 包络平滑 → 分位数归一化 → 数据包 → 三轴映射 → 播放控制 → 律动事件**，整条链路已通，并有 WPF 演示（`AudioWPFDemo`）。

## 目录职责

| 目录 | 职责 | 关键类型 |
| --- | --- | --- |
| `Core/` | 引擎初始化、内部服务装配、解码与统计的实现 | `AudioProcessCore`、`AudioFileLoader`、`AudioProbe`、`SpectrumAnalyzer`、`FeatureExtractor`、`AudioBundleBuilder` |
| `Core/Dsp/` | DSP 原子组件，各自可独立验证 | `FrameSplitter`、`WindowFunctions`、`FftProcessor`、`BandMapper`、`EnvelopeFollower`、`Normalizer` |
| `Engine/` | 给使用者调用的门面与输出格式化 | `AudioProcessor`、`AudioConsoleReporter` |
| `Model/` | 不可变的数据结构，全库共用 | `AudioAnalysisBundle`、`AudioBarData`、`BarSummary`、`SpectrumTrack`、`FeatureTrack`、各 Options |
| `WinAPI/` | P/Invoke 与 MCI 命令字符串构造；默认播放后端会用到 | `WinMm`、`Kernel32`、`MciCommands` |
| `Docs/` | 学习资料：术语、公式、参数选择、调参手册 | 见下表 |
| `Tests/` | 公式验证脚本（Python + numpy，用于独立对拍，不参与编译） | `verify_*.py` |

## 学习资料

| 文档 | 内容 |
| --- | --- |
| [Docs/index.html](Docs/index.html) | 可视化总览：结构、路线、参数与 API 速查（浏览器直接打开） |
| [Docs/README.md](Docs/README.md) | 索引、建议阅读顺序、常见坑汇总 |
| [Docs/UsageGuide.md](Docs/UsageGuide.md) | 使用说明书：所有场景的代码写法（含播放与律动） |
| [Docs/Glossary.md](Docs/Glossary.md) | 术语表，按处理链路组织 |
| [Docs/Metrics.md](Docs/Metrics.md) | 指标公式，含适用条件与失效情况 |
| [Docs/FramingAndWindows.md](Docs/FramingAndWindows.md) | 参数选择与调参顺序 |
| [Docs/OptionsAndEnums.md](Docs/OptionsAndEnums.md) | 参数枚举速查（写调用代码时对照） |
| [Docs/SmoothingAndNormalization.md](Docs/SmoothingAndNormalization.md) | 平滑与归一化：怎么用、怎么调、为什么会错 |
| [Docs/WpfIntegration.md](Docs/WpfIntegration.md) | 接入 WPF：数据绑定、渲染循环、画频谱柱 |
| [Docs/TransformMapping.md](Docs/TransformMapping.md) | 三轴映射：特征值 → 缩放/位移/旋转 |

依赖方向：`Engine → Core → Model`，`Core → Rhythm`，`Playback → WinAPI`。
`Model` 不依赖任何上层，也不依赖 NAudio —— 只有 `Core` 认识第三方库。

## 用法

### 一键产出完整数据包

```csharp
using WallPaperAudioProcessing.Engine;

Console.OutputEncoding = System.Text.Encoding.UTF8;   // 中文控制台先设一次

using var processor = new AudioProcessor();

// 一次调用：解码 + 信息统计 + 频谱 + 特征 + 直方图数据
var bundle = processor.CreateBundle(path, new SpectrumAnalysisOptions
{
    WindowSizePreset = FftWindowSize.Size2048,
    Bands = BandPreset.SixteenBand,          // 16 根柱子，60–8000 Hz 几何分等
});

processor.PrintBundleInfo(bundle);           // 打印该核对的一切

// 画柱子：每帧插值取一次，零分配
var buffer = new float[bundle.Bars.BandCount];
bundle.Bars.GetInterpolatedFrame(playbackSeconds, buffer);

// 静态统计（可直接绑 XAML）
foreach (BarSummary s in bundle.Bars.Summaries)
{
    // s.Label / Max / Mean / P95 / IsUnstable
}
```

`AudioAnalysisBundle` 里有什么：

| 成员 | 用途 |
| --- | --- |
| `Clip` / `Mono` | 解码后的样本（原始声道 / 单声道） |
| `Info` | 时长、采样率、声道、峰值、RMS、源编码 |
| `Spectrum` | 幅度谱与频带电平（物理量） |
| `Features` | 平滑 + 归一化后的中间产物 |
| `Bars` | 🎯 画图用，已备好绑定需要的一切 |
| `SpectrumOptions` 等 | 本次参数，排查时对照 |

详见 [Docs/WpfIntegration.md](Docs/WpfIntegration.md)。

### 分步调用（要试多套参数时）

```csharp
var clip = processor.Load(path);                                  // 解码一次

var barsSpectrum   = processor.AnalyzeSpectrum(clip, barsOptions);
var motionSpectrum = processor.AnalyzeSpectrum(clip);              // 复用同一份样本

var barsFeatures = processor.ExtractFeatures(barsSpectrum);
var scaleTrack   = processor.ExtractFeatures(motionSpectrum, EnvelopeOptions.ForScale);
```

或者用 `bundle.WithEnvelope(...)` 复用已算好的频谱，只重做平滑（几毫秒）。

### 只要音频信息

```csharp
var analysis = processor.AnalyzeAndPrint(path);   // 读文件 + 统计 + 打印
AudioFileInfo info = processor.Inspect(path);     // 只要信息
AudioClip clip = processor.Load(path);            // 只要样本
```

频谱分析：

```csharp
// 默认参数：窗长 512、帧移 256、频带 20/250/2000/8000 Hz
var spectrum = processor.AnalyzeSpectrum(path);
processor.PrintSpectrumInfo(spectrum);

// 自定义参数（推荐用枚举，不用手算帧移）
var options = SpectrumAnalysisOptions.ForWindow(FftWindowSize.Size1024);   // 帧移自动 = 512

var options2 = new SpectrumAnalysisOptions
{
    WindowSizePreset = FftWindowSize.Size2048,
    Bands = BandPreset.SixteenBand,
    WindowFunction = WindowType.Hann,
};

// 在已有配置上改一项做 A/B 对比（record 的 with 表达式）
var sixBands = options2 with { Bands = BandPreset.SixBand };
```

四种枚举：`WindowType`（窗函数）、`FftWindowSize`（窗长）、`OverlapRatio`（重叠率）、`BandPreset`（频带，3/6/8/16 带）。
详见 [Docs/OptionsAndEnums.md](Docs/OptionsAndEnums.md)。

特征提取（平滑 + 归一化）：

```csharp
// 一步到位
var features = processor.ExtractFeatures(path);
processor.PrintFeatureInfo(features);

// 三轴需要不同时间常数：算一次频谱，调三次特征
var spectrum = processor.AnalyzeSpectrum(path);   // 耗时大头，只算一次

var scale    = processor.ExtractFeatures(spectrum, EnvelopeOptions.ForScale);
var offset   = processor.ExtractFeatures(spectrum, EnvelopeOptions.ForOffset);
var rotation = processor.ExtractFeatures(spectrum, EnvelopeOptions.ForRotation);

// 逐帧取最终的视觉量（已平滑、已归一化，0~1）
for (int i = 0; i < scale.FrameCount; i++)
{
    double t = scale.GetFrameCenterTime(i);   // 对齐播放用中心时刻
    ReadOnlySpan<float> bands = scale.GetValues(i);

    float low = bands[0];    // 驱动缩放
    float mid = bands[1];    // 驱动位移
    float high = bands[2];   // 辅助旋转
    _ = high;
}

// 取单个带的完整时间序列（内存里是跳跃的，不能直接切 Span）
var series = new float[scale.FrameCount];
scale.CopyBandSeries(bandIndex: 0, series);
```

详见 [Docs/SmoothingAndNormalization.md](Docs/SmoothingAndNormalization.md)。

三轴映射（特征值 → 画面运动）：

```csharp
// 三轴律动用三带（默认参数），别拿画柱的十六带轨道
var bundle = processor.CreateBundle(path);

var mapper = processor.CreateTransformMapper(bundle.Features);
processor.PrintTransformInfo(mapper);      // 调参只看这一份输出

// 渲染循环里每帧调，零分配
VisualTransform t = mapper.Map(playbackSeconds);
// t.Scale / t.OffsetX / t.OffsetY / t.RotationDegrees
```

缩放用单极性（只能放大，`Min = 1.0` 防止露边），位移用导数（有方向，静息自动回中）。

⚠ 三轴律动别复用画柱的十六带轨道 —— 默认索引 0/1/2 在十六带下全是低频，三个轴会同步抽搐。
这不会报错，只会让观感变差；`PrintTransformInfo` 会提示出来。

详见 [Docs/TransformMapping.md](Docs/TransformMapping.md)。

## 线程约定

- `AudioProcessCore` 是进程级单例，`Initialize` / `Shutdown` 有锁保护，可重复调用。
- 解码、统计、频谱分析、特征提取都无共享可变状态，可并发调用；但每次频谱分析要占几十 MB，并发度需自行控制。
- ⚠ **特征提取内部是串行的**：包络平滑是递归的（第 n 帧依赖第 n−1 帧），归一化要看整条序列，都做不到按帧并行 —— 与 FFT 阶段相反，那里帧之间独立。
- `AudioProcessor.Dispose()` 关的是共享引擎 —— 不要每个控件 new 一个。
- `AudioClip` 构造后事实只读，可跨线程传递；但 `GetChannel` / `MixToMono` 每次调用都分配新数组，热路径上应先取一次再缓存。
- `SpectrumTrack` / `FeatureTrack` 构造后不可变，`Get*` / `Sample*` 方法只读、零分配、可跨线程。
- `TransformMapper` 没有跨帧状态（导数用两点采样估算，不记「上一帧」），`Map` 可并发调用，拖动进度条跳转、循环播放都不会出错。

## 已知约束

- 整份 PCM 一次性读入内存。40 分钟 44.1kHz 立体声约 800 MB，长音频需要改成流式。
- 频谱结果也全量驻留内存：三分钟、24 kHz、窗长 512 约 35 MB。特征轨道三份数据共约 175 KB。
- **不内置重采样**。48 kHz 素材请先降到 24 kHz 再分析（整数倍抽取，无插值误差），或者用 `FftWindowSize.Size1024`。
- 只支持 Windows 上的完整格式列表；wav / mp3 / aiff 有平台无关实现，其余靠 Media Foundation。
- 默认播放后端使用 `WinAPI/` 的 MCI（仅 Windows，位置精度约几十毫秒）；需要更高精度或跨平台时实现 `IAudioPlayback` 注入。

## 验证

`Tests/` 下有五个脚本，用 numpy 独立复现核心公式，与文档结论逐条对拍（共 200 项）：

```bash
python3 Tests/verify_formulas.py   # 窗函数、分帧、bin 边界、单边谱、α 表（44 项）
python3 Tests/verify_presets.py    # 枚举预设：窗参数、重叠率、频带分布（42 项）
python3 Tests/verify_envelope.py   # 包络平滑、分位数归一化、静音门限（46 项）
python3 Tests/verify_bundle.py     # 16 带预设、几何分带、时间插值（31 项）
python3 Tests/verify_transform.py  # 三轴映射：软死区、单极性、导数、无状态性（37 项）
```

覆盖的重头：
- Hann 周期窗的相干增益与 ENBW、分帧计数边界、频带 bin 边界（含 `ceil(…) − 1` 与错误写法的对照）
- 单边谱 ×2 规则与 Parseval 关系、频带 RMS 电平、两套 α 换算表
- 四种窗的相干增益与 ENBW、重叠率到帧移的换算、各频带预设的 bin 分布
- 非对称包络的上升/衰减行为、分位数与 numpy 逐点对拍、静音门限防噪声放大、逐带 vs 全局归一化、两步顺序的影响
- 几何分带的公比恒定性、16 带在各种窗长/采样率下的 bin 数、插值边界夹取与不越界
- smoothstep 软死区 vs 硬截断的导数连续性、缩放永不小于 1.0、导数模式的静息回中、调用顺序无关性、短窗口的量化抖动

它们验证的是**公式与预设值**，不是 C# 代码本身。改了参数后重跑，能确认文档和实现没跑偏。

## 下一步

1. ~~分帧 + 窗函数 + FFT，产出幅度谱~~ ✅
2. ~~对数频带分箱~~ ✅
3. ~~非对称平滑包络（attack/release）、整轨分位数归一化~~ ✅
4. ~~按播放时间插值采样（`AudioBarData.GetInterpolatedFrame`）~~ ✅
5. ~~三轴映射（缩放 / 位移 / 旋转）~~ ✅
6. ~~播放控制与律动事件、WPF 渲染侧的实际接线~~ ✅（见 `AudioWPFDemo`）
7. 位移与旋转的合成顺序、振荡器模式（持续摆动）
