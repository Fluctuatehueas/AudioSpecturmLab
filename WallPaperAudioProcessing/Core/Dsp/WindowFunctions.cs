using WallPaperAudioProcessing.Model.Analysis;

namespace WallPaperAudioProcessing.Core.Dsp;

/// <summary>
/// 窗函数及其派生参数。
///
/// <para>
/// 为什么不直接用 FftSharp 自带的窗：它的 <c>Windows.Hanning</c> 有对称/周期两种模式，
/// 默认值随版本和调用方式变化，一旦搞错会导致频谱轻微不对称 —— 数值只差一点点，
/// 但和文献对拍时永远对不上，排查成本极高。自己实现这两行，分母用 <c>N</c> 还是
/// <c>N−1</c> 一目了然。
/// </para>
///
/// <para>
/// 线程约定：全部是纯静态方法，无共享状态，任意线程并发调用安全。
/// 但返回的数组是可变的，调用方拿到后不要交给别人去改。
/// </para>
/// </summary>
public static class WindowFunctions
{
    /// <summary>
    /// Hann 窗，<b>周期版</b>（分母为 <c>N</c>）。这是 STFT 分析该用的版本。
    ///
    /// <para>
    /// <c>w[n] = 0.5 · (1 − cos(2πn / N))</c>，n = 0 .. N−1。
    /// </para>
    ///
    /// <para>
    /// 旁瓣 −31 dB，主瓣宽度是矩形窗的 2 倍。通用首选：泄漏压得够低，
    /// 主瓣又没宽到把邻近频率糊掉。
    /// </para>
    ///
    /// <para>
    /// 自检：<c>sum(w) ≈ 0.5 · N</c>。这个数不对就说明用了对称版（会略大一点点），
    /// 或者分母写错了。见 <see cref="CoherentGain"/>。
    /// </para>
    /// </summary>
    /// <param name="size">窗长（样本数），必须大于 0。</param>
    /// <returns>长度等于 <paramref name="size"/> 的窗系数数组。</returns>
    /// <exception cref="ArgumentOutOfRangeException">窗长小于 1。</exception>
    public static double[] HannPeriodic(int size)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(size, 1);

        var window = new double[size];
        double denominator = size;

        for (int n = 0; n < size; n++)
        {
            window[n] = 0.5 * (1.0 - Math.Cos(2.0 * Math.PI * n / denominator));
        }

        return window;
    }

    /// <summary>
    /// Hann 窗，<b>对称版</b>（分母为 <c>N−1</c>）。
    ///
    /// <para>
    /// ⚠ 这是给<b>滤波器设计</b>用的，不是给 STFT 用的。做频谱分析请用
    /// <see cref="HannPeriodic"/>。两者差异很小（首尾各差一点点），
    /// 但用错会让频谱轻微不对称，且不会报任何错。
    /// </para>
    ///
    /// <para>
    /// 窗长为 1 时无法用 <c>N−1</c> 做分母，这里退化为全 1，与周期版一致。
    /// </para>
    /// </summary>
    /// <param name="size">窗长（样本数），必须大于 0。</param>
    public static double[] HannSymmetric(int size)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(size, 1);

        var window = new double[size];

        if (size == 1)
        {
            window[0] = 1.0;
            return window;
        }

        double denominator = size - 1;

        for (int n = 0; n < size; n++)
        {
            window[n] = 0.5 * (1.0 - Math.Cos(2.0 * Math.PI * n / denominator));
        }

        return window;
    }

    /// <summary>
    /// Hamming 窗，周期版。旁瓣 −43 dB，但远端滚降不如 Hann 快。
    ///
    /// <para>
    /// 适合「邻近的强信号泄漏很烦，但远处的不太在意」的情况。
    /// 一般音频分析 Hann 就够，这个留着备选。
    /// </para>
    /// </summary>
    /// <param name="size">窗长（样本数），必须大于 0。</param>
    public static double[] HammingPeriodic(int size)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(size, 1);

        var window = new double[size];

        for (int n = 0; n < size; n++)
        {
            window[n] = 0.54 - 0.46 * Math.Cos(2.0 * Math.PI * n / size);
        }

        return window;
    }

    /// <summary>
    /// 按枚举类型创建窗系数。这是给 <see cref="FftProcessor"/> 用的统一入口。
    ///
    /// <para>
    /// <see cref="WindowType.Rectangular"/> 返回<b>空数组</b>而不是全 1 数组 ——
    /// 这不是偷懒，是刻意为之：空数组让调用方可以走「不加窗」的快路径，
    /// 省掉每帧 N 次乘法。语义上「全 1 乘一遍」和「不乘」完全等价。
    /// </para>
    ///
    /// <para>
    /// ⚠ 调用方拿到空数组时要按「不加窗」处理，不能当成「窗长为 0」。
    /// </para>
    /// </summary>
    /// <param name="type">窗函数类型。</param>
    /// <param name="size">窗长（样本数），必须大于 0。</param>
    /// <returns>周期版窗系数；矩形窗返回空数组。</returns>
    /// <exception cref="ArgumentOutOfRangeException">窗长小于 1。</exception>
    /// <exception cref="ArgumentOutOfRangeException">传入了未定义的枚举值。</exception>
    public static double[] Create(WindowType type, int size)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(size, 1);

        return type switch
        {
            WindowType.Rectangular => [],
            WindowType.Hann => HannPeriodic(size),
            WindowType.Hamming => HammingPeriodic(size),
            WindowType.Blackman => BlackmanPeriodic(size),
            _ => throw new ArgumentOutOfRangeException(
                nameof(type),
                type,
                $"未定义的窗函数类型。合法值：{nameof(WindowType.Rectangular)} / " +
                $"{nameof(WindowType.Hann)} / {nameof(WindowType.Hamming)} / {nameof(WindowType.Blackman)}。"),
        };
    }

    /// <summary>
    /// Blackman 窗，周期版。旁瓣 −58 dB，主瓣宽度是矩形窗的 3 倍。
    ///
    /// <para>
    /// <c>w[n] = 0.42 − 0.5·cos(2πn/N) + 0.08·cos(4πn/N)</c>
    /// </para>
    ///
    /// <para>
    /// 泄漏压得比 Hann 低得多，代价是频率分辨率更差。适合「强信号旁边有个很弱的
    /// 成分要观察」的场合。做音乐能量映射没必要用。
    /// </para>
    ///
    /// <para>
    /// 相干增益 0.42，ENBW 约 1.73 bin。
    /// </para>
    /// </summary>
    /// <param name="size">窗长（样本数），必须大于 0。</param>
    public static double[] BlackmanPeriodic(int size)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(size, 1);

        var window = new double[size];

        for (int n = 0; n < size; n++)
        {
            double angle = 2.0 * Math.PI * n / size;
            window[n] = 0.42 - 0.5 * Math.Cos(angle) + 0.08 * Math.Cos(2.0 * angle);
        }

        return window;
    }

    /// <summary>
    /// 相干增益：窗函数对确定性信号（正弦）的平均衰减，等于窗系数的均值。
    ///
    /// <para>
    /// 标准值：矩形 1.00，Hann <b>0.50</b>，Hamming 0.54，Blackman 0.42。
    /// </para>
    ///
    /// <para>
    /// ⚠ 传入 <see cref="WindowType.Rectangular"/> 对应的空数组会抛异常 ——
    /// 矩形窗的相干增益按定义是 1.0，调用方应直接跳过除法，不要来算它。
    /// </para>
    ///
    /// <para>
    /// 用途有两个：一是把幅度谱还原成真实幅度（除以它），二是当作窗函数的自检手段 ——
    /// 拿 <see cref="HannPeriodic"/> 算出来的值应该非常接近 0.5。
    /// </para>
    ///
    /// <para>
    /// 🎯 本项目做视觉能量映射**不需要**补偿它。但要知道「换窗会导致特征整体缩放」，
    /// 所以调参期间不要中途换窗，否则之前调的所有阈值都作废。
    /// </para>
    /// </summary>
    /// <param name="window">窗系数。</param>
    /// <exception cref="ArgumentException">窗数组为空。</exception>
    public static double CoherentGain(ReadOnlySpan<double> window)
    {
        if (window.IsEmpty)
        {
            throw new ArgumentException("窗数组不能为空。", nameof(window));
        }

        double sum = 0.0;

        for (int i = 0; i < window.Length; i++)
        {
            sum += window[i];
        }

        return sum / window.Length;
    }

    /// <summary>
    /// 等效噪声带宽（ENBW），单位为 bin。窗函数对随机信号的有效带宽。
    ///
    /// <para>
    /// <c>ENBW = N · Σw² / (Σw)²</c>。标准值：矩形 1.00，Hann <b>1.50</b>，
    /// Hamming 1.36，Blackman 1.73。
    /// </para>
    ///
    /// <para>
    /// 用途：处理噪声类信号时除以它，否则幅度会偏高。
    /// ⚠ 忘了除会出现「白噪经过 Hann 窗后能量涨了 1.5 倍」的现象，
    /// 导致噪声段和乐音段的特征以错误的相对比例混合。
    /// </para>
    ///
    /// <para>
    /// 🎯 本项目的输入是音乐（确定性成分占主导），可以不管 ENBW。
    /// 但如果以后要处理环境音、风声这类素材，这里就得补上。
    /// </para>
    /// </summary>
    /// <param name="window">窗系数。</param>
    /// <exception cref="ArgumentException">窗数组为空，或求和为 0（窗全零）。</exception>
    public static double EquivalentNoiseBandwidth(ReadOnlySpan<double> window)
    {
        if (window.IsEmpty)
        {
            throw new ArgumentException("窗数组不能为空。", nameof(window));
        }

        double sum = 0.0;
        double sumOfSquares = 0.0;

        for (int i = 0; i < window.Length; i++)
        {
            sum += window[i];
            sumOfSquares += window[i] * window[i];
        }

        if (sum == 0.0)
        {
            throw new ArgumentException("窗系数之和为 0，无法计算 ENBW。", nameof(window));
        }

        return window.Length * sumOfSquares / (sum * sum);
    }
}
