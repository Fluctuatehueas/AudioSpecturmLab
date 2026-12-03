using WallPaperAudioProcessing.Model.Analysis;
using WallPaperAudioProcessing.Model.Records;

namespace WallPaperAudioProcessing.Model.Track;

/// <summary>
/// 整条音频的频谱分析结果。所有帧的数据压在两个大数组里，不逐帧建对象。
///
/// <para>
/// 为什么这么设计：三分钟音频约 1.7 万帧，如果每帧一个对象 + 两个数组，
/// 就是五万多个堆分配，GC 压力会盖过 FFT 本身的开销。
/// 扁平化之后只有两个数组，访问靠索引切片，热路径上零分配。
/// </para>
///
/// <para>
/// 内存量级：<c>FrameCount × BinCount × 8</c> 字节（幅度谱），
/// 加上 <c>FrameCount × BandCount × 4</c> 字节（频带电平）。
/// 三分钟、24 kHz、窗长 512 的情况下约 35 MB。
/// </para>
///
/// <para>
/// 线程约定：构造完成后内部数组不再变动，可安全跨线程并发读取。
/// <see cref="GetMagnitudes"/> 与 <see cref="GetBandLevels"/> 返回的是内部数组的切片视图，
/// 调用方只能读 —— 生命周期与整个对象绑定。
/// </para>
/// </summary>
public sealed class SpectrumTrack
{
    private readonly double[] _magnitudes;
    private readonly float[] _bandLevels;
    private readonly FrequencyBand[] _bands;

    /// <summary>
    /// 由 <see cref="Core.SpectrumAnalyzer"/> 调用。外部不要直接构造。
    /// </summary>
    /// <param name="magnitudes">所有帧的幅度谱首尾相接，长度必须是「单边 bin 数」的整数倍。</param>
    /// <param name="bandLevels">所有帧的频带电平首尾相接，长度必须是 <paramref name="bands"/> 长度的整数倍。</param>
    /// <param name="bands">频带定义，顺序即电平数组内的顺序。</param>
    /// <param name="sampleRate">分析时使用的采样率（可能是降采样后的值，不是源文件采样率）。</param>
    /// <param name="windowSize">窗长。</param>
    /// <param name="hopSize">帧移。</param>
    /// <param name="fftSize">FFT 点数。</param>
    /// <param name="windowFunction">实际使用的窗函数类型，仅用于诊断与展示。</param>
    internal SpectrumTrack(
        double[] magnitudes,
        float[] bandLevels,
        FrequencyBand[] bands,
        int sampleRate,
        int windowSize,
        int hopSize,
        int fftSize,
        WindowType windowFunction)
    {
        ArgumentNullException.ThrowIfNull(magnitudes);
        ArgumentNullException.ThrowIfNull(bandLevels);
        ArgumentNullException.ThrowIfNull(bands);

        if (magnitudes.Length % (fftSize / 2 + 1) != 0)
        {
            throw new ArgumentException(
                $"幅度谱数组长度 {magnitudes.Length} 不是单边 bin 数 {fftSize / 2 + 1} 的整数倍。",
                nameof(magnitudes));
        }

        int frameCount = magnitudes.Length / (fftSize / 2 + 1);

        if (bandLevels.Length != frameCount * bands.Length)
        {
            throw new ArgumentException(
                $"频带电平数组长度 {bandLevels.Length} 与「帧数 {frameCount} × 频带数 {bands.Length}」不符。",
                nameof(bandLevels));
        }

        _magnitudes = magnitudes;
        _bandLevels = bandLevels;
        _bands = bands;

        SampleRate = sampleRate;
        WindowSize = windowSize;
        HopSize = hopSize;
        FftSize = fftSize;
        WindowFunction = windowFunction;
        FrameCount = frameCount;
    }

    /// <summary>分析时使用的采样率（Hz）。如果做过降采样，这里是降采样后的值。</summary>
    public int SampleRate { get; }

    /// <summary>窗长（样本）。</summary>
    public int WindowSize { get; }

    /// <summary>帧移（样本）。</summary>
    public int HopSize { get; }

    /// <summary>FFT 点数。不补零时等于 <see cref="WindowSize"/>。</summary>
    public int FftSize { get; }

    /// <summary>
    /// 实际使用的窗函数类型。仅用于诊断与展示，不参与计算。
    ///
    /// <para>
    /// 之所以要记下来：换窗会让所有幅度值整体缩放（相干增益不同），
    /// 排查「为什么这次分析的数值比上次小」时，这一项是关键线索。
    /// </para>
    /// </summary>
    public WindowType WindowFunction { get; }

    /// <summary>总帧数。</summary>
    public int FrameCount { get; }

    /// <summary>单边谱的 bin 数，等于 <c>FftSize / 2 + 1</c>。</summary>
    public int BinCount => FftSize / 2 + 1;

    /// <summary>频带个数，等于 <c>BandEdgesHertz.Count − 1</c>。</summary>
    public int BandCount => _bands.Length;

    /// <summary>频带定义（含每个带实际覆盖的 bin 范围）。</summary>
    public IReadOnlyList<FrequencyBand> Bands => _bands;

    /// <summary>
    /// 相邻 bin 的频率间隔 <c>Fs / FftSize</c>。
    /// ⚠ 补零后它会小于真实频率分辨率，别把它当成「能分辨的最小频率差」。
    /// </summary>
    public double BinFrequencySpacing => (double)SampleRate / FftSize;

    /// <summary>
    /// 真实频率分辨率 <c>Fs / WindowSize</c>。
    /// 由窗长决定，补零不会改善它 —— 这是与 <see cref="BinFrequencySpacing"/> 的关键区别。
    /// </summary>
    public double FrequencyResolution => (double)SampleRate / WindowSize;

    /// <summary>帧率 <c>Fs / HopSize</c>（Hz），即每秒产生多少个分析帧。</summary>
    public double FrameRate => (double)SampleRate / HopSize;

    /// <summary>分析覆盖的时间长度。等于 <c>FrameCount / FrameRate</c>，可能略短于源音频（末尾不足一帧的部分被丢弃）。</summary>
    public double Duration => FrameCount / FrameRate;

    /// <summary>
    /// 取某一帧的幅度谱（单边，长度等于 <see cref="BinCount"/>）。
    ///
    /// <para>
    /// 返回的是内部数组的切片，**不复制**。需要长期持有请自行 CopyTo 到自己的缓冲区。
    /// </para>
    ///
    /// <para>
    /// 数值含义：DC 与奈奎斯特 bin 未乘 2，中间各 bin 已乘 2（把负频率那一半折过来）。
    /// 已乘窗的话，这些值相对真实幅度还差一个相干增益的缩放 —— 做视觉映射不需要补偿，
    /// 见 <see cref="Core.Dsp.WindowFunctions.CoherentGain"/>。
    /// </para>
    /// </summary>
    /// <param name="frameIndex">帧索引，范围 <c>[0, FrameCount)</c>。</param>
    /// <exception cref="ArgumentOutOfRangeException">帧索引越界。</exception>
    public ReadOnlySpan<double> GetMagnitudes(int frameIndex)
    {
        if ((uint)frameIndex >= (uint)FrameCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(frameIndex),
                frameIndex,
                $"帧索引必须落在 [0, {FrameCount - 1}] 区间内。");
        }

        return _magnitudes.AsSpan(frameIndex * BinCount, BinCount);
    }

    /// <summary>
    /// 取某一帧各频带的电平（长度等于 <see cref="BandCount"/>），顺序与 <see cref="Bands"/> 一致。
    ///
    /// <para>
    /// 数值定义：该频带内幅度谱的<b>均方根</b>，即 <c>sqrt(mean(|X[k]|²))</c>。
    /// 用 RMS 而不是功率和，是为了让数值量级和幅度谱一致 —— 调试时更直观，
    /// 归一化后也能直接当 0~1 的强度用。
    /// </para>
    ///
    /// <para>
    /// 返回值同样是内部数组的切片，不复制。
    /// </para>
    /// </summary>
    /// <param name="frameIndex">帧索引，范围 <c>[0, FrameCount)</c>。</param>
    /// <exception cref="ArgumentOutOfRangeException">帧索引越界。</exception>
    public ReadOnlySpan<float> GetBandLevels(int frameIndex)
    {
        if ((uint)frameIndex >= (uint)FrameCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(frameIndex),
                frameIndex,
                $"帧索引必须落在 [0, {FrameCount - 1}] 区间内。");
        }

        return _bandLevels.AsSpan(frameIndex * BandCount, BandCount);
    }

    /// <summary>
    /// 导出全部频带电平的副本，供下游特征提取使用。
    ///
    /// <para>
    /// 为什么是副本而不是切片：特征提取要按「带」遍历（跨帧跳跃），
    /// 而内部数组是帧主序的。虽然也能直接访问内部数组，
    /// 但把边界留在 Model 层内部更安全 —— 下游拿到独立的数组，改坏了也影响不到这里。
    /// </para>
    ///
    /// <para>
    /// 代价是一次全量拷贝，约 <c>帧数 × 带数 × 4</c> 字节（三分钟约 58 KB），可以忽略。
    /// </para>
    /// </summary>
    internal float[] ExportBandLevels() => (float[])_bandLevels.Clone();

    /// <summary>
    /// 某一帧的起始时刻（秒），即该帧分析窗左边缘对应的播放时间。
    ///
    /// <para>
    /// ⚠ 做律动映射时**不要**用这个，用 <see cref="GetFrameCenterTime"/>。
    /// 分析窗的能量集中在中间，用起点做时间戳会让整个视觉系统提前半个窗长（约 5~11 ms）。
    /// </para>
    /// </summary>
    /// <param name="frameIndex">帧索引。</param>
    public double GetFrameStartTime(int frameIndex) => frameIndex * (double)HopSize / SampleRate;

    /// <summary>
    /// 某一帧的中心时刻（秒），即分析窗中点对应的播放时间。
    ///
    /// <para>
    /// 这是把帧与播放时间对齐时应该用的时间戳。相机按播放进度查特征时，
    /// 插值用的就是这个时间轴。
    /// </para>
    /// </summary>
    /// <param name="frameIndex">帧索引。</param>
    public double GetFrameCenterTime(int frameIndex)
        => (frameIndex * (double)HopSize + WindowSize / 2.0) / SampleRate;

    /// <summary>
    /// 第 k 个 bin 的中心频率（Hz）。
    /// </summary>
    /// <param name="binIndex">bin 索引，范围 <c>[0, BinCount)</c>。</param>
    public double GetBinFrequency(int binIndex) => binIndex * BinFrequencySpacing;
}
