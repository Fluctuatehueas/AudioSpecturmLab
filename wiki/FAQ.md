# FAQ

遇到问题时先在这里找。没有答案的话，欢迎到 [Issues](https://github.com/Fluctuatehueas/AudioSpecturmLab/issues) 提问，附上系统版本、音频格式和分析参数。

---

## 启动与运行

### 双击 exe 没反应，或提示缺少运行时

- 如果你下载的是 `framework-dependent` 版本，需要安装 [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)。
- 如果提示缺少 `Microsoft.WindowsDesktop.App`，说明装的是普通 Runtime 而不是 Desktop Runtime。
- 最省事的办法是改用 `self-contained` 版本，解压即用。

### SmartScreen 提示“Windows 已保护你的电脑”

程序没有代码签名。点“更多信息 → 仍要运行”。如果你介意，可以自行用代码签名证书签名，或从源码构建。

### 能在 macOS / Linux 上运行吗

演示程序是 WPF，只能跑在 Windows。类库 `WallPaperAudioProcessing` 目标 `net10.0`，核心分析链路不依赖 WPF；WAV / MP3 / AIFF 解码跨平台，其他格式依赖 Windows Media Foundation。你可以在其他平台引用类库做分析，但需要自己写界面或命令行。

---

## 音频与播放

### 没有声音，但频谱在动

演示程序用 `MediaPlayer` 出声，视觉由独立时钟驱动。如果系统缺少对应格式的解码器，`MediaPlayer` 会失败，但频谱仍能完整播放。

处理办法：

- 确认系统音量与输出设备；
- 换 WAV 测试；
- 如果是 M4A / WMA / FLAC，确认 Windows 有对应解码器；
- 需要声音时，可以把音频转成 WAV 再加载。

### OGG 文件加载失败

类库的 NAudio 解码链不保证支持 OGG。点击界面上的 **“OGG 转 WAV”**，程序会用 NVorbis 解码并另存为 16 位 PCM WAV，然后自动载入。

### 支持哪些格式

WAV、MP3、AIFF / AIF 在所有平台可用；M4A、WMA、FLAC 等在 Windows 上由 Media Foundation 兜底；OGG 需要先转 WAV。

---

## 频谱与柱状图

### 所有柱子都很低，或者几乎不动

按顺序检查：

1. **音量是否太小**：归一化会参考整条序列的 95 分位数，但整首歌都很轻时，柱子仍然会显得低。
2. **频带是否覆盖了内容**：低频起点 60 Hz 对某些素材偏高，可以自定义边界。
3. **窗长是否太大**：窗长 4096 会让瞬态糊成一片，鼓点不明显。
4. **包络 release 是否太长**：release 800 ms 会让柱子回弹很慢，看起来“不动”。
5. **归一化是否太保守**：把 `Percentile` 从 95 调到 90，会更容易打满。

### 柱子剧烈抖动

通常是该频带覆盖的 bin 数不足。每个频带至少要有 3 个 bin：

```
bin 数 ≈ 频带宽度 / (采样率 / 窗长)
```

处理办法：

- 增大窗长；
- 提高低频起点（例如 60 Hz 而不是 20 Hz）；
- 减少频带数；
- 降低采样率（48 kHz → 24 kHz）。

`AudioBarData.Summaries[i].IsUnstable` 会标出有问题的柱子。

### 第一根柱子总是最不稳

几何分带下第一带最窄，最容易只覆盖 1 个 bin。把低频起点从 20 Hz 提高到 60 Hz，或者减少频带数，会明显改善。

### 圆环模式看起来是反的 / 起点不对

调整 `RingStartAngle`（默认 135°）和 `RingSweepAngle`（默认 270°）。圆环按顺时针增长，角度单位是度。

---

## 参数与律动

### 改了三轴参数，画面没变化

检查你是不是只改了 `EnvelopeOptions`，但仍在用旧的 `FeatureTrack` / `TransformMapper`。参数变化后需要重新 `ExtractFeatures`，再重新 `CreateTransformMapper`。演示程序会在参数切换时重建数据包。

### 三个轴一起动，看起来很机械

多半是拿了十六带轨道去驱动相机。默认索引 0/1/2 在十六带下全是低频。改用默认三带 `bundle`，或者：

```csharp
var options = TransformMappingOptions.ForBandCount(16);
var mapper = processor.CreateTransformMapper(bundle.Features, options);
```

### 缩放时画面露边

缩放下限必须是 1.0，且旋转需要额外的余量：

```
s_min ≥ cos(θ) + (W / H) × sin(θ)
```

16:9、±1.5° 时至少 1.046。把基础缩放垫高到 1.05 以上。

### 位移方向反了

`OffsetY` 的正值方向是**向下**（WPF 约定）。如果你的画布坐标原点在左下，需要取反。

### 画面突然消失

多半是 `NaN` 污染。检查自定义处理里的除法分母；类库内部有静音门限，但你自己的后处理仍可能引入除零。

---

## 性能与内存

### 加载很慢

分析是离线的，加载时要完整解码 + FFT 一遍。三分钟 24 kHz 音频通常在几百毫秒到几秒量级，取决于窗长和机器。窗长 4096 比 512 慢很多。

如果只需要画柱，不要同时算三套特征；先 `CreateBundle` 一次，再用 `WithEnvelope` 复用频谱。

### 内存占用很高

整份 PCM 一次性读入内存：

- 40 分钟 44.1 kHz 立体声 ≈ 800 MB；
- 频谱结果也全量驻留；
- 长音频需要改成流式分析（尚未实现）。

处理办法：先裁剪音频，或降低采样率，或减少分析时长。

### 渲染掉帧

- 不要把 FFT 放在渲染循环里；
- 每帧复用 `float[]`；
- 柱子多时不要用 `ItemsControl`，改用自定义 `OnRender`；
- 遥测文本不要每帧更新，演示程序每 3–4 帧更新一次。

---

## 构建与发布

### `dotnet build` 报 `NETSDK1100`

WPF 项目只能在 Windows 上构建。非 Windows 环境加 `-p:EnableWindowsTargeting=true` 只能编译，不能运行。

### 单文件版启动崩溃

不要对 WPF 使用 `PublishTrimmed=true`。单文件可以，裁剪不行。

### Release 里的 exe 被杀毒软件误报

未签名的单文件 exe 容易触发启发式误报。可以：

- 使用代码签名证书；
- 发布 framework-dependent 版本；
- 在 Release 说明里提供源码构建方式与 SHA256 校验。

---

## 其他

### 可以商用吗

可以。项目使用 [MIT License](https://github.com/Fluctuatehueas/AudioSpecturmLab/blob/main/LICENSE)，允许商用、修改、再分发，只需保留版权声明。

### 怎么贡献

欢迎 Issue 和 Pull Request。提交前请确认 `dotnet build AudioWPFDemo.slnx -c Release` 通过；改 DSP 公式或预设时，同步更新 `Docs/` 并重跑 `Tests/verify_*.py`。

### 为什么默认采样率不是 44.1 kHz

高频带只到 8 kHz，24 kHz 采样已经足够（奈奎斯特 12 kHz）。降采样能省一半以上算力，且 48 kHz → 24 kHz 是整数倍二取一，不引入插值误差。

---

## 还没找到答案？

- 先看 [架构与数据流](架构与数据流) 和 [参数与调音](参数与调音)
- 再查仓库里的 [`Docs/`](https://github.com/Fluctuatehueas/AudioSpecturmLab/tree/main/WallPaperAudioProcessing/Docs)
- 还不行就到 [Issues](https://github.com/Fluctuatehueas/AudioSpecturmLab/issues) 提问
