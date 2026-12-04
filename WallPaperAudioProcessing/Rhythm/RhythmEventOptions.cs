namespace WallPaperAudioProcessing.Rhythm;

/// <summary>
/// 律动事件源的判定参数。
///
/// <para>
/// 默认值已经调到「大多数音乐开箱可用」：小幅漂移不会触发轴变化事件，
/// 明显的变化才发；瞬态要够猛才发脉冲；拖动进度条产生的跳变会被识别成 seek。
/// 只有当你觉得事件太密或太疏时才需要改这里。
/// </para>
///
/// <para>
/// 线程约定：不可变记录，可跨线程共享。
/// </para>
/// </summary>
public sealed record RhythmEventOptions
{
    /// <summary>
    /// 判定「轴的值变了」的阈值。单位随轴而变（缩放倍率、视口比例、角度）。
    /// 低于它的变化不发 <c>AxisChanged</c>，避免静止时被浮点噪声刷屏。
    /// </summary>
    public double ChangeEpsilon { get; init; } = 1e-4;

    /// <summary>
    /// 瞬态触发的阈值，单位是「每秒变化多少个满幅度」。
    ///
    /// <para>
    /// 例：缩放轴幅度是 0.06，某一帧（16 ms）涨了 0.012，则速率 =
    /// <c>0.012 / 0.06 / 0.016 = 12.5</c>。大于阈值（默认 2）就会发
    /// <c>Impulse</c>。除以幅度是为了让四个轴用同一个数字，不用分别调。
    /// </para>
    ///
    /// <para>
    /// 设为 0 或负数即关闭瞬态事件。
    /// </para>
    /// </summary>
    public double ImpulseThreshold { get; init; } = 2.0;

    /// <summary>
    /// 同一根轴两次瞬态事件之间的最小间隔（秒）。
    /// 瞬态通常会持续几十毫秒，没有冷却会每帧都报一次。
    /// </summary>
    public double ImpulseCooldownSeconds { get; init; } = 0.12;

    /// <summary>
    /// 正向跳变超过这个秒数就判定为 seek，不再当成正常推进。
    /// 负向跳变（往回拖）总是判定为 seek。
    /// </summary>
    public double SeekThresholdSeconds { get; init; } = 0.35;

    /// <summary>
    /// 判定「到达结尾」的容差（秒）。播放到结尾附近就发 <c>Completed</c>，
    /// 避免因为时长取整差几毫秒永远不触发。
    /// </summary>
    public double CompletionEpsilonSeconds { get; init; } = 0.02;

    /// <summary>
    /// 时间没推进、轴值也没变时，是否跳过 <c>Frame</c> 事件。
    /// 暂停状态下反复调用 <c>Update</c> 不会重复刷事件。
    /// </summary>
    public bool SkipDuplicateFrames { get; init; } = true;
}
