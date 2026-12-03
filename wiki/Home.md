# Audio Spectrum Lab Wiki

欢迎来到 **Audio Spectrum Lab** 的使用手册。

这个项目把音频文件离线分析成频谱与特征轨道，再用 WPF 界面把结果画出来：频谱柱状图、频带统计、实时遥测，以及由低频 / 中频 / 高频分别驱动的缩放、位移、旋转“律动”。

> 仓库主页：[Fluctuatehueas/AudioSpecturmLab](https://github.com/Fluctuatehueas/AudioSpecturmLab)
> 公式、术语与调参原理：见仓库内 [`WallPaperAudioProcessing/Docs`](https://github.com/Fluctuatehueas/AudioSpecturmLab/tree/main/WallPaperAudioProcessing/Docs)

---

## 5 分钟路线

1. **[快速开始](快速开始)**：下载或构建程序，加载第一段音频。
2. **[架构与数据流](架构与数据流)**：弄清楚一次分析到底做了什么。
3. **[类库 API 指南](类库-API-指南)**：在自己的项目里调用 `AudioProcessor`。
4. **[参数与调音](参数与调音)**：让柱子稳、让律动不机械。
5. **[WPF 集成](WPF-集成)**：把 `AudioBarData` 接到渲染循环。
6. **[构建与发布](构建与发布)**：打包 exe 并上传 GitHub Release。
7. **[FAQ](FAQ)**：遇到问题时先查这里。

---

## 功能一览

| 模块 | 能力 |
| --- | --- |
| 频谱直方图 | 垂直 / 水平 / 圆环三种绘制；3 / 6 / 8 / 16 带或 3–64 自定义 |
| 分析参数 | 窗长 1024 / 2048 / 4096；Hann 窗；50% 重叠；对数频带 |
| 特征处理 | 非对称包络平滑（attack / release）、95 分位数归一化、静音门限 |
| 三轴律动 | 缩放 ← 低频、位移 ← 中频变化率、旋转 ← 高频；每轴独立时间常数 |
| 数据展示 | 文件信息、分析参数、频带统计、实时遥测、律动盘 |
| 文件支持 | WAV / MP3 / AIFF；Windows 上额外支持 M4A / WMA / FLAC；OGG 可转 WAV |
| 类库 | 解码、频谱、特征、数据包、三轴映射，全部与 WPF 解耦 |

---

## 架构一图

```mermaid
flowchart TB
    subgraph App[AudioWPFDemo · WPF]
        UI[MainWindow / XAML]
        VM[MainViewModel]
        Chart[AudioBarChart]
        Rhythm[RhythmViewModel]
    end

    subgraph Lib[WallPaperAudioProcessing · net10.0]
        Facade[AudioProcessor]
        Core[Core：解码 / 频谱 / 特征]
        Model[Model：不可变数据与参数]
    end

    UI --> VM
    VM --> Facade
    VM --> Chart
    VM --> Rhythm
    Facade --> Core
    Core --> Model
    Chart --> Model
    Rhythm --> Model
```

更细的说明见 **[架构与数据流](架构与数据流)**。

---

## 仓库导航

| 位置 | 内容 |
| --- | --- |
| [`AudioWPFDemo/`](https://github.com/Fluctuatehueas/AudioSpecturmLab/tree/main/AudioWPFDemo) | WPF 演示程序 |
| [`WallPaperAudioProcessing/`](https://github.com/Fluctuatehueas/AudioSpecturmLab/tree/main/WallPaperAudioProcessing) | 可复用音频分析类库 |
| [`WallPaperAudioProcessing/Docs/`](https://github.com/Fluctuatehueas/AudioSpecturmLab/tree/main/WallPaperAudioProcessing/Docs) | 术语、公式、调参、WPF 集成文档 |
| [`WallPaperAudioProcessing/Tests/`](https://github.com/Fluctuatehueas/AudioSpecturmLab/tree/main/WallPaperAudioProcessing/Tests) | numpy 公式对拍脚本 |
| [`wiki/`](https://github.com/Fluctuatehueas/AudioSpecturmLab/tree/main/wiki) | 本 Wiki 的源文件 |
| [`PUBLISHING.md`](https://github.com/Fluctuatehueas/AudioSpecturmLab/blob/main/PUBLISHING.md) | 推送、Wiki、Release 操作指南 |

---

## 环境要求

- Windows 10 / 11（演示程序）
- .NET 10 SDK（从源码构建）
- .NET 10 Desktop Runtime（运行依赖运行时的发布包）
- Python 3 + numpy（可选，仅用于跑公式验证脚本）

---

## 许可证

[MIT License](https://github.com/Fluctuatehueas/AudioSpecturmLab/blob/main/LICENSE)。Copyright (c) 2026 Fluctuatehueas.
