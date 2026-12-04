namespace WallPaperAudioProcessing.Rhythm;

/// <summary>
/// <see cref="IRhythmEventSource"/> 的链式绑定扩展。
///
/// <para>
/// 只是让调用处更短：
/// <c>session.Bind(RhythmAxis.Scale, v =&gt; Scale = v)</c>
/// 等价于
/// <c>RhythmBinding.Bind(session, RhythmAxis.Scale, v =&gt; Scale = v)</c>。
/// </para>
/// </summary>
public static class RhythmEventSourceExtensions
{
    /// <summary>把一个轴绑定到回调上。</summary>
    /// <param name="source">律动事件源。</param>
    /// <param name="axis">要监听的轴。</param>
    /// <param name="apply">收到新值时执行的回调。</param>
    /// <param name="transform">可选的数值换算；传 null 原样传递。</param>
    /// <returns>可释放的绑定。</returns>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> 或 <paramref name="apply"/> 为 null。</exception>
    public static RhythmBinding Bind(
        this IRhythmEventSource source,
        RhythmAxis axis,
        Action<double> apply,
        Func<double, double>? transform = null)
        => RhythmBinding.Bind(source, axis, apply, transform);
}
