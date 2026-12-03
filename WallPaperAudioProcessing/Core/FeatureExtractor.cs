using WallPaperAudioProcessing.Core.Dsp;
using WallPaperAudioProcessing.Model.Analysis;
using WallPaperAudioProcessing.Model.Options;
using WallPaperAudioProcessing.Model.Track;

namespace WallPaperAudioProcessing.Core;

/// <summary>
/// 特征提取器：把频谱电平加工成可以直接驱动视觉的特征值。
///
/// <para>
/// 链路：<c>频带电平 → 非对称包络平滑 → 逐带分位数归一化 → FeatureTrack</c>。
/// 两步的顺序<b>不能交换</b> —— 先平滑再归一化，分位数才反映「平滑后的实际分布」；
/// 反过来的话，分位数会被原始尖峰主导，等于白平滑。
/// </para>
///
/// <para>
/// 每一步的产物都保留下来（原始电平、平滑后、归一化后），
/// 排查时能一眼看出问题出在哪一环：数值全为 0 看原始电平，
/// 平滑过头看第二份，量级不对看第三份。
/// </para>
///
/// <para>
/// 线程约定：无状态，可并发调用。但单次调用内部<b>串行</b> ——
/// 平滑是递归的（第 n 帧依赖第 n−1 帧），归一化要看整条序列。
/// 这与 FFT 阶段不同，那里帧之间独立、可以并行。
/// </para>
/// </summary>
public sealed class FeatureExtractor
{
    /// <summary>
    /// 从频谱轨道提取特征。
    ///
    /// <para>
    /// 参数默认值：平滑用缩放轴的配置（30/250 ms），归一化用 95 分位数。
    /// 想驱动三轴需要不同的时间常数，那就调三次、或者用
    /// <see cref="Extract(AudioClip, SpectrumAnalysisOptions, EnvelopeOptions, NormalizationOptions)"/>
    /// 对同一个 <see cref="SpectrumTrack"/> 复用频谱计算。
    /// </para>
    /// </summary>
    /// <param name="spectrum">已完成的频谱分析结果。</param>
    /// <param name="envelopeOptions">平滑参数。传 null 用缩放轴默认值。</param>
    /// <param name="normalizationOptions">归一化参数。传 null 用 95 分位数。</param>
    /// <returns>可直接驱动视觉的特征轨道。</returns>
    /// <exception cref="ArgumentNullException">频谱轨道为 null。</exception>
    /// <exception cref="ArgumentException">参数非法。</exception>
    public FeatureTrack Extract(
        SpectrumTrack spectrum,
        EnvelopeOptions? envelopeOptions = null,
        NormalizationOptions? normalizationOptions = null)
    {
        ArgumentNullException.ThrowIfNull(spectrum);

        EnvelopeOptions envelope = envelopeOptions ?? EnvelopeOptions.ForScale;
        NormalizationOptions normalization = normalizationOptions ?? new NormalizationOptions();

        envelope.Validate();
        normalization.Validate();

        int bandCount = spectrum.BandCount;

        // 帧率来自频谱轨道，这是 α 换算唯一正确的输入。
        // ⚠ 推导一遍：帧率 = 采样率 / 帧移。不是采样率。
        double frameRate = spectrum.FrameRate;

        // ---- 第一份：原始电平（诊断用） ----
        float[] levels = spectrum.ExportBandLevels();

        // ---- 第二份：平滑 ----
        float[] envelopes = EnvelopeFollower.ProcessBands(
            levels, bandCount, envelope, frameRate);

        // ---- 第三份：归一化 ----
        // 分两步：先算基准（要拿到 pivots 存档），再按基准缩放。
        float[]? pivots = Normalizer.ComputeBandPivots(envelopes, bandCount, normalization);

        float[] values = pivots is null
            ? envelopes.AsSpan().ToArray()   // 归一化禁用，直接用平滑后的值
            : Normalizer.NormalizeWithPivots(envelopes, bandCount, pivots, normalization);

        // pivots 为 null 时（归一化禁用）存全 0，让下游能看出「没做归一化」。
        float[] storedPivots = pivots ?? new float[bandCount];

        return new FeatureTrack(
            levels,
            envelopes,
            values,
            storedPivots,
            [.. spectrum.Bands],
            spectrum.SampleRate,
            spectrum.WindowSize,
            spectrum.HopSize,
            envelope,
            normalization);
    }

    /// <summary>
    /// 从音频样本一步到位：频谱分析 + 特征提取。
    ///
    /// <para>
    /// 便利方法。如果同一个音频要用不同的平滑参数试几遍（比如分别给三个轴），
    /// 不要反复调这个 —— 频谱分析才是耗时的大头（几十到几百毫秒），
    /// 平滑和归一化只有几毫秒。先调 <see cref="SpectrumAnalyzer.Analyze"/> 拿一次
    /// <see cref="SpectrumTrack"/>，再对它多次调
    /// <see cref="Extract(SpectrumTrack, EnvelopeOptions, NormalizationOptions)"/>。
    /// </para>
    /// </summary>
    /// <param name="clip">已解码的音频。</param>
    /// <param name="spectrumOptions">频谱分析参数。传 null 用默认值。</param>
    /// <param name="envelopeOptions">平滑参数。传 null 用缩放轴默认值。</param>
    /// <param name="normalizationOptions">归一化参数。传 null 用 95 分位数。</param>
    public FeatureTrack Extract(
        AudioClip clip,
        SpectrumAnalysisOptions? spectrumOptions = null,
        EnvelopeOptions? envelopeOptions = null,
        NormalizationOptions? normalizationOptions = null)
    {
        ArgumentNullException.ThrowIfNull(clip);

        var analyzer = new SpectrumAnalyzer();
        SpectrumTrack spectrum = analyzer.Analyze(clip, spectrumOptions ?? new SpectrumAnalysisOptions());

        return Extract(spectrum, envelopeOptions, normalizationOptions);
    }
}
