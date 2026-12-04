using WallPaperAudioProcessing.Model.Records;

namespace WallPaperAudioProcessing.Rhythm;

/// <summary>
/// 每帧的律动快照。<c>Frame</c> 事件带上它。
///
/// <para>
/// 是 readonly struct：事件高频触发，值传递不产生堆分配。
/// </para>
/// </summary>
public readonly struct RhythmFrameEventArgs
{
    /// <summary>创建一帧事件参数。</summary>
    /// <param name="time">播放时间（秒）。</param>
    /// <param name="deltaTime">距上一帧的秒数。首帧和 seek 帧为 0。</param>
    /// <param name="progress">播放进度，0~1。</param>
    /// <param name="transform">这一帧的三轴变换。</param>
    /// <param name="isFirstFrame">是否是第一次 Update。</param>
    /// <param name="isSeek">这一帧是否由跳转产生。</param>
    public RhythmFrameEventArgs(
        double time,
        double deltaTime,
        double progress,
        VisualTransform transform,
        bool isFirstFrame,
        bool isSeek)
    {
        Time = time;
        DeltaTime = deltaTime;
        Progress = progress;
        Transform = transform;
        IsFirstFrame = isFirstFrame;
        IsSeek = isSeek;
    }

    /// <summary>播放时间（秒）。</summary>
    public double Time { get; }

    /// <summary>距上一帧的秒数。首帧和 seek 帧为 0。</summary>
    public double DeltaTime { get; }

    /// <summary>播放进度，0~1。</summary>
    public double Progress { get; }

    /// <summary>这一帧的三轴变换。</summary>
    public VisualTransform Transform { get; }

    /// <summary>是否是第一次 Update。</summary>
    public bool IsFirstFrame { get; }

    /// <summary>这一帧是否由跳转产生。</summary>
    public bool IsSeek { get; }
}

/// <summary>
/// 某个轴的值发生变化。<c>AxisChanged</c> 事件带上它。
/// </summary>
public readonly struct RhythmAxisChangedEventArgs
{
    /// <summary>创建一次轴变化事件参数。</summary>
    /// <param name="axis">发生变化的轴。</param>
    /// <param name="previousValue">变化前的值。</param>
    /// <param name="value">变化后的值。</param>
    /// <param name="transform">变化后的完整三轴变换。</param>
    public RhythmAxisChangedEventArgs(
        RhythmAxis axis,
        double previousValue,
        double value,
        VisualTransform transform)
    {
        Axis = axis;
        PreviousValue = previousValue;
        Value = value;
        Transform = transform;
    }

    /// <summary>发生变化的轴。</summary>
    public RhythmAxis Axis { get; }

    /// <summary>变化前的值。</summary>
    public double PreviousValue { get; }

    /// <summary>变化后的值。</summary>
    public double Value { get; }

    /// <summary>变化量，等于 <see cref="Value"/> − <see cref="PreviousValue"/>。</summary>
    public double Delta => Value - PreviousValue;

    /// <summary>变化后的完整三轴变换。</summary>
    /// <remarks>
    /// 位移有两个分量，<c>OffsetX</c> / <c>OffsetY</c> 任意一个变化时，
    /// 用这个拿到另一分量当前的值，不必自己缓存。
    /// </remarks>
    public VisualTransform Transform { get; }
}

/// <summary>
/// 某个轴出现了「瞬态」——值变化得足够快。<c>Impulse</c> 事件带上它。
///
/// <para>
/// ⚠ 这不是节拍检测。它只回答「这个轴刚才被猛地推了一下」，
/// 适合做闪白、火花、描边之类的触发效果；想严格踩点需要自己做过零率 / onset 检测。
/// </para>
/// </summary>
public readonly struct RhythmImpulseEventArgs
{
    /// <summary>创建一次瞬态事件参数。</summary>
    /// <param name="axis">产生瞬态的轴。</param>
    /// <param name="strength">强度，0~1（1 表示变化速率达到阈值的两倍以上）。</param>
    /// <param name="value">触发时该轴的值。</param>
    /// <param name="time">触发时间（秒）。</param>
    /// <param name="transform">触发时的完整三轴变换。</param>
    public RhythmImpulseEventArgs(
        RhythmAxis axis,
        double strength,
        double value,
        double time,
        VisualTransform transform)
    {
        Axis = axis;
        Strength = strength;
        Value = value;
        Time = time;
        Transform = transform;
    }

    /// <summary>产生瞬态的轴。</summary>
    public RhythmAxis Axis { get; }

    /// <summary>强度，0~1。</summary>
    public double Strength { get; }

    /// <summary>触发时该轴的值。</summary>
    public double Value { get; }

    /// <summary>触发时间（秒）。</summary>
    public double Time { get; }

    /// <summary>触发时的完整三轴变换。</summary>
    public VisualTransform Transform { get; }
}

/// <summary>
/// 播放时间发生了不连续跳转。<c>Seeked</c> 事件带上它。
/// </summary>
public readonly struct RhythmSeekEventArgs
{
    /// <summary>创建一次跳转事件参数。</summary>
    /// <param name="fromSeconds">跳转前的时间。</param>
    /// <param name="toSeconds">跳转后的时间。</param>
    public RhythmSeekEventArgs(double fromSeconds, double toSeconds)
    {
        FromSeconds = fromSeconds;
        ToSeconds = toSeconds;
    }

    /// <summary>跳转前的时间（秒）。</summary>
    public double FromSeconds { get; }

    /// <summary>跳转后的时间（秒）。</summary>
    public double ToSeconds { get; }
}
