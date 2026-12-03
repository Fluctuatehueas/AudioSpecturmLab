namespace WallPaperAudioProcessing.Model.Options;

/// <summary>
/// 三轴映射的完整配置：哪条频带驱动哪个轴、各轴多大、怎么回中。
///
/// <para>
/// 「三轴」是缩放 / 位移 / 旋转，其中位移有两个分量（X / Y），
/// 所以一共四组 <see cref="AxisMapping"/>。
/// </para>
///
/// <para>
/// 默认配置假设你用的是三带（低频 / 中频 / 高频）：
/// </para>
/// <list type="bullet">
/// <item>缩放 ← 第 0 带（低频，鼓点和贝斯）</item>
/// <item>水平位移 ← 第 1 带（中频）</item>
/// <item>旋转 ← 第 2 带（高频）</item>
/// <item>垂直位移 ← 关闭</item>
/// </list>
///
/// <para>
/// ⚠ 如果你改用 <c>BandPreset.SixteenBand</c> 画柱状图，<b>不要拿同一套映射去驱动相机</b> ——
/// 十六带时 0/1/2 全是低频（60~150 Hz），三个轴会被同一段低音同时拉动，
/// 看起来是「整幅画一起抽搐」。
/// </para>
///
/// <para>
/// ⚠ <b>这种情况不会报错。</b>索引 0/1/2 在任何 <c>bandCount ≥ 3</c> 的轨道上都合法，
/// 所以是静默的观感问题，不是异常。唯一的防线是
/// <see cref="Core.Dsp.TransformMapper"/> 的统计输出会提示索引偏窄。
/// 相机律动就该单独用三带分析一次，别复用画柱的轨道。
/// </para>
///
/// <para>
/// 线程约定：不可变记录，可跨线程共享。
/// </para>
/// </summary>
public sealed record TransformMappingOptions
{
    /// <summary>缩放轴。</summary>
    public AxisMapping Scale { get; init; } = AxisMapping.ForScale;

    /// <summary>水平位移轴。</summary>
    public AxisMapping OffsetX { get; init; } = AxisMapping.ForOffsetX;

    /// <summary>垂直位移轴。默认关闭。</summary>
    public AxisMapping OffsetY { get; init; } = AxisMapping.ForOffsetY;

    /// <summary>旋转轴。</summary>
    public AxisMapping Rotation { get; init; } = AxisMapping.ForRotation;

    /// <summary>
    /// 校验四组映射。
    /// </summary>
    /// <param name="bandCount">特征轨道的频带数。</param>
    /// <exception cref="ArgumentException">任一组参数非法。</exception>
    public void Validate(int bandCount)
    {
        Scale.Validate(bandCount, nameof(Scale));
        OffsetX.Validate(bandCount, nameof(OffsetX));
        OffsetY.Validate(bandCount, nameof(OffsetY));
        Rotation.Validate(bandCount, nameof(Rotation));
    }

    /// <summary>
    /// 给十六带这类「多带」轨道挑一组合理的索引。
    ///
    /// <para>
    /// 按比例分配：低频驱动缩放、中低驱动水平位移、中高驱动旋转。
    /// 不是最优解，但比默认的 0/1/2 好得多 —— 那个配置在十六带下会让三个轴
    /// 全被 60~150 Hz 支配，视觉上完全同步。
    /// </para>
    ///
    /// <para>
    /// ⚠ 这只是个起点。真正的调法是拿具体素材试，看哪个频带跟你的音乐最同步。
    /// </para>
    /// </summary>
    /// <param name="bandCount">频带数，至少要 3。</param>
    /// <exception cref="ArgumentOutOfRangeException">频带数小于 3。</exception>
    public static TransformMappingOptions ForBandCount(int bandCount)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(bandCount, 3);

        // 缩放取最低的（底鼓），位移取 1/3 处（中低），旋转取 2/3 处（中高）。
        // 用整数除法保证索引一定落在合法范围内。
        int scaleBand = 0;
        int offsetBand = Math.Clamp(bandCount / 3, 0, bandCount - 1);
        int rotationBand = Math.Clamp(bandCount * 2 / 3, 0, bandCount - 1);

        return new TransformMappingOptions
        {
            Scale = AxisMapping.ForScale with { BandIndex = scaleBand },
            OffsetX = AxisMapping.ForOffsetX with { BandIndex = offsetBand },
            OffsetY = AxisMapping.ForOffsetY,
            Rotation = AxisMapping.ForRotation with { BandIndex = rotationBand },
        };
    }

    /// <summary>
    /// 只保留缩放，位移和旋转全关。用于「先确认缩放对不对」的最小验证。
    /// </summary>
    public static TransformMappingOptions ScaleOnly => new()
    {
        OffsetX = AxisMapping.Disabled(),
        OffsetY = AxisMapping.Disabled(),
        Rotation = AxisMapping.Disabled(),
    };

    /// <summary>
    /// 全部关闭，输出恒为静止状态。用于 A/B 对比基线。
    /// </summary>
    public static TransformMappingOptions None => new()
    {
        Scale = AxisMapping.Disabled(neutral: 1f),
        OffsetX = AxisMapping.Disabled(),
        OffsetY = AxisMapping.Disabled(),
        Rotation = AxisMapping.Disabled(),
    };
}
