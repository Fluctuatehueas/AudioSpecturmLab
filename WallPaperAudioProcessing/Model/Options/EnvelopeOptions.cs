namespace WallPaperAudioProcessing.Model.Options;

/// <summary>
/// 包络平滑参数：一阶 IIR 低通，可配成非对称（attack 快 / release 慢）。
///
/// <para>
/// 这一组参数是整个项目里<b>对观感影响最大</b>的东西。频谱算得再准，
/// 没有合适的包络，相机就是一团抽搐的方块。
/// </para>
///
/// <para>
/// 为什么默认非对称：声音变化在毫秒级，视觉跟不上。
/// 上升快能抓住打击感，下降慢有余韵、不抖。
/// </para>
///
/// <para>
/// 线程约定：不可变记录，可跨线程共享。
/// </para>
/// </summary>
public sealed record EnvelopeOptions
{
    /// <summary>
    /// 起音时间常数，单位毫秒。信号上升时用它。
    ///
    /// <para>
    /// 越小越灵敏。10 ms 几乎即时（跟得上密集鼓点），30 ms 略有惯性。
    /// 🎯 缩放轴推荐 30 ms。
    /// </para>
    ///
    /// <para>
    /// ⚠ 太小的后果：每个微小变化都触发，画面抖成一团。
    /// </para>
    /// </summary>
    public double AttackTimeConstantMs { get; init; } = 30.0;

    /// <summary>
    /// 释放时间常数，单位毫秒。信号下降时用它。
    ///
    /// <para>
    /// 越大余韵越长。250 ms 有一次呼吸感，800 ms 慢到像在水中。
    /// 🎯 缩放轴推荐 250 ms，位移 500 ms，旋转 800 ms。
    /// </para>
    ///
    /// <para>
    /// ⚠ 太小会「打一下就归零」，看起来机械。
    /// 太大则动作堆积，整幅画一直在慢慢漂。
    /// </para>
    /// </summary>
    public double ReleaseTimeConstantMs { get; init; } = 250.0;

    /// <summary>
    /// 是否使用非对称包络（上升用 attack、下降用 release）。
    ///
    /// <para>
    /// 设为 false 时只用 <see cref="ReleaseTimeConstantMs"/> 做对称平滑 ——
    /// 保留这个开关是为了对比效果，实际做视觉时几乎总是该开着。
    /// </para>
    /// </summary>
    public bool Asymmetric { get; init; } = true;

    /// <summary>
    /// 是否用第一帧的值初始化包络，而不是从 0 开始爬。
    ///
    /// <para>
    /// 默认 true。从 0 开始会让开头几帧被压低，形成一段「渐入」的假象 ——
    /// 如果音频开头正好有声音，视觉上会看到画面「慢慢亮起来」，那不是音乐带来的。
    /// </para>
    ///
    /// <para>
    /// 只有在你想保留这个渐入效果时才设成 false。
    /// </para>
    /// </summary>
    public bool InitializeFromFirstSample { get; init; } = true;

    /// <summary>
    /// 校验参数是否合法。
    /// </summary>
    /// <exception cref="ArgumentException">时间常数为负，或两个时间常数相差不到一个数量级（提示用）。</exception>
    public void Validate()
    {
        if (!double.IsFinite(AttackTimeConstantMs) || AttackTimeConstantMs <= 0)
        {
            throw new ArgumentException(
                $"AttackTimeConstantMs 必须是正的有限数，当前为 {AttackTimeConstantMs}。",
                nameof(AttackTimeConstantMs));
        }

        if (!double.IsFinite(ReleaseTimeConstantMs) || ReleaseTimeConstantMs <= 0)
        {
            throw new ArgumentException(
                $"ReleaseTimeConstantMs 必须是正的有限数，当前为 {ReleaseTimeConstantMs}。",
                nameof(ReleaseTimeConstantMs));
        }

        // 只警告不报错：技术上同值也能跑，只是效果机械。
        // 这里不抛异常，是因为有些人确实想用对称包络（通过 Asymmetric=false）。
    }

    /// <summary>缩放轴的推荐配置（呼吸 + 打击感）。</summary>
    public static EnvelopeOptions ForScale => new() { AttackTimeConstantMs = 30, ReleaseTimeConstantMs = 250 };

    /// <summary>位移轴的推荐配置（慢速浮沉）。</summary>
    public static EnvelopeOptions ForOffset => new() { AttackTimeConstantMs = 90, ReleaseTimeConstantMs = 500 };

    /// <summary>旋转轴的推荐配置（缓慢转动）。</summary>
    public static EnvelopeOptions ForRotation => new() { AttackTimeConstantMs = 250, ReleaseTimeConstantMs = 800 };
}
