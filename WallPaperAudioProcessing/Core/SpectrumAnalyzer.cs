using WallPaperAudioProcessing.Core.Dsp;
using WallPaperAudioProcessing.Model.Analysis;
using WallPaperAudioProcessing.Model.Options;
using WallPaperAudioProcessing.Model.Track;

namespace WallPaperAudioProcessing.Core;

/// <summary>
/// 频谱分析器：编排「分帧 → 加窗 → FFT → 频带分箱」这一整条链路。
///
/// <para>
/// 它自己不实现算法，只负责串起来并管内存。拆开的三个组件各自可以单独测试：
/// <see cref="FrameSplitter"/> 管索引、<see cref="WindowFunctions"/> 管窗、
/// <see cref="FftProcessor"/> 管变换、<see cref="BandMapper"/> 管频带。
/// 出问题时能一眼看出是哪个环节。
/// </para>
///
/// <para>
/// 线程约定：<b>无状态，可并发调用</b>。每次 <see cref="Analyze"/> 内部都会新建
/// 自己的 FFT 缓冲区和结果数组，调用之间不共享任何可变数据。
/// 但注意并发调用会同时占用大块内存（每次约 35 MB 量级），并发度要自己控制。
/// </para>
///
/// <para>
/// 调用方：由 <see cref="AudioProcessCore"/> 持有并对外暴露。
/// </para>
/// </summary>
public sealed class SpectrumAnalyzer
{
    /// <summary>
    /// 对一段已解码音频做完整的频谱分析。
    ///
    /// <para>
    /// 内存量级：<c>帧数 × bin 数 × 8</c> 字节存放幅度谱，
    /// 加上 <c>帧数 × 频带数 × 4</c> 字节存放电平。
    /// 三分钟、24 kHz、窗长 512 约 35 MB。
    /// </para>
    ///
    /// <para>
    /// ⚠ 输入采样率直接决定频率分辨率。如果源是 48 kHz 而你用默认的窗长 512，
    /// Δf = 93.75 Hz，低频带只剩 2~3 个 bin。**建议先把 48 kHz 降到 24 kHz**
    /// （整数倍抽取，不引入重采样误差），再用默认参数。
    /// 当前版本不内置重采样，需要调用方自己处理。
    /// </para>
    /// </summary>
    /// <param name="clip">已解码的音频。立体声时按 <see cref="SpectrumAnalysisOptions.DownmixToMono"/> 处理。</param>
    /// <param name="options">分析参数，会被 <see cref="SpectrumAnalysisOptions.Validate"/> 校验。</param>
    /// <returns>整条音频的频谱轨道。</returns>
    /// <exception cref="ArgumentException">参数非法，或音频长度不足一帧，或禁止下混但输入是多声道。</exception>
    public SpectrumTrack Analyze(AudioClip clip, SpectrumAnalysisOptions options)
    {
        ArgumentNullException.ThrowIfNull(clip);
        ArgumentNullException.ThrowIfNull(options);

        options.Validate();

        int windowSize = options.EffectiveWindowSize;
        int hopSize = options.EffectiveHopSize;
        int fftSize = options.EffectiveFftSize;
        int sampleRate = clip.SampleRate;

        // ---- 取样：多声道按需下混 ----
        // 这里同时要「拿到样本」和「保证缓冲区活着」，所以用一个局部变量承接下混结果，
        // 让它的生命周期覆盖整个方法，Span 才不会指向已回收的内存。
        float[]? downmixedBuffer = null;
        ReadOnlySpan<float> samples;

        if (clip.IsMono)
        {
            // 单声道时交错布局与平面布局等价，直接用底层数组，不复制。
            samples = clip.InterleavedSamples.Span;
        }
        else if (options.DownmixToMono)
        {
            downmixedBuffer = clip.MixToMono();
            samples = downmixedBuffer;
        }
        else
        {
            throw new ArgumentException(
                $"输入是 {clip.ChannelCount} 声道，但 DownmixToMono 为 false。" +
                "对交错数组直接分帧会把不同声道混进同一个分析窗，得到物理上无意义的频谱。" +
                "请启用 DownmixToMono，或先自行下混成单声道再传入。",
                nameof(options));
        }

        // ---- 分帧计数 ----
        int frameCount = FrameSplitter.CountFrames(samples.Length, windowSize, hopSize);

        if (frameCount == 0)
        {
            double requiredSeconds = (double)windowSize / sampleRate;
            throw new ArgumentException(
                $"音频太短，无法构成一帧。需要至少 {windowSize} 个样本（{requiredSeconds * 1000:0.#} ms），" +
                $"当前只有 {samples.Length} 个样本。",
                nameof(clip));
        }

        // ---- 预计算 bin 数、频带划分 ----
        int binCount = fftSize / 2 + 1;
        var bands = BandMapper.BuildBands(options.EffectiveBandEdges, fftSize, sampleRate, binCount);
        int bandCount = bands.Length;

        // ---- 一次性分配扁平结果数组 ----
        // checked：万一参数组合算出天文数字，这里会抛异常而不是静默分配失败。
        var magnitudes = new double[checked(frameCount * binCount)];
        var bandLevels = new float[checked(frameCount * bandCount)];

        // FFT 缓冲区复用，整个分析只分配一次。
        var processor = new FftProcessor(fftSize, windowSize, options.EffectiveWindowType);

        Span<double> magnitudeSpan = magnitudes;

        for (int frameIndex = 0; frameIndex < frameCount; frameIndex++)
        {
            ReadOnlySpan<float> frame = FrameSplitter.GetFrame(samples, frameIndex, windowSize, hopSize);

            // 本帧的幅度谱在扁平数组里的位置。切片视图，不复制。
            Span<double> destination = magnitudeSpan.Slice(frameIndex * binCount, binCount);

            processor.ComputeMagnitudes(frame, destination);

            // 频带电平：用刚算好的谱就地统计，不再遍历第二遍原始样本。
            int bandBase = frameIndex * bandCount;

            for (int b = 0; b < bandCount; b++)
            {
                bandLevels[bandBase + b] = BandMapper.ComputeLevel(destination, bands[b]);
            }
        }

        return new SpectrumTrack(
            magnitudes,
            bandLevels,
            bands,
            sampleRate,
            windowSize,
            hopSize,
            fftSize,
            options.EffectiveWindowType);
    }
}
