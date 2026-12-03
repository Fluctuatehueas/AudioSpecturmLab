using WallPaperAudioProcessing.Model;
using WallPaperAudioProcessing.Model.Analysis;
using WallPaperAudioProcessing.Model.Options;
using WallPaperAudioProcessing.Model.Track;

namespace WallPaperAudioProcessing.Core;

/// <summary>
/// 数据包构建器：一次把「解析 → 频谱 → 特征 → 图表数据」全部做完。
///
/// <para>
/// 它存在的意义是避免调用方手工串流程时漏步骤。手工串最容易犯的两个错：
/// 忘了下混导致频谱出错、忘了校验参数导致警告被淹没在输出里。
/// 集中到一处之后，这些顺序固定下来，参数也统一校验。
/// </para>
///
/// <para>
/// 线程约定：无状态，可并发调用。但单次构建内部<b>串行</b> ——
/// 平滑和归一化都是整条序列上的操作，做不到按帧并行。
/// 并发调用会同时占用大块内存（每次几十 MB），并发度需自行控制。
/// </para>
/// </summary>
public sealed class AudioBundleBuilder
{
    /// <summary>
    /// 从已经解码好的样本构建数据包。这是最灵活的重载 ——
    /// 同一个 <see cref="AudioClip"/> 可以用不同参数构建多个包而不重复解码。
    /// </summary>
    /// <param name="clip">已解码的音频样本。</param>
    /// <param name="filePath">
    /// 来源文件路径，用于读文件大小与容器信息。可以传与解码时不同的路径
    /// （比如文件被移动过），但 <see cref="AudioFileInfo.FileSizeBytes"/> 会以此刻的为准。
    /// </param>
    /// <param name="spectrumOptions">频谱参数。传 null 用默认值（三带）。</param>
    /// <param name="envelopeOptions">平滑参数。传 null 用缩放轴默认值（30/250 ms）。</param>
    /// <param name="normalizationOptions">归一化参数。传 null 用 95 分位数。</param>
    /// <returns>完整的数据包。</returns>
    /// <exception cref="ArgumentNullException">clip 或 filePath 为空。</exception>
    /// <exception cref="ArgumentException">参数非法，或音频长度不足一帧。</exception>
    public AudioAnalysisBundle Build(
        AudioClip clip,
        string filePath,
        SpectrumAnalysisOptions? spectrumOptions = null,
        EnvelopeOptions? envelopeOptions = null,
        NormalizationOptions? normalizationOptions = null)
    {
        ArgumentNullException.ThrowIfNull(clip);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        SpectrumAnalysisOptions spectrum = spectrumOptions ?? new SpectrumAnalysisOptions();
        EnvelopeOptions envelope = envelopeOptions ?? EnvelopeOptions.ForScale;
        NormalizationOptions normalization = normalizationOptions ?? new NormalizationOptions();

        // 提前校验：让报错发生在分配大块内存之前，信息也更集中。
        spectrum.Validate();
        envelope.Validate();
        normalization.Validate();

        // ---- 1. 静态描述（电平统计 + 源格式探测） ----
        var probe = new AudioProbe();
        AudioFileInfo info = probe.Inspect(filePath, clip);

        // ---- 2. 频谱分析：分帧 → 加窗 → FFT → 频带分箱 ----
        var analyzer = new SpectrumAnalyzer();
        SpectrumTrack spectrumTrack = analyzer.Analyze(clip, spectrum);

        // ---- 3. 特征提取：包络平滑 → 逐带分位数归一化 ----
        var extractor = new FeatureExtractor();
        FeatureTrack features = extractor.Extract(spectrumTrack, envelope, normalization);

        // ---- 4. 图表绑定视图（含每根柱子的静态统计） ----
        var bars = new AudioBarData(features);

        return new AudioAnalysisBundle(
            clip,
            info,
            spectrumTrack,
            features,
            bars,
            spectrum,
            envelope,
            normalization);
    }

    /// <summary>
    /// 从文件路径构建数据包：读文件 → 上一步。
    ///
    /// <para>
    /// 便利重载。只需要一份结果时用它；要拿同一首曲子试多套参数时，
    /// 先用 <see cref="AudioFileLoader.Load"/> 拿 <see cref="AudioClip"/>，
    /// 再反复调 <see cref="Build(AudioClip, string, SpectrumAnalysisOptions?, EnvelopeOptions?, NormalizationOptions?)"/>，
    /// 避免重复解码。
    /// </para>
    /// </summary>
    /// <param name="filePath">音频文件路径。</param>
    /// <param name="spectrumOptions">频谱参数。传 null 用默认值。</param>
    /// <param name="envelopeOptions">平滑参数。传 null 用缩放轴默认值。</param>
    /// <param name="normalizationOptions">归一化参数。传 null 用 95 分位数。</param>
    /// <exception cref="Model.Error.AudioLoadException">文件读不了或解不开。</exception>
    /// <exception cref="ArgumentException">参数非法或音频过短。</exception>
    public AudioAnalysisBundle Build(
        string filePath,
        SpectrumAnalysisOptions? spectrumOptions = null,
        EnvelopeOptions? envelopeOptions = null,
        NormalizationOptions? normalizationOptions = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        var loader = new AudioFileLoader();
        AudioClip clip = loader.Load(filePath);

        return Build(clip, filePath, spectrumOptions, envelopeOptions, normalizationOptions);
    }
}
