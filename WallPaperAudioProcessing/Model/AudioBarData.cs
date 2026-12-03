using WallPaperAudioProcessing.Core.Dsp;
using WallPaperAudioProcessing.Model.Records;
using WallPaperAudioProcessing.Model.Track;

namespace WallPaperAudioProcessing.Model;

/// <summary>
/// 可直接用于直方图/柱状图绑定的数据视图。
///
/// <para>
/// 它包装 <see cref="FeatureTrack"/> 的归一化结果，并额外提供「每根柱子的静态统计」。
/// 单独抽一层的理由：画图要的东西和调参要的东西不一样 ——
/// 画图只关心「第 i 帧第 b 根柱子多高」和「这根柱子的坐标范围」，
/// 不需要知道窗长、FFT 点数、平滑系数。
/// </para>
///
/// <para>
/// 线程约定：构造后不可变，可跨线程并发读取。
/// 所有热路径方法（<see cref="GetFrame"/>、<see cref="GetFrameTime"/>）零分配。
/// </para>
/// </summary>
public sealed class AudioBarData
{
    private readonly FeatureTrack _track;
    private readonly BarSummary[] _summaries;

    /// <summary>
    /// 由 <see cref="Core.AudioBundleBuilder"/> 构造。外部不要直接 new。
    /// </summary>
    /// <param name="track">特征轨道，必须是已归一化的。</param>
    internal AudioBarData(FeatureTrack track)
    {
        ArgumentNullException.ThrowIfNull(track);
        _track = track;
        _summaries = ComputeSummaries(track);

        var labels = new string[track.BandCount];

        for (int i = 0; i < labels.Length; i++)
        {
            labels[i] = track.Bands[i].Name;
        }

        Labels = labels;
    }

    /// <summary>柱子数量，等于频带数。</summary>
    public int BandCount => _track.BandCount;

    /// <summary>总帧数，即时间方向的采样点数。</summary>
    public int FrameCount => _track.FrameCount;

    /// <summary>帧率（Hz）。把时间换算成帧索引时用这个。</summary>
    public double FrameRate => _track.FrameRate;

    /// <summary>覆盖时长（秒）。</summary>
    public double Duration => _track.Duration;

    /// <summary>
    /// 每根柱子的标签，形如 <c>"60-81 Hz"</c>。顺序与数组下标一致。
    /// 可以直接绑到 <c>ItemsControl</c> 做图例。
    /// </summary>
    public IReadOnlyList<string> Labels { get; }

    /// <summary>
    /// 每根柱子的静态统计。这个可以直接绑 XAML 做图例或调试表格。
    ///
    /// <para>
    /// ⚠ <see cref="BarSummary.IsUnstable"/> 为 true 的柱子会明显抖动 ——
    /// 这是 FFT 分辨率的限制，不是 bug，调平滑只能掩盖、不能根除。
    /// </para>
    /// </summary>
    public IReadOnlyList<BarSummary> Summaries => _summaries;

    /// <summary>
    /// 取某一帧所有柱子的高度，长度等于 <see cref="BandCount"/>，值域 0~1。
    ///
    /// <para>
    /// 🎯 <b>渲染循环里每帧调这个。</b>返回内部数组切片，不复制、不分配，
    /// 适合在 60/120/144 Hz 的循环里反复调用。
    /// </para>
    ///
    /// <para>
    /// ⚠ 返回值只在下次调用同一索引前有效（其实就是内部数组的视图）。
    /// 要跨帧保留请用 <see cref="GetFrameCopy"/>。
    /// </para>
    /// </summary>
    /// <param name="frameIndex">帧索引，范围 <c>[0, FrameCount)</c>。</param>
    /// <exception cref="ArgumentOutOfRangeException">帧索引越界。</exception>
    public ReadOnlySpan<float> GetFrame(int frameIndex) => _track.GetValues(frameIndex);

    /// <summary>
    /// 取某一帧所有柱子的高度，返回<b>独立副本</b>。
    ///
    /// <para>
    /// 什么时候需要副本：要把它缓存起来、要跨线程传出去、
    /// 或者要直接塞进 <c>ObservableCollection&lt;float[]&gt;</c> 做绑定。
    /// 纯粹在渲染循环里读值不需要副本，用 <see cref="GetFrame"/> 更快。
    /// </para>
    /// </summary>
    /// <param name="frameIndex">帧索引，范围 <c>[0, FrameCount)</c>。</param>
    /// <exception cref="ArgumentOutOfRangeException">帧索引越界。</exception>
    public float[] GetFrameCopy(int frameIndex) => _track.GetValues(frameIndex).ToArray();

    /// <summary>
    /// 取第 <paramref name="bandIndex"/> 根柱子的完整时间序列（长度 = <see cref="FrameCount"/>）。
    ///
    /// <para>
    /// 用途：画静态波形、统计能量分布、导出 CSV。
    /// ⚠ 每次调用都新建数组，不要在渲染循环里调。
    /// </para>
    /// </summary>
    /// <param name="bandIndex">柱子索引，范围 <c>[0, BandCount)</c>。</param>
    /// <exception cref="ArgumentOutOfRangeException">柱子索引越界。</exception>
    public float[] GetBandSeries(int bandIndex)
    {
        if ((uint)bandIndex >= (uint)BandCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(bandIndex), bandIndex, $"柱子索引必须落在 [0, {BandCount - 1}] 区间内。");
        }

        var series = new float[FrameCount];
        _track.CopyBandSeries(bandIndex, series);
        return series;
    }

    /// <summary>
    /// 某一帧的中心时刻（秒）。
    ///
    /// <para>
    /// 🎯 对齐播放进度时用这个。分析窗的能量集中在中间，
    /// 用起点做时间戳会让整个视觉提前半个窗长（窗长 2048 时约 43 ms，肉眼可见）。
    /// </para>
    /// </summary>
    /// <param name="frameIndex">帧索引。</param>
    public double GetFrameTime(int frameIndex) => _track.GetFrameCenterTime(frameIndex);

    /// <summary>
    /// 把播放时间（秒）换算成最接近的帧索引，并夹到合法范围。
    ///
    /// <para>
    /// ⚠ <b>这是「取最近的帧」，不是插值。</b>分析帧率（如 23.4 Hz）和渲染帧率
    /// （60~144 Hz）对不上，所以高刷屏上会看到数值「一格一格跳」。
    /// 画柱子基本看不出来（本来该有惯性），但相机连续位移会明显感觉得到。
    /// 需要平滑过渡时请用 <see cref="GetInterpolatedFrame(double, Span{float})"/>。
    /// </para>
    /// </summary>
    /// <param name="seconds">播放时间，负值会被夹到 0，超出时长会被夹到最后一帧。</param>
    public int GetFrameIndexAt(double seconds)
    {
        if (double.IsNaN(seconds))
        {
            return 0;
        }

        int frame = (int)Math.Round(seconds * FrameRate);

        return Math.Clamp(frame, 0, Math.Max(0, FrameCount - 1));
    }

    /// <summary>
    /// 按播放时间做<b>线性插值</b>，结果写入 <paramref name="destination"/>。
    ///
    /// <para>
    /// 这是解决「分析帧率和渲染帧率对不上」的正解：相邻两帧之间按时间比例混合。
    /// 调用方提供一个长度等于 <see cref="BandCount"/> 的缓冲，每帧复用，
    /// 于是整个渲染循环零分配。
    /// </para>
    ///
    /// <para>
    /// <code>
    /// var buffer = new float[bars.BandCount];
    ///
    /// void OnRendering(object? s, EventArgs e)
    /// {
    ///     bars.GetInterpolatedFrame(playbackSeconds, buffer);
    ///     // buffer 就是这一渲染帧应该显示的柱子高度
    /// }
    /// </code>
    /// </para>
    ///
    /// <para>
    /// ⚠ 线性插值会把尖峰抹成缓坡。好在 <see cref="FeatureTrack"/> 里的值已经过
    /// 非对称平滑，本身就是连续量，所以这里不会有信息损失。
    /// 如果拿原始电平（<c>GetLevels</c>）来插值就会丢打击感 —— 这也正是
    /// 「瞬态要在提取阶段转成衰减曲线」的原因。
    /// </para>
    /// </summary>
    /// <param name="seconds">播放时间（秒）。负值夹到 0，超出时长夹到最后一帧。</param>
    /// <param name="destination">输出缓冲，长度必须大于等于 <see cref="BandCount"/>。</param>
    /// <exception cref="ArgumentException">缓冲太小。</exception>
    public void GetInterpolatedFrame(double seconds, Span<float> destination)
    {
        if (destination.Length < BandCount)
        {
            throw new ArgumentException(
                $"输出缓冲长度 {destination.Length} 小于柱子数 {BandCount}。", nameof(destination));
        }

        // 插值逻辑统一由 FeatureTrack 提供，避免两处各写一遍算出不同结果。
        _track.SampleValues(seconds, destination);
    }

    /// <summary>
    /// 按播放时间插值，返回新数组。便利重载，热路径请用
    /// <see cref="GetInterpolatedFrame(double, Span{float})"/> 复用缓冲。
    /// </summary>
    /// <param name="seconds">播放时间（秒）。</param>
    public float[] GetInterpolatedFrame(double seconds)
    {
        var result = new float[BandCount];
        GetInterpolatedFrame(seconds, result);
        return result;
    }

    /// <summary>
    /// 一次算完所有柱子的静态统计：最大值、均值、95 分位数。
    ///
    /// <para>
    /// 每根柱子都要遍历一遍全部帧，所以整体是 O(帧数 × 柱数)。
    /// 一万多帧、16 根柱子大约几十万次访问，几十毫秒量级，一次性开销。
    /// </para>
    /// </summary>
    private static BarSummary[] ComputeSummaries(FeatureTrack track)
    {
        int bandCount = track.BandCount;
        int frameCount = track.FrameCount;
        var summaries = new BarSummary[bandCount];
        var bandValues = new float[frameCount];

        for (int band = 0; band < bandCount; band++)
        {
            track.CopyBandSeries(band, bandValues);

            float max = 0f;
            double sum = 0.0;

            for (int i = 0; i < frameCount; i++)
            {
                float v = bandValues[i];
                sum += v;

                if (v > max)
                {
                    max = v;
                }
            }

            FrequencyBand definition = track.Bands[band];
            float mean = frameCount > 0 ? (float)(sum / frameCount) : 0f;
            float p95 = Normalizer.Percentile(bandValues, 95.0);

            summaries[band] = new BarSummary(
                definition.Name,
                definition.LowHertz,
                definition.HighHertz,
                definition.StartBin,
                definition.EndBin,
                max,
                mean,
                p95);
        }

        return summaries;
    }
}
