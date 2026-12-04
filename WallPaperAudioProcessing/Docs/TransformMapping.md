# 三轴映射：特征值怎么变成画面运动

前面几个文档讲的是「音频里有什么」，这份讲「画面怎么动」。

整条链路最后一段：

```text
音频 ──► 频谱 ──► 平滑 + 归一化 ──► 0~1 的特征值 ──► 三轴映射 ──► 缩放 / 位移 / 旋转
                    （已完成）                      （本文）
```

---

## 一、先看清一件事：位移不能和缩放用同一种映射

这是设计上唯一真正需要动脑的地方。

特征值是 **0~1**，只有大小没有方向。缩放和旋转可以直接用它（安静 → 原尺寸/不转，响 → 放大/倾斜）。但位移需要**左右摆动**，而单侧的值只能往一个方向推。

| 轴 | 静息状态 | 需要方向吗 | 该用的模式 |
| --- | --- | --- | --- |
| 缩放 | 1.0（原尺寸） | 不需要 | 单极性 |
| 旋转 | 0°（不转） | 不需要 | 单极性 |
| 位移 | 0（居中） | **需要** | **导数** |

用单极性做位移会得到什么：安静时停在静息值，响的时候被推向一侧、响得越厉害推得越远。视觉上是「一直被压向右边」，不是摆动。

---

## 二、导数模式：用「变化的快慢」决定方向

做法很简单：在 `t` 和 `t − Δ` 各采一次样，看差值是正还是负。

```text
音乐变响（值上升） → 差值为正 → 推向正方向
音乐衰减（值下降） → 差值为负 → 推向负方向
持续响亮（值不变） → 差值为零 → 回到中心
安静          → 两侧都为零 → 停在中心
```

这正好是「图像被声音推了一下，然后弹回来」的手感。

### 为什么用无状态差分，而不是记住「上一帧」

有状态就意味着依赖调用顺序。拖动进度条跳转、循环回绕、多线程渲染，每一种都会让「上一帧」变得没有意义。

两次采样虽然多读一次，但完全无副作用：任何时刻调用结果都一样，可重复、可并行、可随意跳转。这一条已经写进验证脚本（正序调用和逆序调用结果差 0）。

### ⚠ 窗口不能短于一个分析帧

数据只在分析帧边界上更新。如果采样间隔短于一帧，`t` 和 `t − Δ` 会随机落在同一帧或相邻帧上：

| 采样间隔 | 变化率范围 | 标准差 | 零值占比 |
| --- | --- | --- | --- |
| 30 ms（短于一帧） | 0 ~ 6.67 /s | 2.92 | **25.8%** |
| 128 ms（3 帧） | 4.69 ~ 6.25 /s | **0.24** | 0% |

（23.44 Hz 分析帧率、帧间隔 42.7 ms、真实变化率 4.69/s）

短窗口的后果是**抽一下停一下**，而且峰值被放大 1.42 倍——幅度失控。

所以默认值是 `0`，意思是「自动取 3 个分析帧间隔」。按实际帧率算，23 Hz 和 94 Hz 都跨得过三帧，不会踩这个坑。

### 边界：开头会不会「爆发」

两种模式行为不同，这点容易误判：

| 模式 | t=0 时的输出 | 原因 |
| --- | --- | --- |
| 单极性（缩放 / 旋转） | **第 0 帧的真实值** | 直接取值，没有差分 |
| 导数（位移） | 恒为静息值 | `t` 和 `t−Δ` 都被夹到第 0 帧，差值为 0 |

所以「开头没有爆发」这句话只对导数轴成立。单极性轴在 t=0 就是第 0 帧的样子：如果音频开头就有声，画面一上来就该是那个状态，这是正确的，不是 bug。

（我在运行时验证里一开始把它当成 bug 了，实测发现是断言写错。）

---

## 三、代码怎么写

### 最小可用例子

```csharp
using var processor = new AudioProcessor();

// 三轴律动用三带（默认参数）
var bundle = processor.CreateBundle(path);

var mapper = processor.CreateTransformMapper(bundle.Features);
processor.PrintTransformInfo(mapper);      // ← 调参只看这一份输出

// 渲染循环
void OnRendering(object? s, EventArgs e)
{
    var t = mapper.Map(playbackSeconds);
    // t.Scale / t.OffsetX / t.OffsetY / t.RotationDegrees
}
```

映射器在循环**外层**建一次。`Map` 返回结构体，零分配。

### 自己配参数

```csharp
var mapping = new TransformMappingOptions
{
    Scale = AxisMapping.ForScale with
    {
        Amplitude = 0.08f,        // 放大 8%，比默认更明显
    },
    OffsetX = AxisMapping.ForOffsetX with
    {
        Amplitude = 0.05f,        // 视口宽度的 5%
        ReferenceRate = 4f,       // 更灵敏，轻一点就推满
    },
    Rotation = AxisMapping.ForRotation with
    {
        Amplitude = 5f,           // 收到 5°，更含蓄
    },
    // OffsetY 默认关闭，想开就给它一条不同的频带
};

var mapper = processor.CreateTransformMapper(bundle.Features, mapping);
```

### 只验证缩放，先排除干扰

```csharp
var mapper = processor.CreateTransformMapper(
    bundle.Features, TransformMappingOptions.ScaleOnly);
```

位移和旋转全关，只看缩放。确认缩放对了，再逐个打开。

---

## 四、四个参数各自管什么

| 参数 | 作用 | 调错的症状 |
| --- | --- | --- |
| `Amplitude` | 满量程多大 | 太大：画面乱晃；太小：看不出来 |
| `Neutral` | 静息输出值 | 缩放不是 1.0 → 没音乐时尺寸也不对 |
| `DeadZone` | 多小的值算「没有」 | 太小：安静时微颤；太大：轻音不响应 |
| `ReferenceRate` | 变化多快算满量程 | 太大：推不动；太小：一直贴顶 |

### `Amplitude` 的单位是三种，不是一种

这是刻意的：

| 轴 | 单位 | 默认值 | 含义 |
| --- | --- | --- | --- |
| 缩放 | 倍率 | 0.06 | 最多放大 6% |
| 位移 | **视口比例** | 0.035 | 移动视口宽度的 3.5%（1920 宽下 ≈ 67 px） |
| 旋转 | 度 | 8 | 最多倾斜 8° |

位移用比例而不是像素，是为了让 1080p 和 4K 下观感一致。写死像素的话换个分辨率效果就变了。

### ⚠ 缩放的下限必须是 1.0

`AxisMapping.ForScale` 里 `Min = 1.0f` 不是随手填的。

画面铺满视口时，缩放如果小于 1，边缘会露出背景色——视觉上是一闪一闪的黑边。所以这个轴只能放大、不能缩小。

验证脚本里有一条专门检查这个：遍历 1001 个输入值，确认缩放永远 ≥ 1.0。

### ⚠ `ReferenceRate` 不是线性增益

直觉上「翻倍就该减半」，实际不是，因为输出还过了一层 smoothstep 整形：

| 方向量（速率/参考速率） | 整形后 | 比值 |
| --- | --- | --- |
| 0.10 | 0.028 | 0.28 |
| 0.20 | 0.104 | 0.52 |
| 0.33 | 0.259 | 0.78 |
| 0.50 | 0.500 | 1.00 |
| 0.80 | 0.896 | 1.12 |

所以 `ReferenceRate` 翻倍时输出大约变成 1/3.5，不是 1/2。这是个「手感旋钮」而不是「增益旋钮」，靠 `PrintTransformInfo` 的统计调，别指望算得出来。

顺带说：这个压缩对摆动的观感是**好事**——小变化被压掉，只有真正的重音才推得动画面。

### 为什么死区用 smoothstep 而不是硬截断

硬截断在阈值处斜率立刻跳到满值（实测 1.05），视觉上表现为「到了某个音量画面突然一跳」。

smoothstep 在边界和满值处斜率都接近 0（实测 0.0033），是 C1 连续的，看不出来。两者差距 317 倍。

---

## 五、`PrintTransformInfo` 怎么看

这是调映射参数唯一该看的输出：

```text
──────────────────────────────────────────────
三轴映射
──────────────────────────────────────────────
来源       : 3 带 × 1,208 帧 @ 93.75 Hz
导数窗口   : 32 ms   ← 位移轴的采样间隔

  轴      频带  模式  幅度      单位  静息  死区  实际区间
  ──────  ────  ────  ────────  ────  ────  ────  ────────────────
  缩放         0  单极      0.06  倍        1  0.05  1 ~ 1.06
  位移X        1  导数       3.5  %视口      0  0.05  -3.5% ~ 3.5%
  位移Y     已关闭
  旋转         2  单极         8  度        0  0.08  0 ~ 8

实际输出
──────────────────────────────────────────────
  轴        最小      最大      均值    贴顶    判定
  ──────  ────────  ────────  ────────  ──────  ──────────────
  缩放        1.0000    1.0600    1.0079     5%  正常
  位移X      -0.0040    0.0040    0.0003    11%  正常
  位移Y     （已关闭）
  旋转        1.1590    3.4627    2.1607     4%  正常
──────────────────────────────────────────────
```

位移显示成百分数（0.035 → 3.5%），因为「视口宽度的 3.5%」比「0.035」直观得多。

三个数字怎么读：

| 列 | 判断 |
| --- | --- |
| **区间** | 只用了一小部分 → 幅度太大；顶到两端 → 幅度太小或夹取太紧 |
| **贴顶** | 超过 20% 说明长期饱和，看起来像「不响应」而不是「响应到最大」 |
| **均值** | 缩放该略高于静息值；位移和旋转该在静息值附近（正负对称） |

系统会自动标出三种问题：

- `完全不响应` → 查 `BandIndex` 和死区；导数模式还要查窗口是否短于一帧
- `长期饱和` → 幅度调小或调高 `ReferenceRate`
- `主用不到下限`（仅缩放）→ 幅度或死区过大

---

## 六、和 `AudioBarData` 是什么关系

两者都吃 `FeatureTrack`，但输出的东西完全不同：

| | `AudioBarData` | `TransformMapper` |
| --- | --- | --- |
| 输出 | 每帧的柱子高度（整行） | 每帧的变换参数（4 个标量） |
| 用途 | 画频谱柱状图 | 驱动画面 / 视觉对象 |
| 采样 | 整行插值 | 只取需要的 4 个带 |
| 有状态吗 | 无 | 无 |

`TransformMapper` 内部用 `FeatureTrack.SampleBandValue`，只读 4 个带的值，不像 `Bars` 要填满整行。

---

## 七、⚠ 不要拿画柱的轨道去驱动三轴

这是最容易犯的错，而且**不会报错**：

```csharp
// ❌ 错：十六带下默认映射的 0/1/2 全是低频（60~150 Hz）
var barsBundle = processor.CreateBundle(path, barsOptions);
var mapper = processor.CreateTransformMapper(barsBundle.Features);

// ✅ 对：三轴律动单独用三带分析一次
var motionBundle = processor.CreateBundle(path);
var mapper = processor.CreateTransformMapper(motionBundle.Features);
```

十六带时三个轴会被同一段低音同时拉动，看到的是「整幅画一起抽搐」而不是三轴各自响应。

### 为什么这里没有校验

索引 `0/1/2` 在**任何** `bandCount ≥ 3` 的轨道上都合法，所以校验通过了——这不是遗漏，是索引本身确实有效，只是含义错了。

> 我一度以为这种情况会抛异常，实测发现不会。已改正：兜底只能放在统计报告里。

唯一的防线是 `PrintTransformInfo` 会认出来：

```text
  ⚠ 轨道有 16 带，但所有轴都只用到第 2 带以内的索引。
    多带情况下这几条带通常落在同一频段，三个轴会同步运动。
    三轴律动建议单独用三带分析，或改用 TransformMappingOptions.ForBandCount。
```

判据是「频带数 ≥ 8 且所有启用轴的索引都压在最低三分之一」。八带是经验分界——六带时 0/1/2 已经跨了低中高，不算问题。

### 确实要在多带轨道上映射时

```csharp
var mapping = TransformMappingOptions.ForBandCount(barsBundle.Bars.BandCount);
var mapper = processor.CreateTransformMapper(barsBundle.Features, mapping);
```

按比例分配：缩放取最低带、位移取 1/3 处、旋转取 2/3 处（16 带时是 0 / 5 / 10）。
这只是个起点，真正的调法还是拿素材试。

---

## 八、两套参数并行的完整写法

```csharp
using var processor = new AudioProcessor();
var clip = processor.Load(path);            // 解码一次

// ① 画柱：16 带，窗长 2048
var barsBundle = processor.CreateBundle(clip, path, new SpectrumAnalysisOptions
{
    WindowSizePreset = FftWindowSize.Size2048,
    Bands = BandPreset.SixteenBand,
});

// ② 律动：3 带，窗长 512，帧率 93.75 Hz
var motionBundle = processor.CreateBundle(clip, path,
    spectrumOptions: SpectrumAnalysisOptions.ForWindow(FftWindowSize.Size512));

var barBuffer = new float[barsBundle.Bars.BandCount];

var scale    = processor.CreateTransformMapper(
    motionBundle.WithEnvelope(EnvelopeOptions.ForScale).Features);
var offset   = processor.CreateTransformMapper(
    motionBundle.WithEnvelope(EnvelopeOptions.ForOffset).Features);
var rotation = processor.CreateTransformMapper(
    motionBundle.WithEnvelope(EnvelopeOptions.ForRotation).Features);

void OnRendering(object? s, EventArgs e)
{
    barsBundle.Bars.GetInterpolatedFrame(playbackSeconds, barBuffer);

    // 三轴用各自的包络，所以「跟手程度」不同 ——
    // 缩放最快（250ms release），旋转最慢（800ms），观感上不会齐步走
    var ts = scale.Map(playbackSeconds);
    var to = offset.Map(playbackSeconds);
    var tr = rotation.Map(playbackSeconds);
}
```

三轴各自的时间常数是有意义的：

| 轴 | release | 效果 |
| --- | --- | --- |
| 缩放 | 250 ms | 跟拍，鼓点一到就放大 |
| 位移 | 500 ms | 慢一点，像惯性 |
| 旋转 | 800 ms | 最慢，像缓慢漂移 |

如果三个轴用同一个包络，它们会齐步运动，看起来是「整个画面在呼吸」而不是「有层次地响应」。

---

## 九、验证情况

| 层 | 怎么验的 | 结果 |
| --- | --- | --- |
| 映射数学 | numpy 独立复刻，37 项对拍 | 全过 |
| C# 运行时 | 临时控制台入口，18 项实跑 | 全过（临时文件已删） |
| 报告格式 | 实跑打印两次（三带 / 十六带） | 表头与数值对齐 |

运行时抓到两个问题，都来自我自己的错误判断：

1. **以为十六带配默认索引会抛异常** —— 实际索引 0/1/2 在任何 ≥3 带的轨道上都合法，静默通过。已改正文档，并把兜底改成统计报告里的警告。
2. **以为 t=0 该是静息状态** —— 单极性轴输出的是第 0 帧真实值。已改正断言与文档。

## 十、还没做的

- **位移和旋转的合成顺序**。现在给的是四个独立标量，怎么组合成最终的渲染变换由调用方决定。`VisualTransform.ToAffineMatrix()` 只给缩放 + 平移，不含旋转（旋转必须绕画面中心，3×2 矩阵表达不了）。
- **振荡器模式**。现在位移是「被推一下」，不是「持续摆动」。想要持续摆动需要相位状态，会破坏无状态性，得另开一路。
- **WPF 实际渲染代码**。这里没有 WPF 环境，`Docs/WpfIntegration.md` 里的 ViewModel 是按标准用法写的，没跑过。
- **`PrintTransformInfo` 的中文对齐**。中文占两列但按一字符补齐，所以列宽有偏差。和现有其它报告输出同样的毛病，没单独处理。
