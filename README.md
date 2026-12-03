# Audio Spectrum Lab

**音频频域分析与律动可视化实验台 · 附带一个可复用的音频分析类库**

[English](README.en.md) · [Wiki](https://github.com/Fluctuatehueas/AudioSpecturmLab/wiki) · [类库文档](WallPaperAudioProcessing/Docs/README.md) · [发布说明](PUBLISHING.md)

![.NET](https://img.shields.io/badge/.NET-10.0-512BD4)
![Platform](https://img.shields.io/badge/platform-Windows-0078D4)
![License](https://img.shields.io/badge/license-MIT-green)

---

## 这是什么

Audio Spectrum Lab 是一个 Windows 桌面演示程序：把音频文件离线分析成频谱与特征轨道，再用直方图、数据卡片和“律动盘”把分析结果实时呈现出来。

![Audio Spectrum Lab 主界面](docs/images/screenshot.png)

<img src="docs/images/motion.gif" width="720" alt="律动预览：频谱柱与三轴运动">

它由两部分组成：

- **`AudioWPFDemo`**：WPF 演示窗体。拖入音频即可播放、查看频谱柱状图、频带统计、实时遥测，并预览缩放 / 位移 / 旋转三轴律动。
- **`WallPaperAudioProcessing`**：与界面解耦的音频分析类库。负责解码、分帧、加窗、FFT、频带分箱、包络平滑、分位数归一化，以及特征值到画面运动的映射。

分析是**离线**完成的：文件加载后一次性算出整条特征轨道，播放时只按时间插值取样，因此渲染循环里没有 FFT、没有分配，适合 60 fps 的壁纸或可视化场景。

```mermaid
flowchart LR
    A[音频文件] --> B[解码 / 下混]
    B --> C[分帧 + 加窗]
    C --> D[FFT + 幅度谱]
    D --> E[对数频带分箱]
    E --> F[包络平滑]
    F --> G[分位数归一化]
    G --> H[FeatureTrack]
    G --> I[AudioBarData]
    H --> J[TransformMapper<br/>缩放 / 位移 / 旋转]
    I --> K[频谱柱状图]
```

---

## 功能特性

**演示程序**

- 频谱直方图支持**垂直、水平、圆环**三种绘制模式。
- 频带可选 **3 / 6 / 8 / 16 带**，也可以输入 **3–64** 的自定义柱数；频带按对数（几何）划分。
- 窗长可切换 **1024 / 2048 / 4096**，包络预设可在缩放、位移、旋转三套时间常数之间切换。
- 播放、暂停、停止、拖动进度；视觉刷新由独立时钟驱动，不依赖音频解码器是否正常。
- 文件信息卡：时长、采样率、声道、位深、峰值、RMS、峰值因子、分析参数。
- 频带统计表：每根柱子的当前电平、最大值、均值、P95 与稳定性标记。
- 实时遥测：主导频带、平均能量、瞬时峰值、当前分析帧。
- “律动盘”：把三轴映射结果直接作用到预览图上，可单独观察缩放、位移、旋转。
- 支持拖放音频文件；内置 **OGG → WAV** 转换（NVorbis），解决 OGG 不能直接分析的问题。

**类库**

- `AudioProcessor` 一门面搞定：解码、信息统计、频谱分析、特征提取、数据包、三轴映射。
- `AudioAnalysisBundle` 一次调用产出界面所需的全部数据。
- `AudioBarData.GetInterpolatedFrame(seconds, buffer)` 在渲染循环中**零分配**取柱高。
- 不可变轨道对象，可跨线程读取；映射器无跨帧状态，拖动进度条跳转不会出错。
- `net10.0` 类库，核心链路不依赖 WPF；WAV / MP3 / AIFF 有平台无关解码，其他格式在 Windows 上由 Media Foundation 兜底。

---

## 快速开始

### 方式一：直接下载

到 [Releases](https://github.com/Fluctuatehueas/AudioSpecturmLab/releases) 下载对应压缩包：

- `*-win-x64-self-contained.zip`：自带 .NET 运行时，解压后直接运行 `AudioSpectrumLab.exe`，体积较大。
- `*-win-x64-framework-dependent.zip`：体积小，但需要先安装 [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)。

> 程序未做代码签名，Windows SmartScreen 可能提示“已保护你的电脑”。选择“更多信息 → 仍要运行”即可。

### 方式二：从源码构建

环境要求：

- Windows 10 / 11
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- Visual Studio 2022 17.14+、Rider 或 VS Code（可选）

```bash
git clone https://github.com/Fluctuatehueas/AudioSpecturmLab.git
cd AudioSpecturmLab

dotnet restore
dotnet run --project AudioWPFDemo/AudioDemo.WPF.csproj -c Release
```

使用 Visual Studio 时，直接打开 `AudioWPFDemo.slnx`，把 `AudioDemo.WPF` 设为启动项目后运行。

### 第一次使用

1. 点击“选择音频”，或把音频文件直接拖进窗口。
2. 等待分析完成（解码 → 分帧 → FFT → 频带统计）。
3. 用顶部的“垂直 / 水平 / 圆环”切换绘制方式。
4. 在右侧调整频带数、窗长与包络预设，观察柱子与数据卡片的变化。
5. 点击播放，查看实时频谱与“律动盘”的三轴运动。

支持的格式：

| 平台 | 格式 |
| --- | --- |
| 所有平台（类库） | WAV、MP3、AIFF / AIF |
| Windows（Media Foundation 兜底） | M4A、WMA、FLAC 等系统解码器支持的格式 |
| 演示程序内置转换 | OGG / OGA（先转成 WAV 再分析） |

---

## 构建与发布

```bat
rem 调试构建
dotnet build AudioWPFDemo.slnx -c Debug

rem 发布：自包含单文件（推荐给最终用户）
dotnet publish AudioWPFDemo/AudioDemo.WPF.csproj -c Release -r win-x64 ^
  --self-contained true ^
  -p:PublishSingleFile=true ^
  -p:IncludeNativeLibrariesForSelfExtract=true ^
  -o artifacts/win-x64-self-contained

rem 发布：依赖 .NET 运行时（体积小）
dotnet publish AudioWPFDemo/AudioDemo.WPF.csproj -c Release -r win-x64 ^
  --self-contained false ^
  -p:PublishSingleFile=true ^
  -o artifacts/win-x64-framework-dependent
```

也可以直接运行打包脚本，一次生成两个 zip 与校验和：

```bat
scripts\publish-release.cmd 1.0.0
```

生成的文件位于 `artifacts/release/`。如何上传到 GitHub Release、如何发布 Wiki，见 [PUBLISHING.md](PUBLISHING.md)。

---

## 项目结构

```
AudioSpecturmLab/
├─ AudioWPFDemo/                 WPF 演示程序
│  ├─ Controls/                  频谱柱状图、能量直方图控件
│  ├─ Services/                  OGG → WAV 转换
│  ├─ Themes/                    浅色主题与图表样式
│  └─ ViewModels/                主视图模型、律动预览
├─ WallPaperAudioProcessing/     可复用音频分析类库
│  ├─ Core/                      解码、频谱分析、特征提取、DSP 原子组件
│  ├─ Engine/                    AudioProcessor 门面与控制台报告
│  ├─ Model/                     不可变数据结构与参数
│  ├─ Docs/                      术语、公式、调参与 WPF 集成文档
│  └─ Tests/                     numpy 公式对拍脚本
├─ wiki/                         GitHub Wiki 页面源文件
├─ scripts/                      发布与 Wiki 同步脚本
├─ PUBLISHING.md                 GitHub 推送、Wiki、Release 操作指南
└─ LICENSE                       MIT
```

依赖方向：`AudioWPFDemo → WallPaperAudioProcessing`；类库内部为 `Engine → Core → Model`，`Model` 不依赖任何上层或第三方库。

---

## 类库用法

```csharp
using WallPaperAudioProcessing.Engine;
using WallPaperAudioProcessing.Model.Analysis;
using WallPaperAudioProcessing.Model.Options;

using var processor = new AudioProcessor();

// 一次调用：解码 + 信息 + 频谱 + 特征 + 直方图数据
var bundle = processor.CreateBundle(path, new SpectrumAnalysisOptions
{
    WindowSizePreset = FftWindowSize.Size2048,
    Bands = BandPreset.SixteenBand,
});

processor.PrintBundleInfo(bundle);   // 调参时核对这一份输出

// 渲染循环里每帧调用，零分配
var buffer = new float[bundle.Bars.BandCount];
bundle.Bars.GetInterpolatedFrame(playbackSeconds, buffer);

// 三轴律动：用三带特征轨道创建映射器
var mapper = processor.CreateTransformMapper(bundle.Features);
VisualTransform t = mapper.Map(playbackSeconds);
// t.Scale / t.OffsetX / t.OffsetY / t.RotationDegrees
```

更完整的 API、参数选择与 WPF 接线方式，见：

- [类库 README](WallPaperAudioProcessing/README.md)
- [学习资料索引](WallPaperAudioProcessing/Docs/README.md)
- [Wiki：类库 API 指南](https://github.com/Fluctuatehueas/AudioSpecturmLab/wiki/类库-API-指南)

---

## 验证

`WallPaperAudioProcessing/Tests/` 下有五个 Python 脚本，用 numpy 独立复现核心公式，与文档结论逐条对拍（共 200 项）：

```bash
python3 WallPaperAudioProcessing/Tests/verify_formulas.py
python3 WallPaperAudioProcessing/Tests/verify_presets.py
python3 WallPaperAudioProcessing/Tests/verify_envelope.py
python3 WallPaperAudioProcessing/Tests/verify_bundle.py
python3 WallPaperAudioProcessing/Tests/verify_transform.py
```

它们验证的是公式与预设值，不是 C# 实现本身；修改参数后重跑，可以确认文档和实现没有跑偏。

---

## 已知约束

- 整份 PCM 一次性读入内存。40 分钟 44.1 kHz 立体声约 800 MB，长音频需要改成流式。
- 频谱结果同样全量驻留内存；三分钟、24 kHz、窗长 512 约 35 MB。
- 类库不内置重采样。48 kHz 素材建议先降到 24 kHz 再分析，或改用更大的窗长。
- 演示程序是 Windows WPF 应用；类库核心跨平台，但完整格式支持依赖 Windows Media Foundation。
- `WinAPI/` 中的 MCI 与高精度计时尚未接入，是为播放进度对齐预留的。

---

## 路线图

- [ ] 发布 NuGet 包，支持 `dotnet add package`
- [ ] 长音频流式分析，降低内存占用
- [ ] 内置重采样与更多窗函数预设
- [ ] 更多可视化布局与导出选项

---

## 贡献

欢迎提交 Issue 和 Pull Request。提交前请确保：

1. `dotnet build AudioWPFDemo.slnx -c Release` 通过。
2. 修改 DSP 公式或预设时，同步更新 `WallPaperAudioProcessing/Docs/` 并重跑 `Tests/` 下的脚本。
3. 不要提交 `bin/`、`obj/`、`.vs/`、`.commonharness/` 等本机文件。

## 许可证

本项目使用 [MIT License](LICENSE)。Copyright (c) 2026 Fluctuatehueas.
