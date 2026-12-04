using WallPaperAudioProcessing.Model.Records;

namespace WallPaperAudioProcessing.Rhythm;

/// <summary>
/// 律动消费端的模板基类：自动订阅事件源，把事件分派到「轴级钩子」，
/// 派生类只 override 自己关心的那几个方法。
///
/// <para>
/// 🎯 适合这种场景：一个类本身就代表「会律动的对象」（卡片、图层、相机），
/// 希望把律动逻辑写在类内部，而不是外面挂一堆委托。
/// </para>
///
/// <code>
/// public sealed class AlbumCover : RhythmBehaviour
/// {
///     // 无参构造：自动接入 Core 的全局律动代理，换歌时不需要重新订阅。
///     public AlbumCover() { }
///
///     protected override void OnScaleChanged(double scale) =&gt; CoverScale = scale;
///     protected override void OnRotationChanged(double degrees) =&gt; CoverAngle = degrees;
///     protected override void OnImpulse(in RhythmImpulseEventArgs e)
///         =&gt; Glow = Math.Max(Glow, e.Strength);
/// }
/// </code>
///
/// <para>
/// 🎯 <b>两种接入方式</b>：无参构造接入进程级代理（推荐，配合
/// <c>AudioProcessor.Open</c> 使用，换音频时对象不必重建）；传
/// <see cref="IRhythmEventSource"/> 的构造用于单元测试或自己管理多个会话的场景。
/// </para>
///
/// <para>
/// ⚠ 不想用继承就用组合：<see cref="RhythmBinding"/> 可以把单个轴直接绑到
/// 属性上，互不干扰。继承与组合只选一个，别两边同时挂，否则同一个轴会更新两次。
/// </para>
///
/// <para>
/// ⚠ 钩子只在值<b>变化</b>时调用（首帧、跳转帧也不会补调），
/// 对象的初始状态请由派生类自己设好。
/// </para>
///
/// <para>
/// ⚠ 记得 Dispose（或 using）：基类在 Dispose 里退订事件，否则事件源会一直
/// 持有派生类实例，造成泄漏。
/// </para>
/// </summary>
public abstract class RhythmBehaviour : IDisposable
{
    private readonly IRhythmEventSource _source;
    private bool _disposed;

    /// <summary>
    /// 自动接入进程级律动代理：派生类不必关心当前播的是哪首歌。
    ///
    /// <para>
    /// 代理由 Core 在打开音频时切换目标、关闭音频时清空目标；
    /// 本对象只订阅一次，期间换多少次音频都仍然有效。
    /// 代理在拿到第一帧之前是空目标，事件自然为零，不需要额外判空。
    /// </para>
    ///
    /// <para>
    /// ⚠ 这是一个进程级单例入口（服务定位）：同一进程内只有一个「当前音频」。
    /// 需要独立会话（例如预览、测试、同时分析多条音轨）时，请改用
    /// <see cref="RhythmBehaviour(IRhythmEventSource)"/> 显式传入事件源。
    /// </para>
    /// </summary>
    protected RhythmBehaviour()
        : this(RhythmSessionHub.Source)
    {
    }

    /// <summary>
    /// 订阅一个明确的事件源。
    /// </summary>
    /// <param name="source">律动事件源，通常就是 <see cref="RhythmSession"/> 或其代理。</param>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> 为 null。</exception>
    protected RhythmBehaviour(IRhythmEventSource source)
    {
        ArgumentNullException.ThrowIfNull(source);

        _source = source;
        _source.Frame += HandleFrame;
        _source.AxisChanged += HandleAxisChanged;
        _source.Impulse += HandleImpulse;
        _source.Seeked += HandleSeeked;
        _source.Completed += HandleCompleted;
    }

    /// <summary>关联的事件源。</summary>
    protected IRhythmEventSource Source => _source;

    /// <summary>最近一帧的完整三轴变换，方便在钩子之间共享。</summary>
    protected VisualTransform CurrentTransform { get; private set; } = VisualTransform.Identity;

    /// <summary>每帧回调。需要完整三轴时 override 这个。</summary>
    /// <param name="frame">这一帧的时间、进度与变换。</param>
    protected virtual void OnFrame(in RhythmFrameEventArgs frame)
    {
    }

    /// <summary>
    /// 任一轴变化时的总入口。默认空实现；
    /// 轴级钩子（<see cref="OnScaleChanged"/> 等）由基类在调用完它之后分派。
    /// </summary>
    /// <param name="change">变化的轴、前后值与完整变换。</param>
    protected virtual void OnAxisChanged(in RhythmAxisChangedEventArgs change)
    {
    }

    /// <summary>缩放轴变化。值域通常 1.0~1.35。</summary>
    /// <param name="scale">当前缩放倍率。</param>
    protected virtual void OnScaleChanged(double scale)
    {
    }

    /// <summary>
    /// 位移轴变化。X / Y 任一变化都会回调，且总是同时给出两个分量。
    /// </summary>
    /// <param name="offsetX">水平位移，视口宽度比例。</param>
    /// <param name="offsetY">垂直位移，视口高度比例。</param>
    protected virtual void OnOffsetChanged(double offsetX, double offsetY)
    {
    }

    /// <summary>旋转轴变化。</summary>
    /// <param name="degrees">当前角度，正值顺时针。</param>
    protected virtual void OnRotationChanged(double degrees)
    {
    }

    /// <summary>某根轴出现瞬态（不是节拍）。适合做闪白、火花一类的触发效果。</summary>
    /// <param name="impulse">轴、强度与触发时刻。</param>
    protected virtual void OnImpulse(in RhythmImpulseEventArgs impulse)
    {
    }

    /// <summary>播放时间发生跳转（拖动进度条、循环回绕）。</summary>
    /// <param name="seek">跳转前后的时间。</param>
    protected virtual void OnSeek(in RhythmSeekEventArgs seek)
    {
    }

    /// <summary>播放到结尾。</summary>
    protected virtual void OnCompleted()
    {
    }

    private void HandleFrame(object? sender, RhythmFrameEventArgs e)
    {
        CurrentTransform = e.Transform;
        OnFrame(e);
    }

    private void HandleAxisChanged(object? sender, RhythmAxisChangedEventArgs e)
    {
        CurrentTransform = e.Transform;
        OnAxisChanged(e);

        switch (e.Axis)
        {
            case RhythmAxis.Scale:
                OnScaleChanged(e.Value);
                break;

            case RhythmAxis.OffsetX:
            case RhythmAxis.OffsetY:
                OnOffsetChanged(e.Transform.OffsetX, e.Transform.OffsetY);
                break;

            case RhythmAxis.Rotation:
                OnRotationChanged(e.Value);
                break;
        }
    }

    private void HandleImpulse(object? sender, RhythmImpulseEventArgs e)
    {
        CurrentTransform = e.Transform;
        OnImpulse(e);
    }

    private void HandleSeeked(object? sender, RhythmSeekEventArgs e) => OnSeek(e);

    private void HandleCompleted(object? sender, EventArgs e) => OnCompleted();

    /// <summary>退订事件源。重复调用无副作用。</summary>
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// 释放实现。派生类如果要清理自己的资源，override 后记得调用 base。
    /// </summary>
    /// <param name="disposing">是否由显式 Dispose 调用。</param>
    protected virtual void Dispose(bool disposing)
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (!disposing)
        {
            return;
        }

        _source.Frame -= HandleFrame;
        _source.AxisChanged -= HandleAxisChanged;
        _source.Impulse -= HandleImpulse;
        _source.Seeked -= HandleSeeked;
        _source.Completed -= HandleCompleted;
    }
}
