using WallPaperAudioProcessing.Model.Analysis;
using WallPaperAudioProcessing.Model.Options;

namespace WallPaperAudioProcessing.Utils;
/// <summary>
/// <see cref="BandPreset"/> 对应的实际频率边界数据。
///
/// <para>
/// 纯数据查表，不做任何计算。之所以放在 Model 层而不是 Dsp 层：
/// 这些是「参数定义」而不是「信号处理」，
/// 而且 <see cref="SpectrumAnalysisOptions"/> 需要引用它们，
/// 而 Model 不能反过来依赖 Core。
/// </para>
///
/// <para>
/// 线程约定：返回的都是静态只读数组，<b>不要修改</b> —— 改了会影响同进程内
/// 之后所有使用该预设的分析。需要定制请自己 new 一个 double[] 传给
/// <see cref="SpectrumAnalysisOptions.BandEdgesHertz"/>。
/// </para>
/// </summary>
public static class BandPresets
{
    /// <summary>三带边界：20 / 250 / 2000 / 8000 Hz。</summary>
    private static readonly double[] ThreeBandEdges = [20, 250, 2000, 8000];

    /// <summary>
    /// 六带边界：20 / 125 / 250 / 500 / 2000 / 5000 / 10000 Hz。
    ///
    /// <para>
    /// 按音乐成分切分而非等宽：低频段分得细（鼓和贝斯挤在下面），
    /// 中频段给足宽度（人声和旋律都在这里）。
    /// </para>
    /// </summary>
    private static readonly double[] SixBandEdges = [20, 125, 250, 500, 2000, 5000, 10000];

    /// <summary>
    /// 八带边界：20–20000 Hz 对数等分，公比约 2.3714。
    ///
    /// <para>
    /// 由 <c>20 × (20000/20)^(k/8)</c> 算出后取整。取整后每条边界仍严格递增，
    /// 但相邻带的比例不再完全相等（误差在 ±2% 内，听感上无差别）。
    /// </para>
    /// </summary>
    private static readonly double[] EightBandEdges =
        [20, 47, 112, 267, 632, 1500, 3557, 8434, 20000];

    /// <summary>
    /// 十六带边界：60–8000 Hz 几何等分，公比约 1.358。
    ///
    /// <para>
    /// 为「画频谱柱状图」设计，起点刻意从 60 Hz 而不是 20 Hz 开始。
    /// 理由见 <see cref="BandPreset.SixteenBand"/> 的说明 —— 低频起点定太低会让
    /// 前几根柱子各只有 1 个 bin，视觉上剧烈跳动。
    /// </para>
    /// </summary>
    private static readonly double[] SixteenBandEdges =
        MakeLogarithmicEdgesCore(60.0, 8000.0, 16);

    /// <summary>
    /// 按几何级数（对数等分）生成频带边界。
    ///
    /// <para>
    /// <c>edges[i] = low × (high/low)^(i/bandCount)</c>。
    /// 相邻边界的比值恒定，所以每根柱子在听感上「等宽」。
    /// </para>
    ///
    /// <para>
    /// ⚠ <b>起点不能随便定。</b>频率分辨率 <c>Δf = 采样率 / 窗长</c> 决定了
    /// 每个 bin 有多宽，而几何分带下第一带最窄。起点选低了会出现「一根柱子只覆盖
    /// 不到一个 bin」的情况，数值剧烈跳动，看得见但不代表音乐。
    /// 实测（24 kHz / 窗长 2048 / 16 带 / 20 Hz 起点）：第一带只有 1 个 bin；
    /// 改到 60 Hz 起点后还是 1 个，但覆盖范围从 20–24 Hz 变成 60–81 Hz，稳定得多。
    /// </para>
    ///
    /// <para>
    /// 经验法则：<c>起始频率 &gt;= 2 × Δf</c>。24 kHz / 窗长 2048 时 Δf = 11.7 Hz，
    /// 所以起点定在 24 Hz 以上；但为了柱子稳，实际推荐 60 Hz 起步。
    /// </para>
    /// </summary>
    /// <param name="lowHertz">最低频率（Hz），必须大于 0。</param>
    /// <param name="highHertz">最高频率（Hz），必须大于 <paramref name="lowHertz"/>。</param>
    /// <param name="bandCount">频带数量，必须大于 0。</param>
    /// <returns>长度为 <c>bandCount + 1</c> 的严格递增边界数组。</returns>
    /// <exception cref="ArgumentOutOfRangeException">参数不满足约束。</exception>
    public static double[] MakeLogarithmicEdges(double lowHertz, double highHertz, int bandCount)
    {
        if (!double.IsFinite(lowHertz) || lowHertz <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(lowHertz), lowHertz, "最低频率必须是正数（Hz）。");
        }

        if (!double.IsFinite(highHertz) || highHertz <= lowHertz)
        {
            throw new ArgumentOutOfRangeException(
                nameof(highHertz), highHertz, $"最高频率必须大于最低频率 {lowHertz} Hz。");
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(bandCount, 1);

        return MakeLogarithmicEdgesCore(lowHertz, highHertz, bandCount);
    }

    /// <summary>
    /// 几何分带的核心实现，不做参数校验（公开版校验后再调它）。
    /// </summary>
    private static double[] MakeLogarithmicEdgesCore(double lowHertz, double highHertz, int bandCount)
    {
        double ratio = Math.Pow(highHertz / lowHertz, 1.0 / bandCount);
        var edges = new double[bandCount + 1];
        double current = lowHertz;

        for (int i = 0; i <= bandCount; i++)
        {
            edges[i] = current;
            current *= ratio;
        }

        // 浮点累积误差可能让最后一项偏离目标值，显式钉回去。
        edges[bandCount] = highHertz;

        return edges;
    }

    /// <summary>
    /// 取某个预设的边界数组。
    ///
    /// <para>
    /// 返回的是<b>静态共享数组</b>，调用方只能读。这样避免每次分析都新建一个数组，
    /// 也避免「同一个预设在不同地方拿到不同副本」导致的比较困扰。
    /// </para>
    /// </summary>
    /// <param name="preset">频带预设。</param>
    /// <returns>严格递增的频率边界，长度等于「带数 + 1」。</returns>
    /// <exception cref="ArgumentOutOfRangeException">传入了未定义的枚举值。</exception>
    public static IReadOnlyList<double> GetEdges(BandPreset preset) => preset switch
    {
        BandPreset.ThreeBand => ThreeBandEdges,
        BandPreset.SixBand => SixBandEdges,
        BandPreset.EightBand => EightBandEdges,
        BandPreset.SixteenBand => SixteenBandEdges,
        _ => throw new ArgumentOutOfRangeException(
            nameof(preset),
            preset,
            $"未定义的频带预设，合法值：{nameof(BandPreset.ThreeBand)} / " +
            $"{nameof(BandPreset.SixBand)} / {nameof(BandPreset.EightBand)} / " +
            $"{nameof(BandPreset.SixteenBand)}。"),
    };

    /// <summary>
    /// 某个预设会产生多少个频带。
    /// </summary>
    /// <param name="preset">频带预设。</param>
    public static int GetBandCount(BandPreset preset) => GetEdges(preset).Count - 1;
}
