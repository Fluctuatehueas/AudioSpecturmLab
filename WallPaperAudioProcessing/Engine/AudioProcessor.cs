using WallPaperAudioProcessing.Core;
using WallPaperAudioProcessing.Core.Dsp;
using WallPaperAudioProcessing.Model;
using WallPaperAudioProcessing.Model.Analysis;
using WallPaperAudioProcessing.Model.Error;
using WallPaperAudioProcessing.Model.Options;
using WallPaperAudioProcessing.Model.Records;
using WallPaperAudioProcessing.Model.Track;
using WallPaperAudioProcessing.Playback;

namespace WallPaperAudioProcessing.Engine;

/// <summary>
/// 面向使用者的门面。壁纸项目里只该 new 这一个类，其余都在内部。
///
/// <para>
/// 设计意图：把「初始化一个单例、记得调 Shutdown、别忘了设置输出编码」
/// 这些琐碎动作收敛到一个对象上，调用方写三行就能跑：
/// <code>
/// using var processor = new AudioProcessor();
/// var analysis = processor.Analyze(@"D:\music\test.mp3");
/// processor.PrintInfo(analysis.Info);
/// </code>
/// </para>
///
/// <para>
/// 除了离线分析，本门面还负责「当前音频」的播放与律动会话：
/// <c>Open</c> 只构建律动包并切换 Core 的当前会话；<see cref="Play"/> /
/// <see cref="Pause"/> / <see cref="Stop"/> / <see cref="Seek"/> 控制播放；
/// 渲染循环每帧调用 <see cref="Update"/>，由 Core 轮询播放位置并推进律动事件。
/// 律动消费端通过 <see cref="RhythmSource"/> 或 <c>RhythmBehaviour</c> 的无参构造接入，
/// 换歌时不需要重新订阅。
/// </para>
///
/// <para>
/// 线程约定：
/// 每个实例都共享同一个底层引擎单例（<see cref="AudioProcessCore.Instance"/>），
/// 因此可以放心地在多个线程里各建一个实例，但 <see cref="Dispose"/> 会关掉整个引擎 ——
/// 也就是说「谁先 Dispose，后面的人全部失效」。实际项目里请把它当成宿主级别的单例使用，
/// 不要每个控件 new 一个。
/// Analyza/Load 本身可并发调用；打印方法不是线程安全的（会往同一个 TextWriter 写）。
/// 播放/律动这一组有状态 API 内部做了串行化，但建议只有宿主渲染线程调用
/// <see cref="Update"/>，播放控制仍由 UI 线程发起。
/// </para>
/// </summary>
public sealed partial class AudioProcessor : IDisposable
{
    private readonly AudioProcessCore _core;
    private bool _disposed;
    /// <summary>底层引擎是否处于可用状态。</summary>
    public bool IsReady => !_disposed && _core.IsInitialized;


    /// <summary>
    /// 创建门面并立即初始化引擎，使用默认的 Windows MCI 播放后端。
    ///
    /// <para>
    /// 初始化没有失败路径（当前阶段只是置标志），所以构造函数不抛异常；
    /// 一旦初始化里出现需要调用方处理的前提条件，就改成显式的 Initialize 方法。
    /// </para>
    /// </summary>
    public AudioProcessor()
    {
        _core = AudioProcessCore.Instance;
        _core.Initialize();
    }

    /// <summary>
    /// 创建门面并注入自定义播放后端（假播放器、WASAPI、跨平台后端等）。
    ///
    /// <para>
    /// 默认后端是 Windows MCI，支持 wav / mp3 这类系统编解码器认识的格式。
    /// ⚠ 播放后端和 Core 一样是进程级共享的：后传入的实例会替换并释放旧实例，
    /// 所有权随之转交 Core，不要再自行 Dispose。
    /// </para>
    /// </summary>
    /// <param name="playback">播放后端；不能为 null。</param>
    /// <exception cref="ArgumentNullException"><paramref name="playback"/> 为 null。</exception>
    public AudioProcessor(IAudioPlayback playback)
        : this()
    {
        ArgumentNullException.ThrowIfNull(playback);
        _core.SetPlayback(playback);
    }

    #region 输入音频文件API


    /// <summary>
    /// 读取一个音频文件，返回样本 + 信息。
    ///
    /// <para>
    /// 这是主入口。单声道与双声道在内部已经统一成交错浮点数组，
    /// 调用方通过 <see cref="AudioClip.IsMono"/> / <see cref="AudioClip.IsStereo"/>
    /// 判断后再决定要不要下混。
    /// </para>
    /// </summary>
    /// <param name="filePath">音频文件路径，支持 wav / mp3 / aiff，Windows 上还支持系统解码器能认的格式。</param>
    /// <exception cref="AudioLoadException">文件读不了或解不开。</exception>
    /// <exception cref="ObjectDisposedException">门面已经 Dispose。</exception>
    public AudioAnalysis Analyze(string filePath)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _core.Analyze(filePath);
    }

    /// <summary>
    /// 只要解码后的样本，不要信息统计。少做一次全量扫描。
    /// </summary>
    /// <param name="filePath">音频文件路径。</param>
    public AudioClip Load(string filePath)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _core.Load(filePath);
    }

    /// <summary>
    /// 只要信息统计。内部仍然解码一次，因为电平统计离不开样本。
    /// </summary>
    /// <param name="filePath">音频文件路径。</param>
    public AudioFileInfo Inspect(string filePath)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _core.Inspect(filePath);
    }
    /// <summary>
    /// 把音频详情打印到控制台。
    ///
    /// <para>
    /// 中文控制台有个老问题：Windows 默认代码页不是 UTF-8 时中文会显示成乱码。
    /// 库这边不去改全局的 <c>Console.OutputEncoding</c>（那是宿主的责任，
    /// 库擅自改会有副作用），你在 Program.Main 里自己加一行即可：
    /// <code>Console.OutputEncoding = System.Text.Encoding.UTF8;</code>
    /// </para>
    /// </summary>
    /// <param name="info">要打印的信息快照。</param>
    /// <param name="writer">
    /// 输出目标。默认写控制台；测试时可以传 <see cref="StringWriter"/> 之类的替代。
    /// </param>
    public void PrintInfo(AudioFileInfo info, TextWriter? writer = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(info);

        AudioConsoleReporter.Print(info, writer ?? Console.Out);
    }

    /// <summary>
    /// 一步到位：读文件、统计、打印，返回分析结果。
    ///
    /// <para>
    /// 调试期最顺手的入口。省掉一次手写三行的力气，但行为上等价于
    /// <c>Analyze</c> + <c>PrintInfo</c>，没有隐藏的额外工作。
    /// </para>
    /// </summary>
    /// <param name="filePath">音频文件路径。</param>
    /// <param name="writer">输出目标，默认控制台。</param>
    public AudioAnalysis AnalyzeAndPrint(string filePath, TextWriter? writer = null)
    {
        AudioAnalysis analysis = Analyze(filePath);
        PrintInfo(analysis.Info, writer);
        return analysis;
    }
    #endregion
    #region 频谱分析API

    /// <summary>
    /// 读取文件并做频谱分析，返回可按帧查询的频谱轨道。
    ///
    /// <para>
    /// 这是 DSP 阶段的主入口。默认参数针对 24 kHz 采样优化：
    /// 窗长 512、帧移 256（帧率 93.75 Hz）、频带 20/250/2000/8000 Hz。
    /// </para>
    ///
    /// <para>
    /// ⚠ 源文件采样率会直接影响分辨率。如果素材是 48 kHz 而直接用默认参数，
    /// Δf 会变成 93.75 Hz，低频带只剩 2~3 个 bin。建议先降到 24 kHz 再分析，
    /// 详见 Docs/FramingAndWindows.md。
    /// </para>
    /// </summary>
    /// <param name="filePath">音频文件路径。</param>
    /// <param name="options">分析参数。传 null 用默认值。</param>
    /// <exception cref="AudioLoadException">文件读不了或解不开。</exception>
    /// <exception cref="ArgumentException">参数非法或音频过短。</exception>
    public SpectrumTrack AnalyzeSpectrum(string filePath, SpectrumAnalysisOptions? options = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _core.AnalyzeSpectrum(filePath, options);
    }

    /// <summary>
    /// 对已经解码的样本做频谱分析。适合「已经 Load 过、不想再解一次」的场景。
    /// </summary>
    /// <param name="clip">已解码的音频样本。</param>
    /// <param name="options">分析参数。传 null 用默认值。</param>
    public SpectrumTrack AnalyzeSpectrum(AudioClip clip, SpectrumAnalysisOptions? options = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _core.AnalyzeSpectrum(clip, options);
    }

    /// <summary>
    /// 读取文件并一步到位产出可直接驱动视觉的特征。
    ///
    /// <para>
    /// 内部做完整链路：解码 → 分帧 → 加窗 → FFT → 频带分箱 → 包络平滑 → 分位数归一化。
    /// 默认平滑参数是缩放轴的（30/250 ms），归一化是 95 分位数。
    /// </para>
    /// </summary>
    /// <param name="filePath">音频文件路径。</param>
    /// <param name="spectrumOptions">频谱参数。传 null 用默认值。</param>
    /// <param name="envelopeOptions">平滑参数。传 null 用缩放轴默认值。</param>
    /// <param name="normalizationOptions">归一化参数。传 null 用 95 分位数。</param>
    /// <exception cref="AudioLoadException">文件读不了或解不开。</exception>
    /// <exception cref="ArgumentException">参数非法或音频过短。</exception>
    public FeatureTrack ExtractFeatures(
        string filePath,
        SpectrumAnalysisOptions? spectrumOptions = null,
        EnvelopeOptions? envelopeOptions = null,
        NormalizationOptions? normalizationOptions = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _core.ExtractFeatures(filePath, spectrumOptions, envelopeOptions, normalizationOptions);
    }

    /// <summary>
    /// 从已算好的频谱提取特征。
    ///
    /// <para>
    /// 🎯 三轴需要不同时间常数时的正确用法：<b>算一次频谱，调三次本方法</b>。
    /// 平滑和归一化只要几毫秒，而频谱分析是几十到几百毫秒 ——
    /// 别为了换个包络参数重算三遍 FFT。
    /// </para>
    ///
    /// <code>
    /// var spectrum = processor.AnalyzeSpectrum(path);
    /// var scale    = processor.ExtractFeatures(spectrum, EnvelopeOptions.ForScale);
    /// var offset   = processor.ExtractFeatures(spectrum, EnvelopeOptions.ForOffset);
    /// var rotation = processor.ExtractFeatures(spectrum, EnvelopeOptions.ForRotation);
    /// </code>
    /// </summary>
    /// <param name="spectrum">已完成的频谱分析结果。</param>
    /// <param name="envelopeOptions">平滑参数。传 null 用缩放轴默认值。</param>
    /// <param name="normalizationOptions">归一化参数。传 null 用 95 分位数。</param>
    public FeatureTrack ExtractFeatures(
        SpectrumTrack spectrum,
        EnvelopeOptions? envelopeOptions = null,
        NormalizationOptions? normalizationOptions = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _core.ExtractFeatures(spectrum, envelopeOptions, normalizationOptions);
    }

    /// <summary>
    /// 🎯 <b>一键产出完整数据包</b>：音频解析 + 频谱 + 特征 + 直方图数据。
    ///
    /// <para>
    /// 这是给「做界面」准备的入口。包里带着 <see cref="AudioBarData"/>，
    /// 它的 <c>GetInterpolatedFrame(seconds, buffer)</c> 可以直接驱动 WPF 的柱状图，
    /// 每帧零分配。
    /// </para>
    ///
    /// <code>
    /// var bundle = processor.CreateBundle(path, new SpectrumAnalysisOptions
    /// {
    ///     WindowSizePreset = FftWindowSize.Size2048,
    ///     Bands = BandPreset.SixteenBand,
    /// });
    ///
    /// processor.PrintBundleInfo(bundle);
    ///
    /// // 渲染循环里
    /// var buffer = new float[bundle.Bars.BandCount];
    /// bundle.Bars.GetInterpolatedFrame(playbackSeconds, buffer);
    /// </code>
    /// </summary>
    /// <param name="filePath">音频文件路径。</param>
    /// <param name="spectrumOptions">频谱参数。传 null 用默认值（三带）。画柱子建议传十六带 + 窗长 2048。</param>
    /// <param name="envelopeOptions">平滑参数。传 null 用缩放轴默认值（30/250 ms）。</param>
    /// <param name="normalizationOptions">归一化参数。传 null 用 95 分位数。</param>
    /// <exception cref="AudioLoadException">文件读不了或解不开。</exception>
    /// <exception cref="ArgumentException">参数非法或音频过短。</exception>
    public AudioAnalysisBundle CreateBundle(
        string filePath,
        SpectrumAnalysisOptions? spectrumOptions = null,
        EnvelopeOptions? envelopeOptions = null,
        NormalizationOptions? normalizationOptions = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _core.CreateBundle(filePath, spectrumOptions, envelopeOptions, normalizationOptions);
    }

    /// <summary>
    /// 从已解码的样本产出数据包，不重复读文件。要试多套参数时用。
    /// </summary>
    /// <param name="clip">已解码的音频样本。</param>
    /// <param name="filePath">来源文件路径。</param>
    /// <param name="spectrumOptions">频谱参数。传 null 用默认值。</param>
    /// <param name="envelopeOptions">平滑参数。传 null 用缩放轴默认值。</param>
    /// <param name="normalizationOptions">归一化参数。传 null 用 95 分位数。</param>
    public AudioAnalysisBundle CreateBundle(
        AudioClip clip,
        string filePath,
        SpectrumAnalysisOptions? spectrumOptions = null,
        EnvelopeOptions? envelopeOptions = null,
        NormalizationOptions? normalizationOptions = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _core.CreateBundle(clip, filePath, spectrumOptions, envelopeOptions, normalizationOptions);
    }

    /// <summary>
    /// 打印数据包的完整摘要：文件信息、频谱参数、特征参数、每根柱子的统计。
    ///
    /// <para>
    /// 一次把「界面要显示的东西」和「调参要核对的东西」都打出来。
    /// 柱子那份表格里会标出 bin 数不足的项 —— 那些柱子在视觉上必然抖动。
    /// </para>
    /// </summary>
    /// <param name="bundle">数据包。</param>
    /// <param name="writer">输出目标，默认控制台。</param>
    public void PrintBundleInfo(AudioAnalysisBundle bundle, TextWriter? writer = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(bundle);

        AudioConsoleReporter.PrintBundleInfo(bundle, writer ?? Console.Out);
    }

    /// <summary>
    /// 🎯 <b>创建三轴映射器</b>：把特征轨道变成每帧的缩放 / 位移 / 旋转。
    ///
    /// <para>
    /// 这是整条链路的最后一段。返回的映射器要在渲染循环<b>外层</b>创建一次，
    /// 之后每帧调 <c>Map(seconds)</c>。
    /// </para>
    ///
    /// <code>
    /// var mapper = processor.CreateTransformMapper(bundle.Features);
    ///
    /// void OnRendering(object? s, EventArgs e)
    /// {
    ///     var t = mapper.Map(playbackSeconds);
    ///     // t.Scale / t.OffsetX / t.OffsetY / t.RotationDegrees
    /// }
    /// </code>
    ///
    /// <para>
    /// ⚠ 相机律动请用三带轨道（默认参数）。如果拿十六带轨道的 Features 来建映射器，
    /// 记住默认索引 0/1/2 在十六带下<b>全是低频</b>，三个轴会同步抽搐 ——
    /// 这不会报错（0/1/2 在 16 带下都合法），只会在
    /// <see cref="PrintTransformInfo"/> 的统计里表现为三个轴的均值一起涨落。
    /// 要么改成 <see cref="TransformMappingOptions.ForBandCount"/>，要么单独做一次三带分析。
    /// </para>
    /// </summary>
    /// <param name="track">已归一化的特征轨道，通常来自 <c>bundle.Features</c>。</param>
    /// <param name="options">映射配置。传 null 用默认三带配置。</param>
    /// <exception cref="ArgumentException">配置非法或频带数与配置不匹配。</exception>
    public TransformMapper CreateTransformMapper(
        FeatureTrack track,
        TransformMappingOptions? options = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return new TransformMapper(track, options);
    }

    /// <summary>
    /// 打印三轴映射的配置与实际输出统计。
    ///
    /// <para>
    /// 这是调映射参数时唯一该看的输出。会打出每个轴的幅度、实际最小值/最大值/均值，
    /// 以及「有多少帧贴着极限」—— 比例太高说明幅度不够或参考速率太低；
    /// 完全不动的轴会被直接标出来。
    /// </para>
    /// </summary>
    /// <param name="mapper">映射器。</param>
    /// <param name="writer">输出目标，默认控制台。</param>
    public void PrintTransformInfo(TransformMapper mapper, TextWriter? writer = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(mapper);

        AudioConsoleReporter.PrintTransformInfo(mapper, writer ?? Console.Out);
    }

    /// <summary>
    /// 打印特征轨道的参数与分布统计。
    ///
    /// <para>
    /// 这一步能直接回答「归一化调得对不对」：看各带的 P95 和归一化后的分布 ——
    /// 如果有超过 30% 的帧值在 0.9 以上说明太松，超过 50% 在 0.1 以下说明太紧。
    /// </para>
    /// </summary>
    /// <param name="track">特征轨道。</param>
    /// <param name="writer">输出目标，默认控制台。</param>
    public void PrintFeatureInfo(FeatureTrack track, TextWriter? writer = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(track);

        AudioConsoleReporter.PrintFeatureInfo(track, writer ?? Console.Out);
    }

    /// <summary>
    /// 打印频谱分析结果的参数摘要与频带覆盖情况。
    ///
    /// <para>
    /// 这一步值得单独看一眼：<see cref="FrequencyBand.CoveredLowHertz"/> 和
    /// <see cref="FrequencyBand.LowHertz"/> 的差距能直接告诉你「这个窗长够不够用」。
    /// 低频带名义 20 Hz 但实际从 47 Hz 才开始，说明 20~47 Hz 这一段完全没被测到。
    /// </para>
    /// </summary>
    /// <param name="track">频谱分析结果。</param>
    /// <param name="writer">输出目标，默认控制台。</param>
    public void PrintSpectrumInfo(SpectrumTrack track, TextWriter? writer = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(track);

        AudioConsoleReporter.PrintSpectrumInfo(track, writer ?? Console.Out);
    }
    #endregion

   

   

    /// <summary>
    /// 关闭底层引擎。
    ///
    /// <para>
    /// 因为是共享单例，Dispose 后同进程内其他 AudioProcessor 实例会一起失效。
    /// 宿主程序退出时调一次即可；中途反复 Dispose 无害（幂等）。
    /// </para>
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _core.Shutdown();
        _disposed = true;
    }
}
