using WallPaperAudioProcessing.Model.Analysis;

namespace WallPaperAudioProcessing.Model.Options;

/// <summary>
/// 归一化参数：把特征值映射到固定区间，让不同素材的视觉强度可比。
///
/// <para>
/// 默认用 95 分位数而不是最大值。原因：一个爆炸音效会把最大值顶到天花板，
/// 之后整首曲子都被压扁到几乎没反应；而轻音乐用最大值归一化又恰好相反 ——
/// 全程满格，没有起伏。
/// </para>
///
/// <para>
/// 线程约定：不可变记录，可跨线程共享。
/// </para>
/// </summary>
public sealed record NormalizationOptions
{
    /// <summary>
    /// 是否启用归一化。关掉后保留原始电平（量级随素材变化，不适合直接驱动视觉）。
    /// </summary>
    public bool Enabled { get; init; } = true;

    /// <summary>
    /// 用于确定「满刻度」的分位数，范围 (0, 100)。
    ///
    /// <para>
    /// 95 表示「忽略最高的 5% 极端值」。这个值越大，归一化越松、越容易被少数尖峰占据；
    /// 越小则越容易被中位数主导、动态被压缩。
    /// </para>
    ///
    /// <para>
    /// 🎯 95 是推荐起点。如果发现超过 30% 的帧值在 0.9 以上，说明太松，往 97 调；
    /// 如果超过 50% 在 0.1 以下，说明太紧，往 90 调。
    /// </para>
    /// </summary>
    public double Percentile { get; init; } = 95.0;

    /// <summary>归一化后的下限，默认 0。</summary>
    public float Floor { get; init; }

    /// <summary>归一化后的上限，默认 1。</summary>
    public float Ceiling { get; init; } = 1f;

    /// <summary>
    /// 静音门限。分位数低于这个值时就认为该频带整段几乎没有信号，整带归 0。
    ///
    /// <para>
    /// ⚠ 这个值不是可选项，是必需的。没有它会出现「噪声放大」：某个频带整段只有
    /// 极弱的底噪（比如 6 kHz 以上完全干净的录音），分位数归一化会把这个底噪
    /// 放大到满格，视觉上表现为一条疯狂跳动的线，而音乐里根本没有对应内容。
    /// </para>
    ///
    /// <para>
    /// 默认 1e-6，与 <see cref="AudioFileInfo.SilenceThreshold"/> 一致（约 −120 dBFS）。
    /// </para>
    /// </summary>
    public float SilenceGate { get; init; } = 1e-6f;

    /// <summary>
    /// 校验参数是否合法。
    /// </summary>
    /// <exception cref="ArgumentException">分位数不在 (0,100)，或上下限倒置，或门限为负。</exception>
    public void Validate()
    {
        if (Percentile <= 0 || Percentile >= 100)
        {
            throw new ArgumentException(
                $"Percentile 必须落在 (0, 100) 开区间内，当前为 {Percentile}。",
                nameof(Percentile));
        }

        if (!float.IsFinite(Floor) || !float.IsFinite(Ceiling))
        {
            throw new ArgumentException("Floor 与 Ceiling 必须是有限数。", nameof(Floor));
        }

        if (Ceiling <= Floor)
        {
            throw new ArgumentException(
                $"Ceiling（{Ceiling}）必须大于 Floor（{Floor}），否则映射区间为空。",
                nameof(Ceiling));
        }

        if (!float.IsFinite(SilenceGate) || SilenceGate < 0)
        {
            throw new ArgumentException(
                $"SilenceGate 必须是非负有限数，当前为 {SilenceGate}。",
                nameof(SilenceGate));
        }
    }

    /// <summary>不做归一化，保留原始值。</summary>
    public static NormalizationOptions Disabled => new() { Enabled = false };
}
