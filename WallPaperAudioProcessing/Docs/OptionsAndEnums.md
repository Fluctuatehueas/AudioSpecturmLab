# 参数枚举速查

`SpectrumAnalysisOptions` 的枚举预设。想填数字也行，但用枚举能避开大部分坑。

---

## 一、四种枚举

| 枚举 | 作用 | 常用值 |
| --- | --- | --- |
| `WindowType` | 窗函数类型 | `Hann`（默认） |
| `FftWindowSize` | 窗长预设 | `Size512`（24k 律动）/ `Size2048`（画柱） |
| `OverlapRatio` | 帧移重叠率 | `Half`（默认 50%） |
| `BandPreset` | 频带划分 | `ThreeBand`（律动）/ `SixteenBand`（画柱） |

---

## 二、最常用的三种写法

### 1. 简短到一行

```csharp
// 24 kHz 下的推荐配置：窗长 512、50% 重叠 → 帧移 256、帧率 93.75 Hz
var options = SpectrumAnalysisOptions.ForWindow(FftWindowSize.Size512);

// 48 kHz 素材不降采样时的配置：窗长 1024 → Δf = 46.875 Hz
var options = SpectrumAnalysisOptions.ForWindow(FftWindowSize.Size1024);
```

`ForWindow` 的第二个参数默认是 `OverlapRatio.Half`，一般不用写。

### 2. 用对象初始化器

```csharp
var options = new SpectrumAnalysisOptions
{
    WindowSizePreset = FftWindowSize.Size1024,
    Overlap = OverlapRatio.Half,        // 帧移自动 = 512，不用手算
    Bands = BandPreset.SixBand,
    WindowFunction = WindowType.Hann,
};
```

### 3. 在已有配置上改一项

```csharp
var baseline = SpectrumAnalysisOptions.ForWindow(FftWindowSize.Size512);

// A/B 对比，只换频带，其余照抄
var sixBands = baseline with { Bands = BandPreset.SixBand };

// 只换窗长，重叠率还是 50%（帧移跟着自动变）
var longWindow = baseline with { WindowSizePreset = FftWindowSize.Size1024 };
```

`with` 生成新对象，`baseline` 不动。

---

## 三、预设优先规则

窗长、帧移、频带这三个量各有「数字」和「枚举」两条路。规则统一：

| 量 | 数字属性 | 枚举属性 | 谁优先 |
| --- | --- | --- | --- |
| 窗长 | `WindowSize` | `WindowSizePreset` | 枚举非空时用枚举 |
| 帧移 | `HopSize` | `Overlap` | 枚举非空时按重叠率算 |
| 频带 | `BandEdgesHertz` | `Bands` | 枚举非空时用预设 |

**建议只填一种。** 两个都填不报错，但枚举会静默覆盖数字，容易造成「我明明改了 WindowSize 怎么没生效」的困惑。

`Validate()` 校验的是**有效值**（`EffectiveWindowSize` 等），所以用枚举时数字属性里躺着不相干的旧值也不会误报。

---

## 四、窗长怎么选

`FftWindowSize` 的值与后果（24 kHz 采样）：

| 预设 | Δf | 20–250 Hz bin 数 | 适合 |
| --- | --- | --- | --- |
| `Size128` | 187.5 Hz | 1 | 仅快速验证 |
| `Size256` | 93.75 Hz | 2 | 只要鼓点，不要低音 |
| **`Size512`** | **46.875 Hz** | **5** | 🎯 推荐 |
| `Size1024` | 23.4 Hz | 10 | 低频更准，帧率减半 |
| `Size2048` | 11.7 Hz | 20 | 想分析音高 |
| `Size4096` | 5.9 Hz | 39 | 瞬态已糊 |
| `Size8192` | 2.9 Hz | 79 | 跟不上鼓点 |

48 kHz 采样下同样窗长的 Δf 翻倍。所以 **48k 素材想达到 46.875 Hz 的分辨率，要选 `Size1024`**。

---

## 五、重叠率怎么选

| 预设 | 帧移（窗长 512） | 帧率（24 kHz） | 备注 |
| --- | --- | --- | --- |
| `None` | 512 | 46.9 Hz | 会漏样本，不推荐 |
| `Quarter` | 384 | 62.5 Hz | 省算力 |
| **`Half`** | **256** | **93.75 Hz** | 🎯 标准做法 |
| `ThreeQuarters` | 128 | 187.5 Hz | 更连续，算力翻倍 |

帧率要略高于渲染帧率。60 fps 渲染用 `Half` 就有 1.5 个分析帧可用，够插值。

---

## 六、频带预设怎么选

### `ThreeBand`（默认）🎯

```
20–250 / 250–2000 / 2000–8000 Hz
bin:  1-5      6-42        43-170      （24k / 窗长 512）
数量: 5 个     37 个       128 个
```

三轴映射共三个自由度，一个轴一个带，不多不少。这是推荐的律动配置。

### `SixBand`

```
20–125 / 125–250 / 250–500 / 500–2000 / 2000–5000 / 5000–10000 Hz
bin: 1-2    3-5       6-10      11-42      43-106       107-213
数量: 2 个   3 个      5 个       32 个      64 个        107 个
```

做频谱柱状图的起点。⚠ **第一带只有 2 个 bin**，数值会跳，必须重度平滑。想让它可用需要把窗长加到 1024。

### `EightBand`

```
20 / 47 / 112 / 267 / 632 / 1500 / 3557 / 8434 / 20000 Hz
```

按对数等分，每带约 2.37 倍。⚠ **两个实测问题**：

1. 前两带各只有 **1 个 bin**（24k / 窗长 512），数值剧烈跳动
2. 最后一带名义到 20000 Hz，但 24 kHz 采样的奈奎斯特只有 12000 Hz，实际只覆盖 **8434–12000 Hz**

第二个不是 bug，是采样定理的硬限制。想看 20 kHz 就必须用 40 kHz 以上采样率。

### `SixteenBand` 🎯 画柱状图用

```
60 / 81.5 / 110.6 / 150.2 / 203.9 / 276.8 / 375.8 / 510.3 / 692.8 / 940.7
   / 1277 / 1734 / 2354 / 3196 / 4340 / 5892 / 8000 Hz
```

60–8000 Hz 几何等分，公比 1.358。**专为频谱柱状图设计**，起点刻意从 60 Hz 而不是 20 Hz ——
20 Hz 起点会让第一带只覆盖 20–24 Hz（不到一个 bin 宽）。

⚠ 必须配长窗，否则低频柱子 bin 数不够：

| 采样率 | 窗长 | 帧率 | 不足 3 bin 的柱 |
| --- | --- | --- | --- |
| 24 kHz | 512 | 93.75 Hz | 6 / 16 |
| 24 kHz | 1024 | 46.88 Hz | 4 / 16 |
| **24 kHz** | **2048** | **23.44 Hz** | **1 / 16** ← 推荐 |
| 24 kHz | 4096 | 11.72 Hz | 0 / 16 |
| 48 kHz | 2048 | 46.88 Hz | 4 / 16 |
| 48 kHz | 4096 | 23.44 Hz | 1 / 16 |

**48 kHz 要用 4096 才能达到 24k + 2048 的效果**，算力约 4 倍 —— 这是「48k 素材该先降到 24k」的另一个理由。

完整对比见 [WpfIntegration.md](WpfIntegration.md)。

### 自定义柱数

```csharp
double[] edges = BandPresets.MakeLogarithmicEdges(lowHertz: 60, highHertz: 8000, bandCount: 24);
```

---

## 七、窗函数怎么选

| 类型 | 旁瓣 | 相干增益 | ENBW | 什么时候用 |
| --- | --- | --- | --- | --- |
| `Rectangular` | −13 dB | 1.00 | 1.00 | 只看原始截断效果 |
| **`Hann`** | **−31 dB** | **0.50** | **1.50** | 🎯 通用首选 |
| `Hamming` | −43 dB | 0.54 | 1.36 | 近端泄漏敏感 |
| `Blackman` | −58 dB | 0.42 | 1.73 | 弱信号在强信号旁 |

**几乎永远用 `Hann`。** 选别的只会让单频分辨率变差。

⚠ 但要知道：**换窗会让所有特征数值整体缩放**（相干增益不同，Hann 是 0.5、Blackman 是 0.42，差 19%）。所以调参期间不要中途换窗，否则之前调好的所有阈值全部作废。

`ApplyWindow = false` 等价于 `Rectangular`，保留它只为向后兼容，新代码不用。

---

## 八、三套现成配置

```csharp
// ① 律动用（三轴映射）：24 kHz 素材
var a = SpectrumAnalysisOptions.ForWindow(FftWindowSize.Size512);
// 窗长 512、帧移 256、帧率 93.75 Hz、三带、低频带 5 bin

// ② 画柱状图：16 根柱子
var b = new SpectrumAnalysisOptions
{
    WindowSizePreset = FftWindowSize.Size2048,
    Bands = BandPreset.SixteenBand,
};
// 窗长 2048、帧移 1024、帧率 23.44 Hz、16 带、只有 1 根柱子 bin 不足

// ③ 48 kHz 素材不降采样时的律动配置
var c = SpectrumAnalysisOptions.ForWindow(FftWindowSize.Size1024);
// Δf = 46.875 Hz、帧率 93.75 Hz —— 和 ① 等价，但每帧 FFT 规模翻倍
```

① 和 ③ 的分析质量完全相同，差别只在算力。这就是为什么一直建议降采样到 24 kHz。

② 的帧率只有 23.44 Hz，**画柱够用、驱动连续运动不够** —— 所以可视化和律动应该是两套参数。

---

## 九、校验失败会报什么

```csharp
options.Validate();   // 手动调，或让 AnalyzeSpectrum 内部替你调
```

| 情况 | 异常信息关键片段 |
| --- | --- |
| 帧移 > 窗长 | 「会有样本被跳过、瞬态可能整帧丢失」 |
| FFT 点数非 2 的幂 | 「必须是 2 的幂，例如 256 / 512 / 1024」 |
| FFT 点数 < 窗长 | 「一帧样本装不下」 |
| 频带边界不递增 | 「必须严格递增，但 X 之后的 Y 没有变大」 |
| 频带边界为负/非有限 | 「必须是非负有限数」 |
| 枚举值未定义 | 「未定义的窗长预设 / 重叠率预设 / 频带预设」 |

⚠ `Validate()` 不会自动在构造时跑 —— `init` 属性逐个赋值的过程中间状态可能不合法，那时候校验会误报。它由 `AnalyzeSpectrum` 在动手前调用。
