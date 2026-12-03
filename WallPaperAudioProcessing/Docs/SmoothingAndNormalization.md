# 平滑与归一化

这一层把「物理量」（频带电平）变成「视觉量」（0~1 的强度）。公式见 [Metrics.md](Metrics.md) 第 5、7 节，这里只讲**怎么用、怎么调、为什么会错**。

代码：`Core/Dsp/EnvelopeFollower.cs`、`Core/Dsp/Normalizer.cs`、`Core/FeatureExtractor.cs`

---

## 一、两步链路，顺序不能反

```
频带电平 → 非对称包络平滑 → 逐带分位数归一化 → FeatureTrack
```

⚠ **顺序反了等于白平滑。** 先归一化的话，分位数会被原始尖峰主导：
一个爆炸音效把 P95 拉到很高，归一化后所有正常内容都被压到 0.05 以下，
再去平滑也只是把一条几乎为 0 的线抹平。

验证脚本里做过对照：同一段数据，正确顺序输出均值 0.28，反了是 0.64 —— 差了 2.3 倍。

---

## 二、最省事的用法

```csharp
using var processor = new AudioProcessor();

// 一步到位（内部解码 + 频谱 + 特征）
var track = processor.ExtractFeatures(path,
    envelopeOptions: EnvelopeOptions.ForScale,
    normalizationOptions: new NormalizationOptions());

processor.PrintFeatureInfo(track);
```

三轴需要不同时间常数时，**算一次频谱，调三次**：

```csharp
var spectrum = processor.AnalyzeSpectrum(path);   // 耗时大头，只算一次

var scale    = processor.ExtractFeatures(spectrum, EnvelopeOptions.ForScale);
var offset   = processor.ExtractFeatures(spectrum, EnvelopeOptions.ForOffset);
var rotation = processor.ExtractFeatures(spectrum, EnvelopeOptions.ForRotation);
```

频谱分析几十到几百毫秒，平滑加归一化只有几毫秒。为了换个包络参数重算三遍 FFT 是纯浪费。

---

## 三、`EnvelopeOptions` 怎么填

```csharp
public sealed record EnvelopeOptions
{
    public double AttackTimeConstantMs { get; init; } = 30.0;
    public double ReleaseTimeConstantMs { get; init; } = 250.0;
    public bool Asymmetric { get; init; } = true;
    public bool InitializeFromFirstSample { get; init; } = true;
}
```

三个预设：

```csharp
EnvelopeOptions.ForScale     // 30 / 250 ms  呼吸 + 打击
EnvelopeOptions.ForOffset    // 90 / 500 ms  慢速浮沉
EnvelopeOptions.ForRotation  // 250 / 800 ms 缓慢转动
```

### 为什么 release 要跨一个数量级

`ForScale` 的 release 是 250 ms，`ForOffset` 500，`ForRotation` 800 —— 每个差不多是前一个的 1.6~2 倍。

这样一个鼓点打下去，视觉上是「先撑开（250ms 回弹）→ 再沉下去（500ms）→ 最后慢慢回正（800ms）」，三轴有先后就有层次。

⚠ 如果三轴的 release 都在 250 左右，它们会同相位同频率地一起动，看起来像整张图在规矩地一缩一蹦。`PrintFeatureInfo` 会打出 `rel/att` 比值，小于 1.5 会警告。

### `InitializeFromFirstSample`

默认 true。设成 false 会让包络从 0 开始爬，开头几帧被压低 ——
如果音频开头就有声音，视觉上会看到画面「慢慢亮起来」，这不是音乐带来的假象。

验证脚本里实测：首帧输入 0.5 时，从首帧初始化得到 0.5000，从零开始只有 0.1496。

---

## 四、`NormalizationOptions` 怎么填

```csharp
public sealed record NormalizationOptions
{
    public bool Enabled { get; init; } = true;
    public double Percentile { get; init; } = 95.0;
    public float Floor { get; init; }
    public float Ceiling { get; init; } = 1f;
    public float SilenceGate { get; init; } = 1e-6f;
}
```

### 分位数怎么选

95 是起点。然后看 `PrintFeatureInfo` 打出来的分布：

| 现象 | 含义 | 怎么调 |
| --- | --- | --- |
| >0.9 的帧超过 30% | 太松，一半时间贴顶 | 往 97 调 |
| <0.1 的帧超过 50% | 太紧，大部分时间没动作 | 往 90 调 |

这一段在报告里会直接标 `←太松` / `←太紧`，不用自己算。

### ⚠ `SilenceGate` 不是可选项

这是防「噪声放大」的必需品。

场景：一段录音的 8 kHz 以上完全干净，只有 −160 dBFS 的底噪。逐带归一化会把
这个底噪放大到满格，视觉上是一条疯狂跳动的线，而音乐里根本没有对应内容。

验证脚本里实测过：底噪量级 4e-8，P95 基准 2e-8，
- 有门限（1e-6）→ 输出全 0
- 无门限 → 输出最大 1.0，均值 0.398（整条假信号）

判断依据看 `track.NormalizationPivots`：某带 pivot 低于门限，说明整带被判静音了。

### `Floor` / `Ceiling` 什么时候改

一般不用改。想做「只在 0.2~0.8 之间变动」的保守效果时可以设 `Floor = 0.2, Ceiling = 0.8`。

---

## 五、逐带归一化 vs 全局归一化

默认**逐带独立**。三带的量级差一个数量级（高频带 128 个 bin 取平均、低频带只有 5 个），
统一归一化会被高频带主导。

验证脚本实测（三带原始量级 0.1 / 1 / 10）：

| 方式 | Low 均值 | Mid 均值 | High 均值 |
| --- | --- | --- | --- |
| 逐带 | 0.516 | 0.558 | 0.544 |
| 全局 | **0.006** | 0.062 | 0.594 |

全局归一化把低频带压到 0.006，几乎不动了。

⚠ 逐带归一化的固有代价：每条带都会「用满」自己的 0~1 区间。
一个本来很弱但高于门限的频带也会被放大到满格。这是取舍，不是 bug。

想让各带绝对量级保留就用全局归一化（`PercentileNormalize` 传整块数据），接受低频偏小。

---

## 六、`FeatureTrack` 三份数据

| 方法 | 内容 | 什么时候看 |
| --- | --- | --- |
| `GetLevels(i)` | 原始频带电平 | 数值全是 0，先看这个 —— 也许上游就没信号 |
| `GetEnvelopes(i)` | 平滑后、未归一化 | 判断平滑会不会过头 |
| `GetValues(i)` | **归一化后** | 🎯 给渲染层用 |

三份都是 `FrameCount × BandCount` 的 float，三分钟约 58 KB 一份，全存下来可忽略。

诊断用的还有 `NormalizationPivots` —— 各带的分位数基准。

---

## 七、读单个带的完整序列

⚠ 数据是帧主序（`frame * bandCount + band`），单个带在内存里是跳跃的，
所以不能返回 `ReadOnlySpan` 切片。要连续副本请：

```csharp
var series = new float[track.FrameCount];
track.CopyBandSeries(bandIndex: 0, series);   // 低频带完整时间序列
```

画图、做统计、存 CSV 都用得上。

---

## 八、时间轴

和 `SpectrumTrack` 一致：

```csharp
double t = track.GetFrameCenterTime(i);   // ← 对齐播放用这个
double t0 = track.GetFrameStartTime(i);   // 只在算区间时用
```

分析窗的能量集中在中间，用起点做时间戳会让整个视觉系统提前半个窗长（约 5 ms）。

---

## 九、控制台输出长什么样

```text
──────────────────────────────────────────────
特征提取参数
──────────────────────────────────────────────
帧率       : 93.75 Hz   ← α 换算用的是这个，不是采样率
帧数       : 4,838
覆盖时长   : 51.605 s

包络平滑
──────────────────────────────────────────────
attack     : τ = 30 ms  →  α = 0.29922
release    : τ = 250 ms  →  α = 0.04177
模式       : 非对称（上升快 / 下降慢）
rel/att    : 8.33 倍

归一化
──────────────────────────────────────────────
状态       : 启用，95 分位数
输出区间   : [0, 1]
静音门限   : 0.000001

各带分布（归一化后）
──────────────────────────────────────────────
  频带             基准P     >0.9    <0.1    均值    峰值
  ───────────────  ────────  ──────  ──────  ──────  ──────
  20-250 Hz          0.3842   11.2%   22.5%   0.512   1.000
  250-2000 Hz        0.2731    9.8%   26.1%   0.498   1.000
  2000-8000 Hz       0.0516    6.3%   31.4%   0.442   1.000
```

看三件事：

1. **帧率那一行** —— 确认不是采样率（93.75 对，24000 错）
2. **基准 P** —— 某带为 0 说明被判静音，不是算法坏了
3. **>0.9 / <0.1 比例** —— 直接对应「太松 / 太紧」

---

## 十、常见故障对照

| 症状 | 先查 | 再查 |
| --- | --- | --- |
| 包络几乎不动，像在水中漂 | α 是不是用采样率算的（差 200 多倍） | τ 是不是设太大了 |
| 画面抽搐 | attack 太小 | release 太小 |
| 打一下就没影 | release 太小 | — |
| 三轴同起同落，机械 | 三轴是否共用一个 `EnvelopeOptions` | release 比值够不够 |
| 某带全程 0 | 该带 pivot 是否低于门限 | 上游 `GetLevels` 是否本来就 0 |
| 某带全程满格 | 该带是否「很弱但高于门限」被放大 | 考虑改用全局归一化 |
| 数值一直在 0.9 以上 | 分位数太松，往 97 调 | — |
| 数值一直在 0.1 以下 | 分位数太紧，往 90 调 | — |
| 开头有假渐入 | `InitializeFromFirstSample` 是否被关掉 | — |
| 特征突然全变 NaN | 先查 `GetLevels` 有无异常值 | 归一化分母是否为 0 |
