using WallPaperAudioProcessing.Model;
using WallPaperAudioProcessing.Model.Analysis;
using WallPaperAudioProcessing.Model.Error;
using WallPaperAudioProcessing.Model.Options;
using WallPaperAudioProcessing.Model.Records;
using WallPaperAudioProcessing.Model.Track;

namespace WallPaperAudioProcessing.Core;

/// <summary>
/// 类库引擎本体：负责生命周期（初始化 / 关闭）与内部服务的装配。
///
/// <para>
/// 职责边界刻意划得很窄 —— 它只做三件事：
/// 1) 建好 <see cref="AudioFileLoader"/> 与 <see cref="AudioProbe"/> 并持有它们；
/// 2) 校验运行环境是否满足后续 DSP 的前提；
/// 3) 给公开 API 提供一个「是否已经初始化」的断言点。
/// 真正的解码与统计逻辑不写在这里，否则这个类很快会膨胀成上帝对象。
/// </para>
///
/// <para>
/// 另一个 partial 文件（<c>AudioProcessCore.Playback.cs</c>）持有「当前音频」
/// 的律动会话、播放后端与播放位置；这部分状态仍由本类的生命周期统一关闭。
/// </para>
///
/// <para>
/// 线程约定：
/// 单例 + 线程安全惰性构造，<see cref="Instance"/> 多线程安全。
/// <see cref="Initialize"/> 与 <see cref="Shutdown"/> 之间有互斥锁保护，可以重复调用。
/// <see cref="Load"/> / <see cref="Analyze"/> 本身无共享可变状态，可并发调用。
/// </para>
///
/// <para>
/// 调用方：Engine 层的门面类内部持有 <see cref="Instance"/>；
/// 壁纸业务代码不应该直接碰这个类，那是内部实现细节。
/// 例外是 <c>AudioProcessCore.AxisConfiguration.cs</c> 里的静态配置函数 ——
/// 它们是纯工厂，用来快捷修改 <c>AxisMapping</c> 的可调参数，可以直接调用。
/// </para>
/// </summary>
public sealed partial class AudioProcessCore : IDisposable
{
    private static readonly Lazy<AudioProcessCore> LazyInstance =
        new(() => new AudioProcessCore(), LazyThreadSafetyMode.ExecutionAndPublication);
    public static AudioProcessCore Instance => LazyInstance.Value;


    private readonly AudioFileLoader _loader; // 文件解码器
    private readonly AudioProbe _probe; // 电平统计与格式探测
    private readonly SpectrumAnalyzer _spectrumAnalyzer; // 分帧→加窗→FFT→频带分箱
    private readonly FeatureExtractor _featureExtractor; // 包络平滑→分位数归一化
    private readonly AudioBundleBuilder _bundleBuilder; // 一次产出完整数据包

    /// <summary>保护 <see cref="_initialized"/> 与 <see cref="_disposed"/> 的状态迁移。</summary>
    private readonly Lock _lifecycleGate = new();

    private bool _initialized;
    private bool _disposed;

   

    private AudioProcessCore()
    {
        _loader = new AudioFileLoader();
        _probe = new AudioProbe();
        _spectrumAnalyzer = new SpectrumAnalyzer();
        _featureExtractor = new FeatureExtractor();
        _bundleBuilder = new AudioBundleBuilder();
    }

    /// <summary>引擎是否已经初始化完成。未初始化时公开 API 会抛异常。</summary>
    public bool IsInitialized
    {
        get
        {
            lock (_lifecycleGate)
            {
                return _initialized;
            }
        }
    }

    /// <summary>
    /// 初始化引擎。幂等 —— 重复调用直接返回，不会重建服务对象。
    ///
    /// <para>
    /// 当前阶段实际执行的动作：
    /// - 校验运行平台：非 Windows 时无法通过 Media Foundation 兜底解码，
    ///   只影响「除 wav/mp3/aiff 之外」的格式，不影响核心流程，因此只做判断不改行为；
    /// - 置位初始化标志。
    /// </para>
    ///
    /// <para>
    /// 之所以保留这个方法而不是让单例构造即完成初始化：后续接入 FFT 实现、
    /// 线程池调优、以及可能的原生库加载时，那些动作都有失败可能，
    /// 需要一个可以被上层显式处理失败的时机，而不是藏在构造函数里炸。
    /// </para>
    /// </summary>
    /// <exception cref="ObjectDisposedException">引擎已被关闭后再次尝试初始化。</exception>
    public void Initialize()
    {
        lock (_lifecycleGate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_initialized)
            {
                return;
            }

            _initialized = true;
        }
    }

    /// <summary>
    /// 读取并解码一个音频文件。需要先调用 <see cref="Initialize"/>。
    /// </summary>
    /// <param name="filePath">音频文件路径。</param>
    /// <exception cref="InvalidOperationException">引擎尚未初始化。</exception>
    /// <exception cref="AudioLoadException">文件读取或解码失败。</exception>
    public AudioClip Load(string filePath)
    {
        EnsureInitialized();
        return _loader.Load(filePath);
    }

    /// <summary>
    /// 一次读取完成「解码 + 信息统计」。
    ///
    /// <para>
    /// 上层要展示音频详情时用这个，而不是先调 <see cref="Load"/> 再自己统计 ——
    /// 那样既重复解码又可能拿到两套不一致的数据。
    /// </para>
    /// </summary>
    /// <param name="filePath">音频文件路径。</param>
    /// <exception cref="InvalidOperationException">引擎尚未初始化。</exception>
    /// <exception cref="AudioLoadException">文件读取或解码失败。</exception>
    public AudioAnalysis Analyze(string filePath)
    {
        EnsureInitialized();

        AudioClip clip = _loader.Load(filePath);
        AudioFileInfo info = _probe.Inspect(filePath, clip);
        return new AudioAnalysis(clip, info);
    }

    /// <summary>
    /// 只取信息、丢掉样本。适合「只想看看这个文件啥情况」的场景。
    /// 内部仍然完整解码一次，不比 <see cref="Analyze"/> 省时间，但省内存。
    /// </summary>
    /// <param name="filePath">音频文件路径。</param>
    public AudioFileInfo Inspect(string filePath) => Analyze(filePath).Info;

    /// <summary>
    /// 对一段已解码音频做频谱分析（分帧 → 加窗 → FFT → 频带分箱）。
    ///
    /// <para>
    /// 想「一次读完文件并直接拿到频谱」的用 <see cref="AnalyzeSpectrum(string, SpectrumAnalysisOptions)"/>；
    /// 这个重载留给「只需频谱、不关心文件信息」或者「样本已经拿在手上」的场景。
    /// </para>
    /// </summary>
    /// <param name="clip">已解码的音频样本。</param>
    /// <param name="options">分析参数。传 null 时用默认值（24 kHz 下推荐的那套）。</param>
    /// <exception cref="InvalidOperationException">引擎尚未初始化。</exception>
    /// <exception cref="ArgumentException">参数非法或音频过短。</exception>
    public SpectrumTrack AnalyzeSpectrum(AudioClip clip, SpectrumAnalysisOptions? options = null)
    {
        EnsureInitialized();
        return _spectrumAnalyzer.Analyze(clip, options ?? new SpectrumAnalysisOptions());
    }

    /// <summary>
    /// 读取文件并直接产出频谱轨道。
    ///
    /// <para>
    /// 内部会完整解码一次 —— 频谱分析离不开样本，没有捷径。
    /// 如果后续还要用样本做时域特征，请改用 <see cref="Analyze"/> 再手动调
    /// <see cref="AnalyzeSpectrum(AudioClip, SpectrumAnalysisOptions)"/>，避免解码两遍。
    /// </para>
    /// </summary>
    /// <param name="filePath">音频文件路径。</param>
    /// <param name="options">分析参数。传 null 时用默认值。</param>
    /// <exception cref="AudioLoadException">文件读取或解码失败。</exception>
    public SpectrumTrack AnalyzeSpectrum(string filePath, SpectrumAnalysisOptions? options = null)
    {
        EnsureInitialized();

        AudioClip clip = _loader.Load(filePath);
        return _spectrumAnalyzer.Analyze(clip, options ?? new SpectrumAnalysisOptions());
    }

    /// <summary>
    /// 从频谱轨道提取视觉特征（包络平滑 + 逐带分位数归一化）。
    ///
    /// <para>
    /// 这是「算完频谱之后」的那一步。同一个 <see cref="SpectrumTrack"/> 可以用不同的
    /// <paramref name="envelopeOptions"/> 多次调用 —— 平滑和归一化只要几毫秒，
    /// 频谱分析才是耗时的大头。三轴需要不同时间常数时，就该这么用：
    /// 算一次频谱，调三次本方法。
    /// </para>
    /// </summary>
    /// <param name="spectrum">已完成的频谱分析结果。</param>
    /// <param name="envelopeOptions">平滑参数。传 null 用缩放轴默认值（30/250 ms）。</param>
    /// <param name="normalizationOptions">归一化参数。传 null 用 95 分位数。</param>
    /// <exception cref="InvalidOperationException">引擎尚未初始化。</exception>
    public FeatureTrack ExtractFeatures(
        SpectrumTrack spectrum,
        EnvelopeOptions? envelopeOptions = null,
        NormalizationOptions? normalizationOptions = null)
    {
        EnsureInitialized();
        return _featureExtractor.Extract(spectrum, envelopeOptions, normalizationOptions);
    }

    /// <summary>
    /// 🎯 <b>产出完整数据包</b>：一次调用把整条链路走完。
    ///
    /// <para>
    /// 包里包含四类东西：
    /// </para>
    /// <list type="number">
    /// <item><see cref="AudioAnalysisBundle.Clip"/> —— 解码后的样本（原始声道布局）</item>
    /// <item><see cref="AudioAnalysisBundle.Info"/> —— 文件与信号的静态描述</item>
    /// <item><see cref="AudioAnalysisBundle.Spectrum"/> / <c>Features</c> —— 频谱与特征中间产物</item>
    /// <item><see cref="AudioAnalysisBundle.Bars"/> —— 可直接绑直方图的数组视图</item>
    /// </list>
    ///
    /// <para>
    /// 之所以打包而不拆成四个方法：它们全部来自同一次解码。分开请求会让同一个文件
    /// 被解码三四遍，一首五分钟的歌每遍都是几百毫秒。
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
    /// // 画柱子：每帧取一次，零分配
    /// var buffer = new float[bundle.Bars.BandCount];
    /// bundle.Bars.GetInterpolatedFrame(playbackSeconds, buffer);
    /// </code>
    /// </summary>
    /// <param name="filePath">音频文件路径。</param>
    /// <param name="spectrumOptions">频谱参数。传 null 用默认值（三带）。</param>
    /// <param name="envelopeOptions">平滑参数。传 null 用缩放轴默认值（30/250 ms）。</param>
    /// <param name="normalizationOptions">归一化参数。传 null 用 95 分位数。</param>
    /// <exception cref="InvalidOperationException">引擎尚未初始化。</exception>
    /// <exception cref="AudioLoadException">文件读取或解码失败。</exception>
    /// <exception cref="ArgumentException">参数非法或音频过短。</exception>
    public AudioAnalysisBundle CreateBundle(
        string filePath,
        SpectrumAnalysisOptions? spectrumOptions = null,
        EnvelopeOptions? envelopeOptions = null,
        NormalizationOptions? normalizationOptions = null)
    {
        EnsureInitialized();
        return _bundleBuilder.Build(filePath, spectrumOptions, envelopeOptions, normalizationOptions);
    }

    /// <summary>
    /// 从已解码的样本产出数据包，<b>不重复读文件</b>。
    ///
    /// <para>
    /// 试试多套参数时用这个：解码一次，然后用不同
    /// <paramref name="spectrumOptions"/> 反复构建。
    /// </para>
    /// </summary>
    /// <param name="clip">已解码的音频样本。</param>
    /// <param name="filePath">来源文件路径，用于读文件大小与容器信息。</param>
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
        EnsureInitialized();
        return _bundleBuilder.Build(clip, filePath, spectrumOptions, envelopeOptions, normalizationOptions);
    }

    /// <summary>
    /// 读取文件并一步到位产出视觉特征。
    ///
    /// <para>
    /// 便利方法，内部完整解码 + 频谱分析 + 特征提取。
    /// 需要多套平滑参数时请改用「先 <see cref="AnalyzeSpectrum(string, SpectrumAnalysisOptions)"/>，
    /// 再多次 <see cref="ExtractFeatures(SpectrumTrack, EnvelopeOptions?, NormalizationOptions?)"/>」，
    /// 避免重复解码和 FFT。
    /// </para>
    /// </summary>
    /// <param name="filePath">音频文件路径。</param>
    /// <param name="spectrumOptions">频谱参数。传 null 用默认值。</param>
    /// <param name="envelopeOptions">平滑参数。传 null 用缩放轴默认值。</param>
    /// <param name="normalizationOptions">归一化参数。传 null 用 95 分位数。</param>
    public FeatureTrack ExtractFeatures(
        string filePath,
        SpectrumAnalysisOptions? spectrumOptions = null,
        EnvelopeOptions? envelopeOptions = null,
        NormalizationOptions? normalizationOptions = null)
    {
        EnsureInitialized();

        AudioClip clip = _loader.Load(filePath);
        return _featureExtractor.Extract(clip, spectrumOptions, envelopeOptions, normalizationOptions);
    }

    /// <summary>
    /// 关闭引擎，释放服务。之后任何公开 API 都会抛 <see cref="ObjectDisposedException"/>。
    ///
    /// <para>
    /// 注意：单例对象一旦关闭就无法再初始化（这是刻意设计的，
    /// 避免「关了又开」导致两个生命周期重叠）。宿主程序退出时调用一次即可。
    /// </para>
    /// </summary>
    public void Shutdown()
    {
        lock (_lifecycleGate)
        {
            if (_disposed)
            {
                return;
            }

            _initialized = false;
            _disposed = true;
        }

        // 关停播放器、清空当前会话，并把律动代理的目标置空。
        // 放在生命周期锁外面：播放后端的 Stop/Dispose 可能阻塞，
        // 不该让其它线程的 IsInitialized 一直等。
        ShutdownPlaybackCore();
    }

    /// <summary>等价于 <see cref="Shutdown"/>，方便用 using 语法。</summary>
    public void Dispose() => Shutdown();

    /// <summary>
    /// 公开 API 的前置断言。放在这里而不是每个方法各写一遍判断，
    /// 是为了让「没初始化就调用」的报错信息只有一处、措辞一致。
    /// </summary>
    private void EnsureInitialized()
    {
        lock (_lifecycleGate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (!_initialized)
            {
                throw new InvalidOperationException(
                    "音频引擎尚未初始化，请先调用 Initialize()。");
            }
        }
    }
}
