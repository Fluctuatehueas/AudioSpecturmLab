# WPF 集成

这页讲怎么把 `AudioBarData` 和 `FeatureTrack` 接到 WPF 界面。演示程序 `AudioWPFDemo` 本身就是一个完整例子，可以直接对照源码。

---

## 先分清两种“直方图”

| 类型 | 数据来源 | 用途 |
| --- | --- | --- |
| **频谱直方图** | `AudioBarData.GetInterpolatedFrame` | 每帧取当前频谱柱高，跟着播放动 |
| **能量直方图** | `AudioBarData.GetFrame` 聚合 | 整首歌的静态概览，不参与渲染循环 |

演示程序两者都有：上方是频谱柱，进度条下方是能量概览。别把两者混成一个控件。

---

## 最小接线

### 1. ViewModel 持有一个 `AudioProcessor`

```csharp
public sealed partial class SpectrumViewModel : ObservableObject, IDisposable
{
    private readonly AudioProcessor _processor = new();
    private AudioAnalysisBundle? _bundle;
    private float[] _frameBuffer = Array.Empty<float>();

    public float[] ChartValues { get; private set; } = Array.Empty<float>();

    public async Task LoadAsync(string path)
    {
        // 分析放后台线程，UI 不冻结
        _bundle = await Task.Run(() => _processor.CreateBundle(path, new SpectrumAnalysisOptions
        {
            WindowSizePreset = FftWindowSize.Size2048,
            Bands = BandPreset.SixteenBand,
        }));

        _frameBuffer = new float[_bundle.Bars.BandCount];
        ChartValues = new float[_bundle.Bars.BandCount];

        OnPropertyChanged(nameof(ChartValues));
    }

    public void Update(double playbackSeconds)
    {
        if (_bundle is null) return;

        _bundle.Bars.GetInterpolatedFrame(playbackSeconds, _frameBuffer);

        // 控件靠“换新数组”触发重绘；16 个 float 的分配可以忽略。
        ChartValues = (float[])_frameBuffer.Clone();
        OnPropertyChanged(nameof(ChartValues));
    }

    public void Dispose() => _processor.Dispose();
}
```

> `AudioProcessor` 是进程级门面，整个应用只创建一个。不要在每个 ViewModel、每个控件里 new。

### 2. XAML 绑定

```xml
<Window x:Class="MyApp.MainWindow"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        xmlns:controls="clr-namespace:AudioWPFDemo.Controls">
    <Grid>
        <controls:AudioBarChart Values="{Binding ChartValues}"
                                Mode="Vertical"
                                ShowTrack="True"
                                ShowPeakHold="True" />
    </Grid>
</Window>
```

> 上面的写法假设你把 `AudioWPFDemo/Controls/AudioBarChart.cs` 和 `Themes/AudioBarChart.xaml` 复制进了自己的项目。如果控件在另一个程序集里，`clr-namespace` 后面要加 `;assembly=程序集名`。

演示程序里的 `AudioBarChart` 支持：

| 属性 | 作用 |
| --- | --- |
| `Values` / `Labels` | 柱高与标签 |
| `Mode` | `Vertical` / `Horizontal` / `Ring` |
| `BarBrush` / `TrackBrush` / `PeakBrush` | 配色 |
| `ShowTrack` / `ShowGrid` / `ShowLabels` | 辅助元素 |
| `ShowPeakHold` / `PeakHoldSeconds` / `PeakFallSpeed` | 峰值保持 |
| `BarGapRatio` / `BarCornerRadius` | 柱间距与圆角 |
| `RingStartAngle` / `RingSweepAngle` / `RingInnerRatio` | 圆环布局 |

如果只想要逻辑、不要这个控件，可以自己画：`Values` 是 0–1 的 `float[]`，乘以画布高度即可。

---

## 渲染循环

推荐用 `CompositionTarget.Rendering`，它和 WPF 的合成帧同步：

```csharp
public MainWindow()
{
    InitializeComponent();
    CompositionTarget.Rendering += OnRendering;
    _clock.Start();
}

private readonly Stopwatch _clock = new();
private double _anchorSeconds;

private void OnRendering(object? sender, EventArgs e)
{
    double t = _anchorSeconds + _clock.Elapsed.TotalSeconds;
    _vm.Update(t);
}
```

如果音频由 `MediaPlayer` 播放，建议“自有时钟 + 媒体时钟校正”：

- 视觉刷新由 `Stopwatch` 驱动，保证 60 fps；
- 每隔约半秒读一次 `MediaPlayer.Position`，偏差超过阈值时重新对齐。

这样即使系统缺少解码器、`MediaPlayer` 播放失败，频谱仍然能完整走完，不会卡死。演示程序的 `MainViewModel` 就是这么做的。

---

## 播放进度与拖动

- 拖动进度条时，暂停视觉时钟对滑块的写入；
- 松开后一次性 `Seek`，再按新时间刷新一帧；
- `LostMouseCapture` 要兜底处理，否则 Alt+Tab 后可能收不到 `MouseUp`。

```csharp
private void OnSeekStart(object sender, MouseButtonEventArgs e) => _vm.IsUserSeeking = true;

private void OnSeekEnd(object sender, MouseButtonEventArgs e)
{
    _vm.IsUserSeeking = false;
    _vm.SeekTo(PositionSlider.Value);
}
```

`AudioBarData.GetInterpolatedFrame` 和 `TransformMapper.Map` 都没有跨帧状态，跳转、循环播放不会出错。

---

## 性能：柱子多了就别用 ItemsControl

每根柱子一个 `ItemsControl` 项，在 16 根时没问题；到 64 根、60 fps 时，布局与绑定开销会明显。

两种更稳的做法：

1. **自定义 `FrameworkElement` + `OnRender`**：一次 `DrawingContext.DrawRectangle` 画完所有柱子，零控件开销。演示程序的 `AudioBarChart` 就是这么做的。
2. **`WriteableBitmap` / `DrawingVisual`**：适合更复杂的绘制或渐变。

`AudioBarChart` 的 `Values` 是依赖属性，注册时带了 `AffectsRender`。换一个新数组就会触发重绘；如果复用同一个数组，需要手动 `InvalidateVisual()`。

---

## 配色与主题

演示程序把颜色集中在 `AudioWPFDemo/Themes/`：

- `LightTheme.xaml`：页面背景、卡片、文字、强调色；
- `AudioBarChart.xaml`：柱状图的画刷、圆角、标签样式。

自定义控件时，尽量用 `DynamicResource` 引用主题画刷，切换主题时不用改代码。

---

## 律动预览

三轴映射的结果是 `VisualTransform`：

```csharp
var mapper = _processor.CreateTransformMapper(_bundle.Features);
VisualTransform t = mapper.Map(seconds);

// 缩放 + 位移
var (m11, m12, m21, m22, ox, oy) = t.ToAffineMatrix();
Preview.RenderTransformOrigin = new Point(0.5, 0.5);
Preview.RenderTransform = new MatrixTransform(
    new Matrix(m11, m12, m21, m22, ox * Preview.ActualWidth, oy * Preview.ActualHeight));

// 旋转单独用 RotateTransform，绕中心
```

注意：

- `OffsetX` / `OffsetY` 的单位是**视口比例**，不是像素，使用前乘上实际宽高；
- `ToAffineMatrix()` **不含旋转**，旋转必须绕中心单独处理；
- 缩放只放大不缩小，`Min = 1.0` 防止露边。

---

## 加载与错误处理

```csharp
try
{
    _bundle = await Task.Run(() => _processor.CreateBundle(path, options));
    HasAudio = true;
    StatusText = "分析完成";
}
catch (AudioLoadException ex)
{
    StatusText = "无法读取音频：" + ex.Message;
}
catch (ArgumentException ex)
{
    StatusText = "分析参数不合法：" + ex.Message;
}
```

要点：

- 分析在后台线程，完成后回 UI 线程更新绑定；
- 加载失败时保留上一个文件的数据，不要先清空；
- 大文件分析可能持续数秒，显示“正在分析…”并禁用相关按钮。

---

## 检查清单

- [ ] 整个应用只创建了一个 `AudioProcessor`，并在窗口关闭时 `Dispose`。
- [ ] 分析在后台线程，UI 线程不做 FFT。
- [ ] 渲染循环只做插值取样，不做分析、不做 LINQ。
- [ ] 每帧复用 `float[]` 缓冲区；需要触发重绘时才克隆或 `InvalidateVisual`。
- [ ] 拖动进度条时暂停时钟写入，松开后定位。
- [ ] 解码失败时可视化仍可运行。
- [ ] 律动用三带轨道，画柱用十六带轨道。

---

## 进一步阅读

- [WPF 集成详解](https://github.com/Fluctuatehueas/AudioSpecturmLab/blob/main/WallPaperAudioProcessing/Docs/WpfIntegration.md)
- [三轴映射](https://github.com/Fluctuatehueas/AudioSpecturmLab/blob/main/WallPaperAudioProcessing/Docs/TransformMapping.md)
- [类库 API 指南](类库-API-指南)
- [参数与调音](参数与调音)
