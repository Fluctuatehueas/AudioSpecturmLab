# 学习资料索引

这份文档面向「边写边学」。三份正文按用途分开，不要混着读。

| 文档 | 回答什么问题 | 什么时候看 |
| --- | --- | --- |
| [index.html](index.html) | 可视化总览：结构、路线、参数与 API 速查 | 想先建立整体印象时 |
| [UsageGuide.md](UsageGuide.md) | 这个场景的代码怎么写 | 动手写功能时先看 |
| [Glossary.md](Glossary.md) | 这个词是什么意思 | 看到陌生术语时查 |
| [Metrics.md](Metrics.md) | 这个指标怎么算 | 要动手实现某个特征时看 |
| [FramingAndWindows.md](FramingAndWindows.md) | 参数该填多少 | 开始写代码前看一遍 |
| [OptionsAndEnums.md](OptionsAndEnums.md) | 代码里怎么填参数（枚举速查） | 写调用代码时对照 |
| [SmoothingAndNormalization.md](SmoothingAndNormalization.md) | 平滑和归一化怎么用、怎么调 | 想让观感好看起来时 |
| [WpfIntegration.md](WpfIntegration.md) | 怎么接到 WPF 上画出来 | 要画界面时 |
| [TransformMapping.md](TransformMapping.md) | 特征值怎么变成缩放/位移/旋转 | 要驱动画面运动时 |

---

## 建议阅读顺序

如果你只想尽快让画面跟着音乐动起来，按这个顺序：

```mermaid
flowchart LR
    A[Framing 第0节 结论表] --> B[Glossary 第3-5节 频域]
    B --> C[Glossary 第7节 包络]
    C --> D[Metrics 第5节 平滑]
    D --> E[SmoothingAndNormalization]
    E --> F[Framing 第6节 调参顺序]
```

理由：真正决定观感的不是 FFT 算得对不对，而是**包络怎么平滑**。FFT 部分照公式写就行，包络部分每首歌都要重调。

---

## 三个最容易踩的坑

先记住这三条，能省掉大量排查时间：

### 1. 时间常数的 `Fs` 是帧率，不是采样率

`α = 1 − exp(−1 / (τ · 帧率))`

用采样率去算会差三百多倍，包络几乎不动。详见 [Metrics](Metrics.md#时间常数--系数换算)。

### 2. 三轴共用一个特征就是机械

缩放、位移、旋转必须来自不同频带、不同时间常数。详见 [Framing](FramingAndWindows.md#三轴配置)。

### 3. NaN 会污染整条轨道

一个除零产生的 `NaN`，经线性插值后会让整段变成 `NaN`，画面直接消失。每个除法前判分母。详见 [Metrics](Metrics.md#3-静音导致-nan--infinity)。

---

## 文档里标了什么

| 标记 | 含义 |
| --- | --- |
| ✅ | 有标准或文献依据，可直接引用 |
| ⚠ | 有多种变体 / 常见错误 / 与直觉不符 |
| 🎯 | 本项目的具体建议，不是通用结论 |

---

## 我没有核实的地方

诚实交代一下，避免你把这些当定论：

- **文献的卷期页码**：参考方向的作者和标题我有把握，但没逐条核对出版信息。写正式文档前请自己查。
- **BS.1770 的具体数值**（−70 LUFS、−10 LU 等门限）：来自我的记忆，没有对照原文。做合规实现请查标准或直接用 libebur128 这类成熟库。
- **性能数字**：全是估算，没有实测。你的机器和素材会给出真实答案。
- **谱质心该用幅度加权还是功率加权**：文献两种都常见，我给不出「哪个更标准」的结论，只能建议选定一种并固定。

---

## 相关标准与文献

需要查证原意时，这些是源头：

| 主题 | 出处 |
| --- | --- |
| 窗函数对比 | Harris, F. J. (1978). *On the use of windows for harmonic analysis with the DFT.* Proc. IEEE 66(1) |
| ERB / 听觉滤波 | Glasberg & Moore (1990). *Derivation of auditory filter shapes from notched-noise data.* Hearing Research 47 |
| Bark 近似 | Traunmüller (1990). *Analytical expressions for the tonotopic sensory scale.* JASA 88(1), 97–100 |
| 起音检测 | Bello et al. (2005). *A tutorial on onset detection in music signals.* IEEE TSAP 13(5) |
| 响度 | ITU-R BS.1770；EBU R128 |
| 计权曲线 | IEC 61672-1:2013 |
