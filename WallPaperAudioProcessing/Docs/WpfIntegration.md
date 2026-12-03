# 接入 WPF：绑定与绘制

这份文档回答「怎么把类库的分析结果接到 WPF 界面上」。

⚠ **类库本身不引用 WPF**，也不该引用 —— 它是 `net10.0` 类库，保持 UI 无关才能被控制台、测试、以后的 Unity 或 Avalonia 复用。
下面的 ViewModel 和控件代码是**给你拷到自己 WPF 项目里的**，不是类库的一部分。

---

## 一、先分清两种「直方图」

这两个东西数据源和参数完全不同，先确认你要哪个：

| | 频谱柱状图（spectrum bars） | 能量直方图（histogram） |
| --- | --- | --- |
| 横轴 | 频率（对数分布） | 能量值区间 |
| 竖轴 | 该频段当前能量 | 落在该区间的帧数 |
| 时间 | 每帧更新，随音乐跳动 | 整条算完，静态 |
| 典型用途 | 音频可视化、蹦迪柱 | 分析「这首歌的动态分布」 |
| 类库数据 | `bundle.Bars` | 需要自己统计，类库没提供 |

**下面主要讲第一种**（音频可视化几乎都是这个）。第二种在最后有一小节。

> 类库没提供能量直方图不是遗漏 —— 那是数据分析需求，不是可视化需求，用 `GetBandSeries` 拿到整条序列后自己分箱就行，十几行代码。

---

## 二、一条命令拿到全部数据

```csharp
using var processor = new AudioProcessor();

// 一次调用：解码 + 信息统计 + 频谱 + 特征 + 直方图数据
var bundle = processor.CreateBundle(path, new SpectrumAnalysisOptions
{
    WindowSizePreset = FftWindowSize.Size2048,
    Bands = BandPreset.SixteenBand,
});

processor.PrintBundleInfo(bundle);   // 把该核对的都打出来
```

`AudioAnalysisBundle` 里有这些东西：

| 成员 | 类型 | 用途 |
| --- | --- | --- |
| `Clip` | `AudioClip` | 解码后的样本（原始声道布局） |
| `Mono` | `AudioClip` | 单声道版本，惰性生成 |
| `Info` | `AudioFileInfo` | 时长、采样率、声道、峰值、RMS、源编码 |
| `Spectrum` | `SpectrumTrack` | 幅度谱与频带电平（物理量） |
| `Features` | `FeatureTrack` | 平滑 + 归一化后的中间产物 |
| **`Bars`** | **`AudioBarData`** | 🎯 **画图用，已备好绑定需要的一切** |
| `SpectrumOptions` 等 | 各 Options | 本次用的参数，排查时对照 |

**为什么打包**：它们全部来自同一次解码。分开请求会让同一个文件被解码三四遍，一首五分钟的歌每遍几百毫秒。

**要试多套参数时不要重复解码**：

```csharp
var clip = processor.Load(path);                       // 解码一次

var barsBundle   = processor.CreateBundle(clip, path, barsOptions);
var motionBundle = processor.CreateBundle(clip, path, motionOptions);
```

或者用 `WithEnvelope` 复用已算好的频谱，只重做平滑和归一化（几毫秒）：

```csharp
var scale    = bundle.WithEnvelope(EnvelopeOptions.ForScale);
var offset   = bundle.WithEnvelope(EnvelopeOptions.ForOffset);
var rotation = bundle.WithEnvelope(EnvelopeOptions.ForRotation);
```

---

## 三、`AudioBarData` 怎么用

这是专门为画图设计的一层，包装了归一化后的特征值。

### 拿当前这一帧的柱子高度（渲染循环用）

```csharp
// 长度 = BandCount，可复用，零分配
var buffer = new float[bundle.Bars.BandCount];

// 渲染循环里每帧调
bundle.Bars.GetInterpolatedFrame(playbackSeconds, buffer);
```

`GetInterpolatedFrame` 做**线性插值**，解决「分析帧率 23.4 Hz vs 渲染帧率 60/120/144 Hz 对不上」的问题。相邻两帧按时间比例混合，高刷屏上不会跳。

⚠ 还有一个 `GetFrame(int)` 是按帧索引直接取（也是零分配），但它不插值 —— 只在你想逐帧导出数据时用。

### 拿每根柱子的静态统计（图例、调试表格）

```csharp
foreach (BarSummary s in bundle.Bars.Summaries)
{
    // s.Label / LowHertz / HighHertz / StartBin / EndBin
    // s.Max / Mean / P95
    // s.IsUnstable  ← bin 数少于 3，这根柱子会抖
    Console.WriteLine(s.Description);
}
```

这个 `Summaries` 可以直接绑 XAML（`BarSummary` 是 `readonly record struct`，属性都可绑）。

### 拿某根柱子的完整时间序列（画波形、统计）

```csharp
float[] series = bundle.Bars.GetBandSeries(bandIndex: 0);   // 长度 = FrameCount
```

⚠ 每次调用新建数组，别在渲染循环里调。

### 时间换算

```csharp
double frameRate = bundle.Bars.FrameRate;                    // 23.44 Hz
int frame = bundle.Bars.GetFrameIndexAt(seconds);            // 取最近的帧
double t = bundle.Bars.GetFrameTime(frame);                  // 该帧的中心时刻
```

🎯 用 `GetFrameTime`（中心时刻）而不是起点。分析窗能量集中在中间，用起点会让视觉提前半个窗长（窗长 2048 时约 43 ms，肉眼可见）。

---

## 三、柱子数量决定了参数怎么配

这是最容易踩的坑：**默认三带只有 3 根柱子**。要多柱子得自己生成边界，而边界数量受 FFT 分辨率硬限制。

### 现在有现成的十六带预设

```csharp
var options = new SpectrumAnalysisOptions
{
    WindowSizePreset = FftWindowSize.Size2048,
    Bands = BandPreset.SixteenBand,      // 60–8000 Hz 几何等分，公比 1.358
};
```

边界是 `60, 81.5, 110.6, 150.2, 203.9, 276.8, 375.8, 510.3, 692.8, 940.7, 1277, 1734, 2354, 3196, 4340, 5892, 8000`（Hz）。

### 实测：窗长 × 采样率 决定有几根柱子会抖

「会抖」的判据是**该柱子覆盖的 bin 少于 3 个** —— 1 个 bin 是单点采样，2 个也只有两次机会，都随频谱细节剧烈跳动。

| 采样率 | 窗长 | Δf | 帧率 | 不足 3 bin 的柱 | 前 4 根柱的 bin 数 |
| --- | --- | --- | --- | --- | --- |
| 24 kHz | 512 | 46.9 Hz | 93.75 Hz | **6 / 16** | 1, 1, 1, 1 |
| 24 kHz | 1024 | 23.4 Hz | 46.88 Hz | 4 / 16 | 1, 1, 2, 2 |
| **24 kHz** | **2048** | **11.7 Hz** | **23.44 Hz** | **1 / 16** | **1, 3, 3, 5** |
| 24 kHz | 4096 | 5.9 Hz | 11.72 Hz | 0 / 16 | 3, 5, 7, 9 |
| 48 kHz | 2048 | 23.4 Hz | 46.88 Hz | 4 / 16 | 1, 1, 2, 2 |
| 48 kHz | 4096 | 11.7 Hz | 23.44 Hz | 1 / 16 | 1, 3, 3, 5 |

**结论**：
- 🎯 **24 kHz + 窗长 2048** 是最优性价比：只有第 1 根柱子抖，帧率 23.4 Hz 对柱状图够用
- 要「一根都不抖」必须窗长 4096，帧率掉到 11.7 Hz
- **48 kHz 要用 4096 才能达到 24k + 2048 的效果**，但每帧 FFT 规模翻倍、样本数还多一倍，总算力约 4 倍

⚠ **所以 48 kHz 素材真的该先降到 24 kHz。** 这不只是省算力，还直接决定了小窗长能不能用。
降采样不在类库里（见 README 已知约束），需要你自己用 NAudio 的 `WdlResamplingSampleProvider`。

### 为什么第一根柱子总是最不稳

几何分带下第一带最窄。16 带、60–8000 Hz 时公比 1.358，第一带只覆盖 `60–81.5 Hz` 共 21.5 Hz 宽，
而 24 kHz / 窗长 2048 的 Δf 是 11.7 Hz —— 只能装下 1 个 bin。

起点从 20 Hz 抬到 60 Hz 已经改善了（20 Hz 起点时第一带只覆盖 20–24 Hz，不到一个 bin 宽）。
再往上抬到 100 Hz 能让它变 2 个 bin，但那时已经放弃了很多低频。

**接受它**，或者用更长的 release 把它压平。

### 自定义柱数

```csharp
// 任意柱数、任意范围的几何分带
double[] edges = BandPresets.MakeLogarithmicEdges(lowHertz: 60, highHertz: 8000, bandCount: 24);

var options = new SpectrumAnalysisOptions
{
    WindowSizePreset = FftWindowSize.Size2048,
    BandEdgesHertz = edges,
};
```

⚠ `MakeLogarithmicEdges` 不校验「这个配置下柱子够不够 bin」。传之前自己算一下：

```text
某带的 bin 数 ≈ (high − low) / Δf，其中 Δf = 采样率 / 窗长
```

🎯 **自检公式**（写进自己的测试，比肉眼可靠）：

```text
各带 bin 数之和 == 末带的 endBin − 首带的 startBin + 1
```

⚠ 注意首带不从 bin 0 开始（60 Hz / 11.719 Hz ≈ 5.12，取 ceil 得 6），所以右边要减 `startBin`。
这一条我第一次就写错了。

---

## 四、ViewModel 骨架

```csharp
using System.Collections.ObjectModel;
using System.ComponentModel;
using WallPaperAudioProcessing.Model;

public sealed class SpectrumBarViewModel : INotifyPropertyChanged
{
    private readonly AudioBarData _bars;
    private readonly float[] _buffer;      // 复用缓冲，避免每帧分配

    public SpectrumBarViewModel(AudioBarData bars)
    {
        _bars = bars;
        _buffer = new float[bars.BandCount];

        // 柱子容器在构造时建好，之后只改值 —— 避免每帧增删集合触发重排
        Bars = new ObservableCollection<Bar>(
            bars.Summaries.Select(s => new Bar(s.Label)));
    }

    public ObservableCollection<Bar> Bars { get; }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>由渲染循环每帧调用，参数是播放进度（秒）。</summary>
    public void Update(double seconds)
    {
        // 插值：分析帧率 23.4 Hz 与渲染帧率 60~144 Hz 对不上，不插值会跳格
        _bars.GetInterpolatedFrame(seconds, _buffer);

        for (int i = 0; i < Bars.Count; i++)
        {
            Bars[i].Height = _buffer[i];
        }
    }
}

/// <summary>单根柱子。Height 变化时通知界面。</summary>
public sealed class Bar : INotifyPropertyChanged
{
    private float _height;

    public Bar(string label) => Label = label;

    public string Label { get; }

    public float Height
    {
        get => _height;
        set
        {
            // 差值太小就不通知，减少无谓的布局与重绘
            if (Math.Abs(_height - value) < 0.002f)
            {
                return;
            }

            _height = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Height)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}
```

三个关键点：

**1. `_buffer` 在构造时分配一次，之后复用。** 每帧 `new float[16]` 看着不多，但 120 fps 下一秒就是 120 次分配、7200 个数组。复用之后整条渲染路径零分配。

**2. 用 `GetInterpolatedFrame`，不用 `GetFrame`。** 后者按帧索引取，不插值 —— 23.4 Hz 的分析帧率在 60 fps 下每 2.56 帧才换一次数据，肉眼能看出跳。

**3. 构造时建好 Bars，之后只改值。** 如果每帧 `Clear()` 再 `Add()`，`ItemsControl` 会重建所有容器，16 根柱子每帧重建一次 CPU 明显上去。只改 `Height` 属性、让它触发绑定刷新，开销小一个数量级。

---

## 五、渲染循环：用 CompositionTarget.Rendering

```csharp
using System.Diagnostics;
using System.Windows.Media;

public partial class MainWindow : Window
{
    private readonly SpectrumBarViewModel _vm;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly double _audioDuration;

    public MainWindow()
    {
        InitializeComponent();

        // 假设 features 已经算好
        _vm = new SpectrumBarViewModel(features);
        _audioDuration = features.Duration;
        DataContext = _vm;

        // 跟着 WPF 的渲染节拍走，比自己开 DispatcherTimer 更贴屏
        CompositionTarget.Rendering += OnRendering;
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        // 这里只是用时钟模拟播放进度。真实场景应该换成播放器的实际位置
        double seconds = _clock.Elapsed.TotalSeconds % _audioDuration;
        _vm.Update(seconds);
    }

    protected override void OnClosed(EventArgs e)
    {
        // ⚠ 必须退订，否则窗口关了还在跑，造成泄漏
        CompositionTarget.Rendering -= OnRendering;
        base.OnClosed(e);
    }
}
```

⚠ **必须退订 `CompositionTarget.Rendering`**。这是 WPF 里最典型的泄漏来源之一：
静态事件持有窗口引用，窗口关不掉、GC 也回收不了。

🎯 真实场景下 `seconds` 应该来自播放器（MCI 的 `status position` 或 NAudio 的播放位置），
而不是自己的 Stopwatch —— 否则音画会慢慢漂移。

---

## 六、XAML：用 ItemsControl 画柱子

```xml
<ItemsControl ItemsSource="{Binding Bars}">
    <ItemsControl.ItemsPanel>
        <ItemsPanelTemplate>
            <UniformGrid Rows="1" />
        </ItemsPanelTemplate>
    </ItemsControl.ItemsPanel>

    <ItemsControl.ItemTemplate>
        <DataTemplate>
            <Grid Margin="1,0">
                <Grid.RowDefinitions>
                    <RowDefinition Height="*" />
                    <RowDefinition Height="Auto" />
                </Grid.RowDefinitions>

                <!-- 柱子：底部对齐，高度按比例 -->
                <Border Grid.Row="0" VerticalAlignment="Bottom"
                        Background="#4FC3F7" CornerRadius="2,2,0,0"
                        Height="{Binding Height, Converter={StaticResource HeightConverter}}" />

                <TextBlock Grid.Row="1" Text="{Binding Label}"
                           FontSize="9" Foreground="#888"
                           HorizontalAlignment="Center" />
            </Grid>
        </DataTemplate>
    </ItemsControl.ItemTemplate>
</ItemsControl>
```

高度转换器（把 0~1 映射成像素）：

```csharp
public sealed class HeightConverter : IValueConverter
{
    public double MaxHeight { get; set; } = 200;

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => System.Convert.ToDouble(value) * MaxHeight;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
```

### 柱子多了就别用 ItemsControl

超过 32 根柱子时，`ItemsControl` + 每根一个 `Border` 会开始吃力。
改用 `WriteableBitmap` 或 `DrawingVisual` 自己画：

```csharp
// 一次性建好，每帧只改像素，不碰视觉树
private WriteableBitmap _bitmap = new(800, 200, 96, 96, PixelFormats.Bgra32, null);

private void DrawBars(ReadOnlySpan<float> values)
{
    _bitmap.Lock();
    // ... 往 BackBuffer 写像素
    _bitmap.AddDirtyRect(new Int32Rect(0, 0, _bitmap.PixelWidth, _bitmap.PixelHeight));
    _bitmap.Unlock();
}
```

🎯 32 根以内用 ItemsControl 更省事，超过就上 WriteableBitmap。

---

## 七、时间插值已解决

分析帧率（23.4 / 93.75 Hz）和渲染帧率（60 / 120 / 144 Hz）对不上，必须插值，否则高刷屏上数值「一格一格跳」。

`AudioBarData.GetInterpolatedFrame(seconds, buffer)` 已经做了线性插值：

```csharp
var buffer = new float[bundle.Bars.BandCount];

// 渲染循环里
bundle.Bars.GetInterpolatedFrame(playbackSeconds, buffer);
```

为什么线性插值够用：`FeatureTrack` 里的值已经过非对称平滑，本身就是连续量，线性插值不会丢信息。

⚠ 但如果拿**原始电平**（`Spectrum.GetBandLevels`）来插值就会丢打击感 —— 10 ms 的尖峰被抹成缓坡。这也正是「瞬态要在提取阶段转成衰减曲线」的原因。所以插值请走 `Bars`，别绕到 `Spectrum`。

---

## 八、另一种解读：能量直方图

如果你要的是「这首歌的能量分布统计」，不是蹦迪柱：

```csharp
float[] series = bundle.Bars.GetBandSeries(bandIndex: 0);   // 低频带整条序列

// 分 20 个箱统计
const int binCount = 20;
var histogram = new int[binCount];

foreach (float v in series)
{
    int index = Math.Clamp((int)(v * binCount), 0, binCount - 1);
    histogram[index]++;
}

// histogram[i] 就是能量落在 [i/20, (i+1)/20) 的帧数
```

结果是静态的，算一次画一次，跟渲染循环无关。用来回答「这首歌是持续满格还是偶尔爆发」——
正好对应调参时说的「太松 / 太紧」。

---

## 九、快速验证清单

接入前先跑这两步，避免在 UI 里调试算法：

**1. 打一次数据包摘要，看柱子表格**

```csharp
processor.PrintBundleInfo(bundle);
```

重点看两列：
- `帧率 : 23.44 Hz` —— 如果显示的是 24000 之类，说明参数配错了
- `bin数` 那一列 —— 小于 3 的柱子视觉上必然抖，会被标 `⚠`

**2. 确认值在 0~1 之间，不是全 0 或全满**

```csharp
float[] frame = bundle.Bars.GetFrameCopy(100);
Console.WriteLine(string.Join(", ", frame));
```

两步都正常再接 WPF。UI 里排查 DSP 问题会多绕好几圈。

---

## 十、两套参数并行的完整示例

```csharp
using var processor = new AudioProcessor();

// 解码 + 统计只做一次，后面复用
var clip = processor.Load(path);

// ① 可视化用：窗长 2048，16 根柱子
var barsBundle = processor.CreateBundle(clip, path,
    spectrumOptions: new SpectrumAnalysisOptions
    {
        WindowSizePreset = FftWindowSize.Size2048,
        Bands = BandPreset.SixteenBand,
    },
    envelopeOptions: new EnvelopeOptions
    {
        AttackTimeConstantMs = 15,     // 柱子要跟手，attack 快一点
        ReleaseTimeConstantMs = 120,   // 收得也快，避免拖影
    });

// ② 律动用：窗长 512，三带，各自的时间常数
var motionBundle = processor.CreateBundle(clip, path,
    spectrumOptions: SpectrumAnalysisOptions.ForWindow(FftWindowSize.Size512));

var scale    = motionBundle.WithEnvelope(EnvelopeOptions.ForScale);
var offset   = motionBundle.WithEnvelope(EnvelopeOptions.ForOffset);
var rotation = motionBundle.WithEnvelope(EnvelopeOptions.ForRotation);
```

⚠ 两套参数的**帧率不同**（23.44 vs 93.75），所以下游取帧时要各自用自己的 `FrameRate` / `GetInterpolatedFrame`。
别把同一个 `seconds` 用不同的帧率换算后混着用 —— 插值方法内部已经处理了，直接传秒数就行。

⚠ 注意 `motionBundle` 的三次 `WithEnvelope` 复用了同一份频谱，只重做了平滑和归一化（每次几毫秒）。
不要为了三个轴算三遍 FFT。
