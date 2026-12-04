namespace WallPaperAudioProcessing.Rhythm;

/// <summary>
/// 把一个律动轴组合绑定到任意属性上：不需要继承、不需要实现接口。
///
/// <para>
/// 🎯 适合「对象已经有自己的类型体系，不能/不想继承 <see cref="RhythmBehaviour"/>」的场合。
/// 一个会话可以挂任意多个绑定，每个绑定只管一根轴。
/// </para>
///
/// <code>
/// using var scaleBinding = RhythmBinding.Bind(
///     session,
///     RhythmAxis.Scale,
///     value =&gt; cover.Scale = value);
///
/// using var offsetBinding = RhythmBinding.Bind(
///     session,
///     RhythmAxis.OffsetX,
///     value =&gt; cover.OffsetX = value * 200,   // 视口比例 → 像素
///     value =&gt; value * 200);                  // 也可以把换算写在 transform 里
/// </code>
///
/// <para>
/// ⚠ 事件在调用 <c>Update</c> 的线程上同步触发。WPF 渲染循环里通常没问题；
/// 后台线程驱动时需要自己回归 UI 线程。
/// </para>
///
/// <para>
/// ⚠ 绑定只在轴<b>变化</b>时回调，不会补一次初始值；属性初始状态请自己设好。
/// </para>
/// </summary>
public sealed class RhythmBinding : IDisposable
{
    private readonly IRhythmEventSource _source;
    private readonly EventHandler<RhythmAxisChangedEventArgs> _handler;
    private bool _disposed;

    private RhythmBinding(
        IRhythmEventSource source,
        RhythmAxis axis,
        Action<double> apply,
        Func<double, double>? transform)
    {
        _source = source;
        _handler = (_, e) =>
        {
            if (e.Axis != axis)
            {
                return;
            }

            apply(transform is null ? e.Value : transform(e.Value));
        };

        _source.AxisChanged += _handler;
    }

    /// <summary>
    /// 创建一个绑定。
    /// </summary>
    /// <param name="source">律动事件源。</param>
    /// <param name="axis">要监听的轴。</param>
    /// <param name="apply">收到新值时执行的回调。</param>
    /// <param name="transform">可选的数值换算（例如视口比例 → 像素）；传 null 原样传递。</param>
    /// <returns>可释放的绑定；Dispose 后不再回调。</returns>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> 或 <paramref name="apply"/> 为 null。</exception>
    public static RhythmBinding Bind(
        IRhythmEventSource source,
        RhythmAxis axis,
        Action<double> apply,
        Func<double, double>? transform = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(apply);

        return new RhythmBinding(source, axis, apply, transform);
    }

    /// <summary>解除绑定。重复调用无副作用。</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _source.AxisChanged -= _handler;
    }
}
