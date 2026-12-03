using WallPaperAudioProcessing.Model.Options;
using WallPaperAudioProcessing.Model.Records;
using WallPaperAudioProcessing.Model.Track;

namespace WallPaperAudioProcessing.Core.Dsp;

/// <summary>
/// 三轴映射：把特征轨道变成每帧的视觉变换参数（缩放 / 位移 / 旋转）。
///
/// <para>
/// 🎯 这是整条链路的最后一段。上游负责「音频里有什么」，这里负责「画面怎么动」。
/// </para>
///
/// <para>
/// 线程约定：构造后只读，<see cref="Map"/> 可跨线程并发调用 —— 没有跨帧状态。
/// 单次调用零分配，可以在渲染循环里每帧调。
/// </para>
/// </summary>
public sealed class TransformMapper
{
    private readonly FeatureTrack _track;
    private readonly TransformMappingOptions _options;

    /// <summary>
    /// 导数模式在「未指定窗口」时使用的采样间隔（秒）：3 个分析帧间隔。
    /// </summary>
    private readonly double _autoDerivativeWindow;

    /// <summary>
    /// 导数窗口的下限（秒）：一个分析帧间隔。短于它两次采样会落在同一帧上，差值为 0。
    /// </summary>
    private readonly double _minimumDerivativeWindow;

    /// <summary>
    /// 构造映射器。
    ///
    /// <para>
    /// ⚠ 请在渲染循环<b>外层</b>构造一次，不要每帧 new ——
    /// 虽然构造很轻，但每帧 new 一个对象会成为 GC 压力。
    /// </para>
    /// </summary>
    /// <param name="track">已归一化的特征轨道。</param>
    /// <param name="options">映射配置。传 null 用默认三带配置。</param>
    /// <exception cref="ArgumentNullException">轨道为 null。</exception>
    /// <exception cref="ArgumentException">配置非法，或频带数与配置不匹配。</exception>
    public TransformMapper(FeatureTrack track, TransformMappingOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(track);

        _track = track;
        _options = options ?? new TransformMappingOptions();

        _options.Validate(track.BandCount);

        // 自动窗口 = 3 个分析帧间隔。
        // 为什么要用 FrameRate 算而不是写死：分析帧率随窗长和帧移变化（23~94 Hz）。
        // 窗口短于帧间隔时，t 和 t−Δ 会落在同一帧或相邻帧上，
        // 差值在「0」和「一整帧的跳变」之间来回摆，输出表现为抽一下停一下。
        // 实测（23.44 Hz / 帧间隔 42.7 ms / 真实变化率 4.69/s）：
        //   窗口 30 ms  → 变化率在 0~6.67/s 之间跳，标准差 2.96
        //   窗口 128 ms → 变化率稳定在 4~6.25/s，标准差 0.82
        double frameInterval = track.FrameRate > 0 ? 1.0 / track.FrameRate : 0.01;
        _autoDerivativeWindow = frameInterval * 3.0;
        _minimumDerivativeWindow = frameInterval;
    }

    /// <summary>本映射器使用的配置。排查「为什么位移不动」时对照它。</summary>
    public TransformMappingOptions Options => _options;

    /// <summary>作用到的特征轨道。</summary>
    public FeatureTrack Track => _track;

    /// <summary>
    /// 某个轴实际使用的导数采样间隔（秒）。
    ///
    /// <para>
    /// 配置填了就用配置（但不允许短于一个分析帧），填 0 用自动值（3 帧）。
    /// 公开出来是为了排查 —— 「位移抖动」最常见的原因就是窗口被设得太短。
    /// </para>
    /// </summary>
    /// <param name="mapping">该轴的配置。</param>
    public double GetDerivativeWindow(AxisMapping mapping)
    {
        ArgumentNullException.ThrowIfNull(mapping);

        return mapping.DerivativeWindowSeconds > 0
            ? Math.Max(mapping.DerivativeWindowSeconds, _minimumDerivativeWindow)
            : _autoDerivativeWindow;
    }

    /// <summary>
    /// 计算某个时刻的视觉变换。
    ///
    /// <para>
    /// 🎯 渲染循环里每帧调这个。返回结构体，零分配。
    /// </para>
    ///
    /// <code>
    /// var mapper = new TransformMapper(bundle.Features);
    ///
    /// void OnRendering(object? s, EventArgs e)
    /// {
    ///     var t = mapper.Map(playbackSeconds);
    ///     // t.Scale / t.OffsetX / t.OffsetY / t.RotationDegrees
    /// }
    /// </code>
    /// </summary>
    /// <param name="seconds">播放时间（秒）。越界会夹到首尾。</param>
    public VisualTransform Map(double seconds)
    {
        return new VisualTransform(
            MapAxis(_options.Scale, seconds, neutralWhenDisabled: 1f),
            MapAxis(_options.OffsetX, seconds, 0f),
            MapAxis(_options.OffsetY, seconds, 0f),
            MapAxis(_options.Rotation, seconds, 0f));
    }

    /// <summary>
    /// 计算某一分析帧的视觉变换。等价于
    /// <c>Map(track.GetFrameCenterTime(frameIndex))</c>。
    ///
    /// <para>
    /// 主要给「逐帧导出 / 做统计」用。渲染循环请用秒版本 ——
    /// 那里需要的是任意播放时刻，不是分析帧的整数索引。
    /// </para>
    /// </summary>
    /// <param name="frameIndex">帧索引，范围 <c>[0, FrameCount)</c>。</param>
    /// <exception cref="ArgumentOutOfRangeException">帧索引越界。</exception>
    public VisualTransform MapFrame(int frameIndex)
    {
        if ((uint)frameIndex >= (uint)_track.FrameCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(frameIndex), frameIndex,
                $"帧索引必须落在 [0, {_track.FrameCount - 1}] 区间内。");
        }

        return Map(_track.GetFrameCenterTime(frameIndex));
    }

    /// <summary>
    /// 单个轴的映射。整条链路的核心就在这十几行里。
    /// </summary>
    /// <param name="mapping">该轴的配置。</param>
    /// <param name="seconds">播放时间。</param>
    /// <param name="neutralWhenDisabled">轴被禁用时输出的值。</param>
    private float MapAxis(AxisMapping mapping, double seconds, float neutralWhenDisabled)
    {
        if (!mapping.Enabled)
        {
            return neutralWhenDisabled;
        }

        // 第一步：取特征值。已经是平滑过的 0~1 连续量。
        float value = _track.SampleBandValue(mapping.BandIndex, seconds);

        // 第二步：转成 −1~1 的「方向量」。单极性只能产 0~1，导数是 −1~1。
        float direction = mapping.Mode == AxisMode.Derivative
            ? ToDerivative(value, mapping, seconds)
            : value;

        // 第三步：软死区。用 smoothstep 而不是硬截断，
        // 硬截断会在阈值处产生导数突变，视觉上就是「到某个音量突然一跳」。
        float shaped = SoftGate(direction, mapping.DeadZone);

        // 第四步：叠加幅度和静息值，再夹取。
        float output = mapping.Neutral + shaped * mapping.Amplitude;

        return Math.Clamp(output, mapping.Min, mapping.Max);
    }

    /// <summary>
    /// 把当前值和「一小段时间之前」的值做差，估出变化速度，归一化到 −1~1。
    ///
    /// <para>
    /// 为什么用无状态差分而不是维护一个「上一帧」字段：
    /// 有状态就意味着依赖调用顺序 —— 拖动进度条跳转、循环回绕、多线程渲染
    /// 都会得到错误结果。两次采样虽然多读一次，但完全无副作用，任何时候调用
    /// 结果都一样（可重复、可并行）。
    /// </para>
    ///
    /// <para>
    /// 边界处（t &lt; window）会把 t−Δ 夹到 0，所以开头不会有突然的爆发。
    /// </para>
    /// </summary>
    /// <param name="value">当前时刻的特征值。</param>
    /// <param name="mapping">该轴配置。</param>
    /// <param name="seconds">当前时刻。</param>
    private float ToDerivative(float value, AxisMapping mapping, double seconds)
    {
        double window = GetDerivativeWindow(mapping);

        float previous = _track.SampleBandValue(mapping.BandIndex, seconds - window);

        // 每秒变化多少特征值。除以 window 让结果与窗口长度无关，
        // 否则改窗口就会顺带改变「灵敏度」，两个参数纠缠在一起没法单独调。
        float rate = (value - previous) / (float)window;

        return Math.Clamp(rate / mapping.ReferenceRate, -1f, 1f);
    }

    /// <summary>
    /// 软死区：把 <paramref name="deadZone"/> 以下的输入压到 0，
    /// 用 smoothstep 过渡保证 C1 连续。
    ///
    /// <para>
    /// 输入范围是 [−1, 1]（导数模式）或 [0, 1]（单极性）。
    /// 做法是取绝对值过门，再乘回符号 —— 这样正负两侧对称，
    /// 不会出现「往右推得动、往左推不动」这种不对称。
    /// </para>
    /// </summary>
    /// <param name="value">方向量，范围 [−1, 1]。</param>
    /// <param name="deadZone">死区起点，范围 [0, 1)。</param>
    private static float SoftGate(float value, float deadZone)
    {
        float magnitude = Math.Abs(value);

        if (magnitude <= deadZone)
        {
            return 0f;
        }

        // smoothstep：t²(3−2t)，在两端导数为 0。
        float t = (magnitude - deadZone) / (1f - deadZone);
        t = Math.Clamp(t, 0f, 1f);
        float eased = t * t * (3f - 2f * t);

        return value < 0 ? -eased : eased;
    }
}
