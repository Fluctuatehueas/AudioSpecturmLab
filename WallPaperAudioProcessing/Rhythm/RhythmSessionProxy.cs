namespace WallPaperAudioProcessing.Rhythm;

/// <summary>
/// 律动事件源的「稳定端点」：消费者只订阅一次，底层会话可以随时被换掉。
///
/// <para>
/// 🎯 为什么需要它：<see cref="RhythmSession"/> 是「一段音频 + 一份分析数据」的产物，
/// 换歌就必须重建。如果每个 <see cref="RhythmBehaviour"/> 都直接订阅 Session，
/// 那么换歌时所有对象都要重新拿引用、重新订阅，漏一个就再也收不到事件。
/// </para>
///
/// <para>
/// 代理的用法是「订阅代理，代理订阅会话」：换歌时只把代理的目标从旧会话
/// 切到新会话，外部订阅者完全无感。切换本身是原子的；如果 Update 与切换
/// 跨线程并发，切换瞬间可能还有一帧旧会话的事件在途，下一帧起就是新会话。
/// </para>
///
/// <para>
/// ⚠ 转发是<b>同步</b>的：会话在哪个线程上 <c>Update</c>，事件就在哪个线程上回调。
/// 代理只做目标切换，不做线程调度。
/// </para>
/// </summary>
internal sealed class RhythmSessionProxy : IRhythmEventSource
{
    private readonly Lock _gate = new();
    private RhythmSession? _target;

    /// <inheritdoc />
    public event EventHandler<RhythmFrameEventArgs>? Frame;

    /// <inheritdoc />
    public event EventHandler<RhythmAxisChangedEventArgs>? AxisChanged;

    /// <inheritdoc />
    public event EventHandler<RhythmImpulseEventArgs>? Impulse;

    /// <inheritdoc />
    public event EventHandler<RhythmSeekEventArgs>? Seeked;

    /// <inheritdoc />
    public event EventHandler? Completed;

    /// <summary>
    /// 把代理指向新的会话；传 null 表示「当前没有音频」。
    /// 旧会话会被退订，新会话会被订阅，外部订阅者列表保持不变。
    /// </summary>
    /// <param name="target">新的会话，或 null。</param>
    internal void SetTarget(RhythmSession? target)
    {
        lock (_gate)
        {
            if (ReferenceEquals(_target, target))
            {
                return;
            }

            Detach(_target);
            _target = target;
            Attach(_target);
        }
    }

    private void Attach(RhythmSession? session)
    {
        if (session is null)
        {
            return;
        }

        session.Frame += HandleFrame;
        session.AxisChanged += HandleAxisChanged;
        session.Impulse += HandleImpulse;
        session.Seeked += HandleSeeked;
        session.Completed += HandleCompleted;
    }

    private void Detach(RhythmSession? session)
    {
        if (session is null)
        {
            return;
        }

        session.Frame -= HandleFrame;
        session.AxisChanged -= HandleAxisChanged;
        session.Impulse -= HandleImpulse;
        session.Seeked -= HandleSeeked;
        session.Completed -= HandleCompleted;
    }

    private void HandleFrame(object? sender, RhythmFrameEventArgs e) => Frame?.Invoke(this, e);

    private void HandleAxisChanged(object? sender, RhythmAxisChangedEventArgs e) => AxisChanged?.Invoke(this, e);

    private void HandleImpulse(object? sender, RhythmImpulseEventArgs e) => Impulse?.Invoke(this, e);

    private void HandleSeeked(object? sender, RhythmSeekEventArgs e) => Seeked?.Invoke(this, e);

    private void HandleCompleted(object? sender, EventArgs e) => Completed?.Invoke(this, e);
}

/// <summary>
/// 进程级共享的律动代理。Core 负责往里换会话，消费者只拿
/// <see cref="Source"/> 订阅一次即可。
///
/// <para>
/// 之所以单独抽一个静态宿主，而不是让 <see cref="RhythmBehaviour"/> 直接依赖 Core：
/// 这样 Rhythm 层不依赖 Core，Core 反过来引用 Rhythm 的会话与代理 ——
/// 依赖方向保持单向，也方便以后把 Rhythm 层单独拿出去复用。
/// </para>
///
/// <para>
/// 与 <c>AudioProcessCore</c> 一样是进程级单例：一个进程内只有一个「当前音频」，
/// 多个播放器实例应通过 <c>AudioProcessor</c> 的共享引擎语义来理解这一点。
/// </para>
/// </summary>
internal static class RhythmSessionHub
{
    private static readonly RhythmSessionProxy SharedProxy = new();

    /// <summary>稳定的律动事件源；即使当前没有打开音频也可以安全订阅。</summary>
    internal static IRhythmEventSource Source => SharedProxy;

    /// <summary>由 Core 在打开 / 关闭音频时调用。</summary>
    /// <param name="session">当前会话，或 null。</param>
    internal static void SetSession(RhythmSession? session) => SharedProxy.SetTarget(session);
}
