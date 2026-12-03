namespace WallPaperAudioProcessing.Model.Options;

/// <summary>
/// 单个视觉轴（缩放 / 位移 / 旋转）的映射规则。
///
/// <para>
/// 它回答一个问题：某一条频带的值，怎么变成一个视觉参数？
/// </para>
///
/// <code>
/// 频带值 ──► 软死区（smoothstep）──► 方向化（单极 / 导数）──► 幅度缩放 ──► 叠加静息值 ──► 夹取
///   0~1          0~1              0~1 或 −1~1        ×Amplitude      +Neutral      [Min,Max]
/// </code>
///
/// <para>
/// 线程约定：不可变记录，可跨线程共享。
/// </para>
/// </summary>
public sealed record AxisMapping
{
    /// <summary>
    /// 是否启用这个轴。关掉后输出恒为 <see cref="Neutral"/>。
    /// </summary>
    public bool Enabled { get; init; } = true;

    /// <summary>
    /// 驱动这个轴的频带索引。
    ///
    /// <para>
    /// ⚠ 必须小于实际频带数，否则 <see cref="Validate"/> 会抛异常。
    /// 换 <c>BandPreset</c> 之后这个索引的含义会变 ——
    /// 三带时 0/1/2 是低/中/高，十六带时 0/1/2 全是低频。
    /// </para>
    /// </summary>
    public int BandIndex { get; init; }

    /// <summary>
    /// 映射模式。决定这个轴能不能产生方向，详见 <see cref="AxisMode"/>。
    /// </summary>
    public AxisMode Mode { get; init; } = AxisMode.Unipolar;

    /// <summary>
    /// 满量程幅度。单位取决于轴：
    /// <list type="bullet">
    /// <item>缩放 —— 倍率，0.06 表示最大放大 6%</item>
    /// <item>位移 —— 视口比例，0.04 表示移动视口宽度的 4%</item>
    /// <item>旋转 —— 角度，8 表示最多 8°</item>
    /// </list>
    ///
    /// <para>
    /// ⚠ 这三个单位不同是刻意的：写死成像素会让不同分辨率下效果不一致，
    /// 写死成弧度会让调参时看不出「8 度」这种直觉数值。
    /// </para>
    /// </summary>
    public float Amplitude { get; init; }

    /// <summary>
    /// 静息输出值。频带完全安静时这个轴输出的值。
    ///
    /// <para>
    /// 缩放必须是 1.0（原尺寸），旋转和位移是 0（不偏移）。
    /// 改成别的值意味着「没音乐时画面也是歪的」，通常不是你想要的。
    /// </para>
    /// </summary>
    public float Neutral { get; init; }

    /// <summary>
    /// 软死区。特征值低于这个比例的输入被压到 0，避免安静段落里
    /// 数值的小抖动让画面持续微颤。
    ///
    /// <para>
    /// 🎯 默认 0.05。归一化后的特征值在安静段落通常落在 0~0.1，
    /// 死区设 0.05 能滤掉大部分底噪，又不会削掉真正的轻音。
    /// </para>
    ///
    /// <para>
    /// ⚠ 这里用的是 <b>smoothstep 软过渡</b>而不是硬截断。
    /// 硬截断会在阈值处产生导数突变，视觉上表现为「到了某个音量突然一跳」；
    /// 软过渡是 C1 连续的，看不出来。
    /// </para>
    /// </summary>
    public float DeadZone { get; init; } = 0.05f;

    /// <summary>
    /// 导数模式下的采样间隔（秒）。0 表示自动取 3 个分析帧间隔。
    ///
    /// <para>
    /// ⚠ <b>不要设得比分析帧间隔还小。</b>数据只在分析帧边界上更新，
    /// 窗口短于一帧时，间隔两端会随机落在同一帧或相邻帧上，差值在
    /// 「0」和「一整帧的跳变」之间来回摆 —— 输出表现为<b>抽一下停一下</b>，
    /// 而不是平滑地推动。
    /// </para>
    ///
    /// <para>
    /// 实测（23.44 Hz，帧间隔 42.7 ms）：窗口 30 ms 时变化率在 0~6.67/s 之间跳
    /// （真实值 4.69/s）；改成 3 帧（128 ms）后稳定在 4~6.25/s。
    /// </para>
    ///
    /// <para>
    /// 默认 0（自动）就是为了避开这个陷阱：它按实际的 <c>3 / FrameRate</c> 算，
    /// 无论分析帧率是 23 Hz 还是 94 Hz 都跨得过至少三帧。
    /// </para>
    /// </summary>
    public float DerivativeWindowSeconds { get; init; }

    /// <summary>
    /// 导数模式下「变化多快算满量程」，单位是「每秒变化多少特征值」。
    ///
    /// <para>
    /// 默认 6，含义是「特征值在约 1/6 秒内从 0 升到 1，就算满幅度」。
    /// 调大 → 需要更猛的攻击才推得动，动作变含蓄；
    /// 调小 → 轻轻一变就推满，动作变夸张。
    /// </para>
    ///
    /// <para>
    /// ⚠ 这个值要配合 <c>EnvelopeOptions</c> 一起看。attack 30 ms 的包络，
    /// 上升速度可达 30/s，远高于 6，所以鼓点一定会推满；
    /// 而 release 250 ms 对应约 4/s，回程只有 2/3 幅度 ——
    /// 这种「推得猛、回得缓」的落差正是打击感的来源。
    /// </para>
    /// </summary>
    public float ReferenceRate { get; init; } = 6f;

    /// <summary>输出下限。</summary>
    public float Min { get; init; } = float.NegativeInfinity;

    /// <summary>输出上限。</summary>
    public float Max { get; init; } = float.PositiveInfinity;

    /// <summary>
    /// 校验这个映射是否自洽。
    /// </summary>
    /// <param name="bandCount">当前特征轨道的频带数，用于检查 <see cref="BandIndex"/>。</param>
    /// <param name="axisName">轴的名字，只用于报错信息。</param>
    /// <exception cref="ArgumentException">参数非法。</exception>
    public void Validate(int bandCount, string axisName)
    {
        if (!Enabled)
        {
            return;
        }

        if (BandIndex < 0 || BandIndex >= bandCount)
        {
            throw new ArgumentException(
                $"{axisName} 的 BandIndex = {BandIndex} 超出范围，当前轨道只有 {bandCount} 条频带" +
                $"（合法值 0~{bandCount - 1}）。换了 BandPreset 之后索引含义会变，需要一起改。",
                nameof(BandIndex));
        }

        if (!float.IsFinite(Amplitude) || Amplitude < 0)
        {
            throw new ArgumentException(
                $"{axisName} 的 Amplitude 必须是非负有限数，当前为 {Amplitude}。", nameof(Amplitude));
        }

        if (!float.IsFinite(Neutral))
        {
            throw new ArgumentException(
                $"{axisName} 的 Neutral 必须是有限数，当前为 {Neutral}。", nameof(Neutral));
        }

        if (!float.IsFinite(DeadZone) || DeadZone < 0 || DeadZone >= 1)
        {
            throw new ArgumentException(
                $"{axisName} 的 DeadZone 必须落在 [0, 1) 内，当前为 {DeadZone}。" +
                "等于 1 会把所有输入都压成静息值。",
                nameof(DeadZone));
        }

        if (Mode == AxisMode.Derivative && (!float.IsFinite(ReferenceRate) || ReferenceRate <= 0))
        {
            throw new ArgumentException(
                $"{axisName} 用导数模式时 ReferenceRate 必须是正的有限数，当前为 {ReferenceRate}。" +
                "设成 0 会让输出恒为静息值。",
                nameof(ReferenceRate));
        }

        if (!float.IsFinite(DerivativeWindowSeconds) || DerivativeWindowSeconds < 0)
        {
            throw new ArgumentException(
                $"{axisName} 的 DerivativeWindowSeconds 必须是非负有限数，当前为 {DerivativeWindowSeconds}。",
                nameof(DerivativeWindowSeconds));
        }

        if (Max < Min)
        {
            throw new ArgumentException(
                $"{axisName} 的 Max（{Max}）小于 Min（{Min}），夹取区间为空。", nameof(Max));
        }
    }

    /// <summary>
    /// 缩放轴：低音一响，画面放大。
    ///
    /// <para>
    /// ⚠ <c>Min = 1.0</c> 是硬约束，不是随手填的。
    /// 壁纸铺满屏幕时，如果缩放小于 1，边缘会露出背景色 ——
    /// 视觉上是一闪一闪的黑边。所以这个轴只能放大、不能缩小。
    /// </para>
    /// </summary>
    public static AxisMapping ForScale => new()
    {
        BandIndex = 0,
        Mode = AxisMode.Unipolar,
        Amplitude = 0.20f,      // 最多放大 6%，再多会晕
        Neutral = 1.0f,
        DeadZone = 0.05f,
        Min = 1.0f,             // ← 绝不小于原尺寸
        Max = 1.35f,
    };

    /// <summary>
    /// 水平位移轴：随低频变化左右摆动。
    ///
    /// <para>
    /// 用导数模式，所以静息时自动回中，不会卡在某一侧。
    /// </para>
    /// </summary>
    public static AxisMapping ForOffsetX => new()
    {
        BandIndex = 1,
        Mode = AxisMode.Derivative,
        Amplitude = 0.035f,     // 视口宽度的 3.5%
        Neutral = 0f,
        DeadZone = 0.05f,
        Min = -0.10f,
        Max = 0.10f,
    };

    /// <summary>
    /// 垂直位移轴。<b>默认关闭</b> —— 上下摆动比左右更容易让人晕，
    /// 而且几秒后就会注意到画面在「呼吸」，观感反而变差。
    ///
    /// <para>
    /// 想要二维漂移时打开它，并给它一条独立的频带，
    /// 否则 X 和 Y 会同相位移动（斜着直线走），看起来是 bug 而不是效果。
    /// </para>
    /// </summary>
    public static AxisMapping ForOffsetY => ForOffsetX with
    {
        BandIndex = 2,
        Enabled = false,
        Amplitude = 0.025f,
        Min = -0.07f,
        Max = 0.07f,
    };

    /// <summary>
    /// 旋转轴：高音让画面轻微倾斜。
    ///
    /// <para>
    /// 幅度刻意压得很小（8°）。旋转超过 10° 会露出画布四角，
    /// 而壁纸的观看距离下超过 5° 就已经觉得「歪了」而不是「在动」。
    /// </para>
    /// </summary>
    public static AxisMapping ForRotation => new()
    {
        BandIndex = 2,
        Mode = AxisMode.Unipolar,
        Amplitude = 8f,         // 度
        Neutral = 0f,
        DeadZone = 0.08f,       // 高音带底噪更多，死区大一些
        Min = -10f,
        Max = 10f,
    };

    /// <summary>不启用任何映射，输出恒为 <paramref name="neutral"/>。</summary>
    /// <param name="neutral">静息值。</param>
    public static AxisMapping Disabled(float neutral = 0f) => new()
    {
        Enabled = false,
        Neutral = neutral,
        Amplitude = 0f,
    };
}
