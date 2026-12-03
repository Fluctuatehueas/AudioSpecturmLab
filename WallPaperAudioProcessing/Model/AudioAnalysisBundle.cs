using WallPaperAudioProcessing.Model.Analysis;
using WallPaperAudioProcessing.Model.Options;
using WallPaperAudioProcessing.Model.Track;

namespace WallPaperAudioProcessing.Model;
/// <summary>
/// 一次性分析产出的完整数据包：原始解析结果 + 中间产物 + 可直接绑定的图表数据。
///
/// <para>
/// 为什么要把这些打包：它们全部来自<b>同一次</b>解码。如果让调用方分别请求
/// 「读样本」「读信息」「读频谱」「读图表数据」，同一个文件就要解码三四遍 ——
/// 一首五分钟的歌每遍都是几百毫秒。
/// </para>
///
/// <para>
/// 各成员之间的依赖关系：
/// </para>
/// <code>
/// Clip ──► Info          （从样本统计电平、还原源格式）
///   │
///   └──► Spectrum ──► Features ──► Bars
///        （FFT 结果）  （平滑+归一化） （绑定视图）
/// </code>
///
/// <para>
/// 线程约定：构造后全部成员不可变，可安全跨线程共享。
/// <see cref="AudioClip"/> 内部的样本数组、各 Track 的内部数组都不再变动。
/// </para>
/// </summary>
public sealed class AudioAnalysisBundle
{
    private readonly Lazy<AudioClip> _monoLazy;

    /// <summary>
    /// 由 <see cref="Core.AudioBundleBuilder"/> 构造。外部不要直接 new ——
    /// 各成员之间存在一致性约束（比如 Bars 必须源自 Features），手工拼容易出错。
    /// </summary>
    internal AudioAnalysisBundle(
        AudioClip clip,
        AudioFileInfo info,
        SpectrumTrack spectrum,
        FeatureTrack features,
        AudioBarData bars,
        SpectrumAnalysisOptions spectrumOptions,
        EnvelopeOptions envelopeOptions,
        NormalizationOptions normalizationOptions)
    {
        ArgumentNullException.ThrowIfNull(clip);
        ArgumentNullException.ThrowIfNull(info);
        ArgumentNullException.ThrowIfNull(spectrum);
        ArgumentNullException.ThrowIfNull(features);
        ArgumentNullException.ThrowIfNull(bars);
        ArgumentNullException.ThrowIfNull(spectrumOptions);
        ArgumentNullException.ThrowIfNull(envelopeOptions);
        ArgumentNullException.ThrowIfNull(normalizationOptions);

        Clip = clip;
        Info = info;
        Spectrum = spectrum;
        Features = features;
        Bars = bars;
        SpectrumOptions = spectrumOptions;
        EnvelopeOptions = envelopeOptions;
        NormalizationOptions = normalizationOptions;

        // 惰性下混：源本来就是单声道时 ToMono() 直接返回自身，不复制。
        // 用 ExecutionAndPublication 保证多线程首次访问时只算一次。
        _monoLazy = new Lazy<AudioClip>(
            () => Clip.ToMono(),
            LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>
    /// 解码后的音频样本。要做时域分析（波形、过零率、RMS 包络）时用。
    ///
    /// <para>
    /// ⚠ 这是<b>单声道下混前</b>的原始布局（可能是立体声交错）。
    /// 想直接处理单声道请看 <see cref="Mono"/>。
    /// </para>
    /// </summary>
    public AudioClip Clip { get; }

    /// <summary>
    /// 原始音频的单声道版本。频谱分析实际用的就是它。
    ///
    /// <para>
    /// 惰性生成并缓存：源本来就是单声道时直接返回 <see cref="Clip"/> 本身（不复制），
    /// 是立体声时第一次访问才下混。
    /// </para>
    /// </summary>
    public AudioClip Mono => _monoLazy.Value;


    /// <summary>
    /// 文件与信号的静态描述：时长、采样率、声道、峰值、RMS、源编码。
    /// 适合直接显示在界面的「信息」面板里。
    /// </summary>
    public AudioFileInfo Info { get; }

    /// <summary>
    /// 频谱分析结果：每帧的幅度谱与频带电平（物理量，未归一化）。
    ///
    /// <para>
    /// 调参排查时看这个；画图请看 <see cref="Bars"/> 或 <see cref="Features"/>。
    /// </para>
    /// </summary>
    public SpectrumTrack Spectrum { get; }

    /// <summary>
    /// 特征轨道：平滑并归一化后的视觉量。
    /// 需要三份中间数据（原始/平滑/归一化）对比时用它。
    /// </summary>
    public FeatureTrack Features { get; }

    /// <summary>
    /// 🎯 图表绑定视图。画直方图、柱状图、波形都用它。
    ///
    /// <para>
    /// 它把「第 i 帧每根柱子多高」「每根柱子的频率范围和统计」都准备好了，
    /// 不需要再碰窗长、FFT 点数这些细节。
    /// </para>
    /// </summary>
    public AudioBarData Bars { get; }

    /// <summary>本次频谱分析用的参数。排查「为什么分辨率是 46.9 Hz」时看它。</summary>
    public SpectrumAnalysisOptions SpectrumOptions { get; }

    /// <summary>本次用的平滑参数。</summary>
    public EnvelopeOptions EnvelopeOptions { get; }

    /// <summary>本次用的归一化参数。</summary>
    public NormalizationOptions NormalizationOptions { get; }

    /// <summary>
    /// 用不同的平滑参数重新提取特征，<b>复用已有的频谱结果</b>。
    ///
    /// <para>
    /// 🎯 这是三轴律动的正确用法：算一次频谱（几十到几百毫秒），
    /// 然后用不同时间常数各提取一次（几毫秒）。
    /// </para>
    ///
    /// <code>
    /// var bundle = processor.CreateBundle(path);
    ///
    /// var scale    = bundle.WithEnvelope(EnvelopeOptions.ForScale);
    /// var offset   = bundle.WithEnvelope(EnvelopeOptions.ForOffset);
    /// var rotation = bundle.WithEnvelope(EnvelopeOptions.ForRotation);
    /// </code>
    ///
    /// <para>
    /// 返回的新包共享同一个 <see cref="Clip"/>、<see cref="Info"/>、<see cref="Spectrum"/>，
    /// 只有 <see cref="Features"/> 和 <see cref="Bars"/> 是新的。
    /// </para>
    /// </summary>
    /// <param name="envelopeOptions">新的平滑参数。</param>
    /// <param name="normalizationOptions">新的归一化参数。传 null 沿用当前包的设置。</param>
    /// <returns>新的数据包。</returns>
    public AudioAnalysisBundle WithEnvelope(
        EnvelopeOptions envelopeOptions,
        NormalizationOptions? normalizationOptions = null)
    {
        ArgumentNullException.ThrowIfNull(envelopeOptions);

        var extractor = new Core.FeatureExtractor();
        FeatureTrack features = extractor.Extract(
            Spectrum,
            envelopeOptions,
            normalizationOptions ?? NormalizationOptions);

        return new AudioAnalysisBundle(
            Clip,
            Info,
            Spectrum,
            features,
            new AudioBarData(features),
            SpectrumOptions,
            envelopeOptions,
            normalizationOptions ?? NormalizationOptions);
    }

    /// <summary>
    /// 🎯 用包里的特征轨道建一个三轴映射器（缩放 / 位移 / 旋转）。
    ///
    /// <para>
    /// 便利方法，等价于 <c>new TransformMapper(Features, mappingOptions)</c>。
    /// 映射器要在渲染循环外层建一次，之后每帧调 <c>Map(seconds)</c>。
    /// </para>
    ///
    /// <para>
    /// ⚠ 本包的频带数如果不是 3，默认映射配置<b>不会报错</b>（索引 0/1/2 在任何
    /// 三带以上的轨道上都合法），但含义会变：十六带时三个轴全被 60~150 Hz 支配，
    /// 视觉上是「整幅画一起抽搐」。多带轨道请改传
    /// <see cref="TransformMappingOptions.ForBandCount"/>，或者单独做一次三带分析。
    /// </para>
    /// </summary>
    /// <param name="mappingOptions">映射配置。传 null 用默认三带配置。</param>
    public Core.Dsp.TransformMapper CreateTransformMapper(TransformMappingOptions? mappingOptions = null)
        => new(Features, mappingOptions);

    /// <summary>
    /// 一行摘要，适合放日志或状态栏。
    /// </summary>
    public string Summary =>
        $"{Info.FileName} | {Info.SampleRate} Hz | {Info.ChannelLayout} | " +
        $"{(int)Info.Duration.TotalMinutes}:{Info.Duration.Seconds:00} | " +
        $"{Bars.BandCount} 带 × {Bars.FrameCount} 帧 @ {Bars.FrameRate:0.#} Hz | " +
        $"分辨率 {Spectrum.FrequencyResolution:0.#} Hz";
}
