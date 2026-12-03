using WallPaperAudioProcessing.Model.Analysis;
using WallPaperAudioProcessing.Utils;

namespace WallPaperAudioProcessing.Model.Options;

/// <summary>
/// 频谱分析的参数集合。所有字段都是 init-only，改参数请用 <c>with</c> 表达式。
///
/// <para>
/// 默认值对应的组合：24 kHz 采样、窗长 512、帧移 256（50% 重叠）、Hann 窗、
/// 三带（20 / 250 / 2000 / 8000 Hz）。这组参数得到 Δf = 46.875 Hz、帧率 93.75 Hz，
/// 详见 Docs/FramingAndWindows.md。
/// </para>
///
/// <para>
/// 有「三套并存」的设计：几何量（窗长、帧移、频带）既可以直接填数字，
/// 也可以用枚举预设。规则统一为 <b>预设优先</b> ——
/// 设了 <see cref="WindowSizePreset"/>、<see cref="Overlap"/>、<see cref="Bands"/> 就用预设，
/// 留空才回落到数字属性。想两种混用时请显式只给其中一种，不要都填。
/// </para>
///
/// <para>
/// 线程约定：不可变，可跨线程共享。但 <see cref="BandEdgesHertz"/> 是一个数组引用，
/// 拿出去之后不要往里写 —— 类型层面挡不住，靠约定。
/// </para>
/// </summary>
public sealed record SpectrumAnalysisOptions
{
    /// <summary>默认频带边界，单位为 Hz。四个边界定义三个带：[20,250) [250,2000) [2000,8000)。</summary>
    public static readonly IReadOnlyList<double> DefaultBandEdges = BandPresets.GetEdges(BandPreset.ThreeBand);

    /// <summary>
    /// 窗长，单位为样本。决定真实频率分辨率 <c>Fs / WindowSize</c>。
    ///
    /// <para>
    /// 默认 512 是在 24 kHz 采样下的选择，Δf = 46.875 Hz，低频带能分到 5 个 bin。
    /// 如果坚持用 48 kHz 原始采样率分析，这个值应该改成 1024，否则低频带只剩 2~3 个 bin。
    /// </para>
    ///
    /// <para>
    /// ⚠ 只有在 <see cref="WindowSizePreset"/> 为 null 时才生效。想避免填错非 2 的幂，
    /// 用 <see cref="WindowSizePreset"/> 枚举或 <see cref="ForWindow"/> 工厂方法更省心。
    /// </para>
    /// </summary>
    public int WindowSize { get; init; } = 512;

    /// <summary>
    /// 窗长预设。设了它就会覆盖 <see cref="WindowSize"/>。
    ///
    /// <para>
    /// 相比之下更推荐用这个：所有预设都是 2 的幂，不可能填出非法值。
    /// </para>
    ///
    /// <code>
    /// var options = new SpectrumAnalysisOptions { WindowSizePreset = FftWindowSize.Size1024 };
    /// </code>
    /// </summary>
    public FftWindowSize? WindowSizePreset { get; init; }

    /// <summary>
    /// 帧移，单位为样本。决定帧率 <c>Fs / HopSize</c>。
    ///
    /// <para>
    /// 默认 256 即 50% 重叠。⚠ 必须小于等于窗长，
    /// 大于它会导致样本被跳过、瞬态可能整帧丢失。
    /// </para>
    ///
    /// <para>
    /// ⚠ 只有在 <see cref="Overlap"/> 为 null 时才生效。
    /// 正常情况下建议用 <see cref="Overlap"/>，不用自己算帧移。
    /// </para>
    /// </summary>
    public int HopSize { get; init; } = 256;

    /// <summary>
    /// 帧移重叠率预设。设了它就会覆盖 <see cref="HopSize"/>。
    ///
    /// <para>
    /// 帧移会自动算成 <c>窗长 × (1 − 重叠率)</c>。改窗长时帧移跟着变，
    /// 不用手算，也不会出现「换了窗长忘了改帧移」这种错。
    /// </para>
    ///
    /// <code>
    /// var options = new SpectrumAnalysisOptions
    /// {
    ///     Window = FftWindowSize.Size1024,
    ///     Overlap = OverlapRatio.Half,   // 帧移自动 = 512
    /// };
    /// </code>
    /// </summary>
    public OverlapRatio? Overlap { get; init; }

    /// <summary>
    /// FFT 点数。填 0 表示与窗长相同（不补零，推荐）。
    ///
    /// <para>
    /// 填一个大于窗长的值即补零，bin 会变密、频谱曲线更平滑，
    /// 但**不提高真实分辨率** —— 这是最容易自我欺骗的地方，详见 Docs/Metrics.md。
    /// ⚠ 必须是 2 的幂。不确定就留 0。
    /// </para>
    /// </summary>
    public int FftSize { get; init; }

    /// <summary>
    /// 频带边界，严格递增，单位 Hz，至少两个值。
    /// N 个边界产生 N−1 个频带，区间为左闭右开。
    ///
    /// <para>
    /// ⚠ 只有在 <see cref="Bands"/> 为 null 时才生效。
    /// 想自己定制频带边界时才用它，否则用预设。
    /// </para>
    /// </summary>
    public IReadOnlyList<double> BandEdgesHertz { get; init; } = DefaultBandEdges;

    /// <summary>
    /// 频带预设。设了它就会覆盖 <see cref="BandEdgesHertz"/>。
    ///
    /// <para>
    /// 🎯 相机三轴律动用 <see cref="BandPreset.ThreeBand"/> 就够。
    /// 做频谱柱状图时换成 <see cref="BandPreset.SixBand"/> 或 <see cref="BandPreset.EightBand"/>。
    /// </para>
    /// </summary>
    public BandPreset? Bands { get; init; }

    /// <summary>
    /// 窗函数类型。默认 <see cref="WindowType.Hann"/>，一般不用改。
    ///
    /// <para>
    /// ⚠ 调参期间不要中途换窗：换窗会让所有特征的数值整体缩放
    /// （相干增益不同），之前调好的阈值全部作废。
    /// </para>
    /// </summary>
    public WindowType WindowFunction { get; init; } = WindowType.Hann;

    /// <summary>
    /// 是否加窗。默认开启。
    ///
    /// <para>
    /// ⚠ 这个开关是为了向后兼容保留的，新代码请直接用
    /// <see cref="WindowType.Rectangular"/> 表达「不加窗」。
    /// 设为 false 时等价于矩形窗，会覆盖 <see cref="WindowFunction"/>。
    /// </para>
    /// </summary>
    public bool ApplyWindow { get; init; } = true;

    /// <summary>
    /// 是否在分析前下混为单声道。默认开启。
    ///
    /// <para>
    /// 律动映射不需要声场信息，下混能省一半计算和内存。
    /// ⚠ 关掉它时会要求输入必须是单声道，否则直接抛异常 —— 因为
    /// 「对交错数组直接分帧」会把左右声道混进同一个分析窗，得到一个物理上无意义的频谱。
    /// </para>
    /// </summary>
    public bool DownmixToMono { get; init; } = true;

    /// <summary>实际使用的窗长。<see cref="WindowSizePreset"/> 非空时以它为准。</summary>
    public int EffectiveWindowSize =>
        WindowSizePreset is { } w ? (int)w : WindowSize;

    /// <summary>
    /// 实际使用的帧移。<see cref="Overlap"/> 非空时由重窗长与重叠率算出，否则用 <see cref="HopSize"/>。
    ///
    /// <para>
    /// 计算式：<c>round(窗长 × (1 − 重叠率/100))</c>，并夹到至少 1。
    /// 50% 重叠在偶数窗长下正好是一半，不会出现取整误差。
    /// </para>
    /// </summary>
    public int EffectiveHopSize
    {
        get
        {
            if (Overlap is not { } overlap)
            {
                return HopSize;
            }

            double factor = 1.0 - (int)overlap / 100.0;
            return Math.Max(1, (int)Math.Round(EffectiveWindowSize * factor));
        }
    }

    /// <summary>实际使用的 FFT 点数。<see cref="FftSize"/> 为 0 时回落到有效窗长。</summary>
    public int EffectiveFftSize => FftSize > 0 ? FftSize : EffectiveWindowSize;

    /// <summary>
    /// 实际使用的窗函数类型。<see cref="ApplyWindow"/> 为 false 时强制为矩形窗。
    /// </summary>
    public WindowType EffectiveWindowType =>
        ApplyWindow ? WindowFunction : WindowType.Rectangular;

    /// <summary>
    /// 实际使用的频带边界。<see cref="Bands"/> 非空时以预设为准，否则用 <see cref="BandEdgesHertz"/>。
    /// </summary>
    public IReadOnlyList<double> EffectiveBandEdges =>
        Bands is { } preset ? BandPresets.GetEdges(preset) : BandEdgesHertz;

    /// <summary>
    /// 快捷构造：只指定窗长和重叠率，其余用默认值。
    ///
    /// <para>
    /// 这是最常用的入口 —— 你通常只关心「窗长多大」和「重叠多少」，
    /// 而这两者之间还要手算帧移，容易出错。
    /// </para>
    ///
    /// <code>
    /// // 24 kHz 下等价于默认参数（窗长 512、帧移 256）
    /// var a = SpectrumAnalysisOptions.ForWindow(FftWindowSize.Size512);
    ///
    /// // 48 kHz 素材不降采样时该用的配置
    /// var b = SpectrumAnalysisOptions.ForWindow(FftWindowSize.Size1024);
    /// </code>
    /// </summary>
    /// <param name="window">窗长预设。</param>
    /// <param name="overlap">重叠率，默认 50%。</param>
    /// <returns>新的参数实例。</returns>
    public static SpectrumAnalysisOptions ForWindow(
        FftWindowSize window,
        OverlapRatio overlap = OverlapRatio.Half)
        => new() { WindowSizePreset = window, Overlap = overlap };

    /// <summary>
    /// 校验参数是否自洽。由分析器在动手前调用，失败时抛 <see cref="ArgumentException"/>。
    ///
    /// <para>
    /// 为什么不在属性 setter 里校验：init 属性逐个赋值的过程中间状态是合法的，
    /// 在 setter 里做交叉校验会误报（比如先设 FftSize 再设 WindowSize 的顺序问题）。
    /// </para>
    ///
    /// <para>
    /// ⚠ 校验的是<b>有效值</b>（<see cref="EffectiveWindowSize"/> 等）而不是原始属性。
    /// 所以用枚举预设时，即使 <see cref="WindowSize"/> 和 <see cref="HopSize"/> 里躺着
    /// 不相干的数字，也不会误报。
    /// </para>
    /// </summary>
    /// <exception cref="ArgumentException">任一参数不满足约束。</exception>
    public void Validate()
    {
        if (WindowSizePreset is { } windowEnum && !Enum.IsDefined(windowEnum))
        {
            throw new ArgumentException($"未定义的窗长预设：{windowEnum}。", nameof(WindowSizePreset));
        }

        if (Overlap is { } overlapEnum && !Enum.IsDefined(overlapEnum))
        {
            throw new ArgumentException($"未定义的重叠率预设：{overlapEnum}。", nameof(Overlap));
        }

        if (Bands is { } bandEnum && !Enum.IsDefined(bandEnum))
        {
            throw new ArgumentException($"未定义的频带预设：{bandEnum}。", nameof(Bands));
        }

        if (!Enum.IsDefined(WindowFunction))
        {
            throw new ArgumentException($"未定义的窗函数类型：{WindowFunction}。", nameof(WindowFunction));
        }

        int windowSize = EffectiveWindowSize;

        if (windowSize <= 0)
        {
            throw new ArgumentException($"有效窗长必须大于 0，当前为 {windowSize}。", nameof(WindowSize));
        }

        int hopSize = EffectiveHopSize;

        if (hopSize <= 0)
        {
            throw new ArgumentException($"有效帧移必须大于 0，当前为 {hopSize}。", nameof(HopSize));
        }

        // HopSize > 窗长 不会报错，只会静默漏样本，所以这里必须挡死。
        if (hopSize > windowSize)
        {
            throw new ArgumentException(
                $"有效帧移（{hopSize}）不能大于有效窗长（{windowSize}），否则会有样本被跳过、瞬态可能整帧丢失。",
                nameof(HopSize));
        }

        int fftSize = EffectiveFftSize;

        if (fftSize < windowSize)
        {
            throw new ArgumentException(
                $"FFT 点数（{fftSize}）不能小于窗长（{windowSize}），否则一帧样本装不下。",
                nameof(FftSize));
        }

        if (!IsPowerOfTwo(fftSize))
        {
            throw new ArgumentException(
                $"FFT 点数（{fftSize}）必须是 2 的幂，例如 256 / 512 / 1024 / 2048。",
                nameof(FftSize));
        }

        IReadOnlyList<double> edges = EffectiveBandEdges;

        if (edges is null || edges.Count < 2)
        {
            throw new ArgumentException(
                "频带边界至少需要两个值（N 个边界产生 N−1 个频带）。",
                nameof(BandEdgesHertz));
        }

        for (int i = 0; i < edges.Count; i++)
        {
            double edge = edges[i];

            if (!double.IsFinite(edge) || edge < 0)
            {
                throw new ArgumentException(
                    $"频带边界第 {i} 项 = {edge} 非法，必须是非负有限数。",
                    nameof(BandEdgesHertz));
            }

            if (i > 0 && edge <= edges[i - 1])
            {
                throw new ArgumentException(
                    $"频带边界必须严格递增，但 {edges[i - 1]} 之后的 {edge} 没有变大。",
                    nameof(BandEdgesHertz));
            }
        }
    }

    /// <summary>
    /// 判断是否 2 的幂。用位运算而不是循环取模，代价是一次比较。
    /// ⚠ 0 和负数在这里都返回 false，调用前不要假设入参为正。
    /// </summary>
    /// <param name="value">待判断的整数。</param>
    internal static bool IsPowerOfTwo(int value) => value > 0 && (value & (value - 1)) == 0;
}
