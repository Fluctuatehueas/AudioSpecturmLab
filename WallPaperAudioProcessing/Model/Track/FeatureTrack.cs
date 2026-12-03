using WallPaperAudioProcessing.Model.Options;
using WallPaperAudioProcessing.Model.Records;

namespace WallPaperAudioProcessing.Model.Track;

/// <summary>
/// 可以直接驱动视觉的特征轨道：把频谱电平经过平滑、归一化之后的结果。
///
/// <para>
/// 与 <see cref="SpectrumTrack"/> 的区别：那个是「物理量」（幅度、频率），
/// 这个是「视觉量」（0~1 之间的强度）。想调参看趋势时看这个，想查算法对不对时看那个。
/// </para>
///
/// <para>
/// 三份数据并存，各有用处：
/// </para>
/// <list type="bullet">
/// <item><see cref="GetLevels"/> —— 原始电平。判断「是不是上游就没信号」时看它。</item>
/// <item><see cref="GetEnvelopes"/> —— 平滑后、未归一化。判断「平滑过头没有」时看它。</item>
/// <item><see cref="GetValues"/> —— 归一化后。这才是给渲染层用的。</item>
/// </list>
///
/// <para>
/// 三份都是 <c>FrameCount × BandCount</c> 的 float 数组，三分钟音频约 58 KB 一份，
/// 全存下来的代价可以忽略。
/// </para>
///
/// <para>
/// 线程约定：构造后不可变，可跨线程并发读取。三个 Get 方法返回内部数组切片，
/// 只读、零分配。
/// </para>
/// </summary>
public sealed class FeatureTrack
{
    private readonly float[] _levels;
    private readonly float[] _envelopes;
    private readonly float[] _values;
    private readonly float[] _normalizationPivots;
    private readonly FrequencyBand[] _bands;

    /// <summary>
    /// 由 <see cref="Core.FeatureExtractor"/> 调用。外部不要直接构造。
    /// </summary>
    internal FeatureTrack(
        float[] levels,
        float[] envelopes,
        float[] values,
        float[] normalizationPivots,
        FrequencyBand[] bands,
        int sampleRate,
        int windowSize,
        int hopSize,
        EnvelopeOptions envelopeOptions,
        NormalizationOptions normalizationOptions)
    {
        ArgumentNullException.ThrowIfNull(levels);
        ArgumentNullException.ThrowIfNull(envelopes);
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(normalizationPivots);
        ArgumentNullException.ThrowIfNull(bands);

        if (bands.Length == 0)
        {
            throw new ArgumentException("频带数组不能为空。", nameof(bands));
        }

        if (levels.Length % bands.Length != 0)
        {
            throw new ArgumentException(
                $"电平数组长度 {levels.Length} 不是频带数 {bands.Length} 的整数倍。",
                nameof(levels));
        }

        int frameCount = levels.Length / bands.Length;

        if (envelopes.Length != levels.Length || values.Length != levels.Length)
        {
            throw new ArgumentException("三份特征数据的长度必须一致。", nameof(envelopes));
        }

        if (normalizationPivots.Length != bands.Length)
        {
            throw new ArgumentException(
                $"归一化基准数组长度 {normalizationPivots.Length} 应等于频带数 {bands.Length}。",
                nameof(normalizationPivots));
        }

        _levels = levels;
        _envelopes = envelopes;
        _values = values;
        _normalizationPivots = normalizationPivots;
        _bands = bands;

        SampleRate = sampleRate;
        WindowSize = windowSize;
        HopSize = hopSize;
        FrameCount = frameCount;
        EnvelopeOptions = envelopeOptions;
        NormalizationOptions = normalizationOptions;
    }

    /// <summary>分析时使用的采样率（Hz）。降采样过的话这里是降采样后的值。</summary>
    public int SampleRate { get; }

    /// <summary>窗长（样本）。</summary>
    public int WindowSize { get; }

    /// <summary>帧移（样本）。</summary>
    public int HopSize { get; }

    /// <summary>总帧数。</summary>
    public int FrameCount { get; }

    /// <summary>频带个数。</summary>
    public int BandCount => _bands.Length;

    /// <summary>频带定义。用它的 <see cref="FrequencyBand.Name"/> 做图例。</summary>
    public IReadOnlyList<FrequencyBand> Bands => _bands;

    /// <summary>帧率（Hz）。这就是 α 换算时该用的那个「帧率」。</summary>
    public double FrameRate => (double)SampleRate / HopSize;

    /// <summary>覆盖时长（秒）。</summary>
    public double Duration => FrameCount / FrameRate;

    /// <summary>本次使用的平滑参数。调参出问题时对照它。</summary>
    public EnvelopeOptions EnvelopeOptions { get; }

    /// <summary>本次使用的归一化参数。</summary>
    public NormalizationOptions NormalizationOptions { get; }

    /// <summary>
    /// 各频带归一化时用的基准值（分位数）。长度为 <see cref="BandCount"/>。
    ///
    /// <para>
    /// 这个数组在排查时非常有用：某个带的值一直是 0，就看它的 pivot ——
    /// 如果 pivot 低于静音门限，说明整带被判为静音了，而不是算法坏了。
    /// </para>
    /// </summary>
    public ReadOnlySpan<float> NormalizationPivots => _normalizationPivots;

    /// <summary>
    /// 取某一帧的原始频带电平（未平滑、未归一化）。诊断用。
    /// </summary>
    /// <param name="frameIndex">帧索引，范围 <c>[0, FrameCount)</c>。</param>
    /// <exception cref="ArgumentOutOfRangeException">帧索引越界。</exception>
    public ReadOnlySpan<float> GetLevels(int frameIndex)
    {
        ValidateFrameIndex(frameIndex);
        return _levels.AsSpan(frameIndex * BandCount, BandCount);
    }

    /// <summary>
    /// 取某一帧的平滑后包络（未归一化）。用来判断「平滑是否过头」。
    /// </summary>
    /// <param name="frameIndex">帧索引，范围 <c>[0, FrameCount)</c>。</param>
    /// <exception cref="ArgumentOutOfRangeException">帧索引越界。</exception>
    public ReadOnlySpan<float> GetEnvelopes(int frameIndex)
    {
        ValidateFrameIndex(frameIndex);
        return _envelopes.AsSpan(frameIndex * BandCount, BandCount);
    }

    /// <summary>
    /// 取某一帧最终的特征值，已平滑、已归一化。🎯 这才是给渲染层用的。
    ///
    /// <para>
    /// 取值范围是 <c>[Floor, Ceiling]</c>（默认 0~1），顺序与 <see cref="Bands"/> 一致。
    /// </para>
    /// </summary>
    /// <param name="frameIndex">帧索引，范围 <c>[0, FrameCount)</c>。</param>
    /// <exception cref="ArgumentOutOfRangeException">帧索引越界。</exception>
    public ReadOnlySpan<float> GetValues(int frameIndex)
    {
        ValidateFrameIndex(frameIndex);
        return _values.AsSpan(frameIndex * BandCount, BandCount);
    }

    /// <summary>
    /// 取单个频带的完整时间序列（已平滑、已归一化）。
    ///
    /// <para>
    /// ⚠ 这个方法是<b>按步长跳跃</b>访问的，不是连续内存，所以不能返回
    /// <c>ReadOnlySpan</c> 切片 —— 数据在帧主序布局里不连续。
    /// 需要连续副本请自己 copy 出来（比如画图时要传给库）。
    /// </para>
    /// </summary>
    /// <param name="bandIndex">频带索引，范围 <c>[0, BandCount)</c>。</param>
    /// <param name="destination">输出目标，长度必须大于等于 <see cref="FrameCount"/>。</param>
    /// <exception cref="ArgumentOutOfRangeException">频带索引越界。</exception>
    /// <exception cref="ArgumentException">目标缓冲太小。</exception>
    public void CopyBandSeries(int bandIndex, Span<float> destination)
    {
        if ((uint)bandIndex >= (uint)BandCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(bandIndex), bandIndex, $"频带索引必须落在 [0, {BandCount - 1}] 区间内。");
        }

        if (destination.Length < FrameCount)
        {
            throw new ArgumentException(
                $"目标缓冲长度 {destination.Length} 小于帧数 {FrameCount}。", nameof(destination));
        }

        for (int frame = 0; frame < FrameCount; frame++)
        {
            destination[frame] = _values[frame * BandCount + bandIndex];
        }
    }

    /// <summary>
    /// 某一帧的中心时刻（秒）。对齐播放时间用这个，不要用起点。
    /// </summary>
    /// <param name="frameIndex">帧索引。</param>
    public double GetFrameCenterTime(int frameIndex)
        => (frameIndex * (double)HopSize + WindowSize / 2.0) / SampleRate;

    /// <summary>某一帧的起始时刻（秒）。仅用于区间计算，对齐播放请用中心时刻。</summary>
    /// <param name="frameIndex">帧索引。</param>
    public double GetFrameStartTime(int frameIndex) => frameIndex * (double)HopSize / SampleRate;

    /// <summary>
    /// 按播放时间做<b>线性插值</b>，把整帧特征值写入 <paramref name="destination"/>。
    ///
    /// <para>
    /// 这是「分析帧率和渲染帧率对不上」这个问题的唯一正解。分析帧率通常
    /// 23~94 Hz，而渲染是 60 / 120 / 144 Hz，两者永远不整除。取最近的帧会让
    /// 数值一格一格跳；插值之后是连续变化。
    /// </para>
    ///
    /// <para>
    /// 零分配：只读内部数组，不新建任何对象。可以在渲染循环里每帧调用。
    /// </para>
    ///
    /// <para>
    /// ⚠ 线性插值会把尖峰抹成缓坡。这里之所以安全，是因为 <c>_values</c> 已经过
    /// 非对称平滑，本身就是连续量。拿原始电平（<see cref="GetLevels"/>）插值就会
    /// 丢打击感 —— 这也正是「瞬态要在提取阶段转成衰减曲线」的原因。
    /// </para>
    /// </summary>
    /// <param name="seconds">播放时间（秒）。负值夹到第 0 帧，超出时长夹到最后一帧。</param>
    /// <param name="destination">输出缓冲，长度必须大于等于 <see cref="BandCount"/>。</param>
    /// <exception cref="ArgumentException">缓冲太小。</exception>
    public void SampleValues(double seconds, Span<float> destination)
    {
        if (destination.Length < BandCount)
        {
            throw new ArgumentException(
                $"输出缓冲长度 {destination.Length} 小于频带数 {BandCount}。", nameof(destination));
        }

        if (FrameCount == 0)
        {
            destination[..BandCount].Clear();
            return;
        }

        // 换算成「帧位置」的连续坐标：整数部分是帧索引，小数部分是插值比例。
        double position = seconds * FrameRate;

        if (double.IsNaN(position) || position <= 0)
        {
            GetValues(0).CopyTo(destination);
            return;
        }

        if (position >= FrameCount - 1)
        {
            GetValues(FrameCount - 1).CopyTo(destination);
            return;
        }

        int lower = (int)Math.Floor(position);
        float weight = (float)(position - lower);

        ReadOnlySpan<float> a = GetValues(lower);
        ReadOnlySpan<float> b = GetValues(lower + 1);

        for (int i = 0; i < BandCount; i++)
        {
            destination[i] = a[i] + (b[i] - a[i]) * weight;
        }
    }

    /// <summary>
    /// 只取单个频带在某个时刻的插值结果。
    ///
    /// <para>
    /// 与 <see cref="SampleValues"/> 的区别：那个要填满整个缓冲（16 带就得算 16 个），
    /// 这个只读两个元素。映射层每帧只需要 4 个值（缩放 / 位移X / 位移Y / 旋转），
    /// 用这个能避免为了拿 1 个带而算满一整行。
    /// </para>
    ///
    /// <para>
    /// 零分配，可在渲染循环里每帧调用。
    /// </para>
    /// </summary>
    /// <param name="bandIndex">频带索引，范围 <c>[0, BandCount)</c>。</param>
    /// <param name="seconds">播放时间（秒）。越界会夹到首尾帧。</param>
    /// <exception cref="ArgumentOutOfRangeException">频带索引越界。</exception>
    public float SampleBandValue(int bandIndex, double seconds)
    {
        if ((uint)bandIndex >= (uint)BandCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(bandIndex), bandIndex, $"频带索引必须落在 [0, {BandCount - 1}] 区间内。");
        }

        if (FrameCount == 0)
        {
            return 0f;
        }

        double position = seconds * FrameRate;

        if (double.IsNaN(position) || position <= 0)
        {
            return _values[bandIndex];
        }

        if (position >= FrameCount - 1)
        {
            return _values[(FrameCount - 1) * BandCount + bandIndex];
        }

        int lower = (int)Math.Floor(position);
        float weight = (float)(position - lower);

        // 帧主序布局：第 f 帧第 b 带位于 f * BandCount + b
        float a = _values[lower * BandCount + bandIndex];
        float b = _values[(lower + 1) * BandCount + bandIndex];

        return a + (b - a) * weight;
    }

    /// <summary>统一的帧索引边界检查，把三处重复的代码收拢到一处。</summary>
    private void ValidateFrameIndex(int frameIndex)
    {
        if ((uint)frameIndex >= (uint)FrameCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(frameIndex), frameIndex, $"帧索引必须落在 [0, {FrameCount - 1}] 区间内。");
        }
    }
}
