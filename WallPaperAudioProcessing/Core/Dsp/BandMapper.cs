using WallPaperAudioProcessing.Model.Records;

namespace WallPaperAudioProcessing.Core.Dsp;

/// <summary>
/// 频带划分：把用户给的频率边界换算成 bin 索引范围，并计算每帧各带的电平。
///
/// <para>
/// 边界换算只在分析开始时做一次（结果存进 <see cref="FrequencyBand"/> 数组），
/// 之后每帧只需按预计算好的索引区间扫一遍幅度谱。
/// 把它和 FFT 分开，好处是「频带算错了」和「FFT 算错了」可以独立定位 ——
/// 前者表现为某几个带的数值离谱，后者表现为整条谱都不对。
/// </para>
///
/// <para>
/// 线程约定：全部是纯静态方法，无共享状态。<see cref="BuildBands"/> 返回的数组
/// 是新建的，调用方独占。
/// </para>
/// </summary>
internal static class BandMapper
{
    /// <summary>
    /// 把频率边界换算成各频带的 bin 索引范围。
    ///
    /// <para>
    /// 关键公式（两处都用 <c>ceil</c>）：
    /// <code>
    /// startBin = ceil(low  × FftSize / SampleRate)
    /// endBin   = ceil(high × FftSize / SampleRate) − 1
    /// </code>
    /// </para>
    ///
    /// <para>
    /// ⚠ <b>endBin 用 <c>floor(...) − 1</c> 是错的</b>，这是本节最容易写错的地方。
    /// 推导：要包含所有满足 <c>low ≤ k·Δf &lt; high</c> 的 k，
    /// 即 <c>low·K/Fs ≤ k &lt; high·K/Fs</c>，所以 endBin 是「严格小于右边那个数的最大整数」，
    /// 也就是 <c>ceil(x) − 1</c>。写成 <c>floor(x) − 1</c> 会漏掉频带内的最后一个 bin ——
    /// 低频带本来只有 5 个 bin，漏一个就是 20% 的误差，而且数值只会偏小、不会报错。
    /// </para>
    ///
    /// <para>
    /// 举例（Fs = 24000、FftSize = 512、Δf = 46.875 Hz，边界 20/250/2000/8000）：
    /// <code>
    /// Low:  start=ceil(0.4267)=1,  end=ceil(5.3333)−1=5   → 5 个 bin，覆盖 46.9–234.4 Hz
    /// Mid:  start=ceil(5.3333)=6,  end=ceil(42.6667)−1=42 → 37 个 bin，覆盖 281.3–1968.8 Hz
    /// High: start=ceil(42.6667)=43, end=ceil(170.6667)−1=170 → 128 个 bin，覆盖 2015.6–7968.8 Hz
    /// </code>
    /// 自检：三段 bin 数相加 5+37+128 = 170，应等于 High 的 endBin。
    /// </para>
    /// </summary>
    /// <param name="bandEdgesHertz">严格递增的频率边界，至少两个值。</param>
    /// <param name="fftSize">FFT 点数，决定 bin 频率间隔。</param>
    /// <param name="sampleRate">采样率（Hz）。</param>
    /// <param name="binCount">单边谱的 bin 总数，用于把索引夹到合法范围。</param>
    /// <returns>长度等于 <c>边界数 − 1</c> 的频带数组。</returns>
    internal static FrequencyBand[] BuildBands(
        IReadOnlyList<double> bandEdgesHertz,
        int fftSize,
        int sampleRate,
        int binCount)
    {
        ArgumentNullException.ThrowIfNull(bandEdgesHertz);

        if (bandEdgesHertz.Count < 2)
        {
            throw new ArgumentException("频率边界至少需要两个值。", nameof(bandEdgesHertz));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(fftSize, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(sampleRate, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(binCount, 1);

        double binSpacing = (double)sampleRate / fftSize;
        var bands = new FrequencyBand[bandEdgesHertz.Count - 1];

        for (int i = 0; i < bands.Length; i++)
        {
            double low = bandEdgesHertz[i];
            double high = bandEdgesHertz[i + 1];

            int startBin = (int)Math.Ceiling(low * fftSize / sampleRate);
            int endBin = (int)Math.Ceiling(high * fftSize / sampleRate) - 1;

            // 夹到合法范围：边界可能超出奈奎斯特，也可能整个落在 DC 之前。
            startBin = Math.Clamp(startBin, 0, binCount - 1);
            endBin = Math.Clamp(endBin, startBin, binCount - 1);

            // 边界超出奈奎斯特时，名义范围保留原值（便于诊断），实际覆盖由 bin 决定。
            string name = $"{low:0.#}-{high:0.#} Hz";

            bands[i] = new FrequencyBand(name, low, high, startBin, endBin, binSpacing);
        }

        return bands;
    }

    /// <summary>
    /// 计算一帧各频带的电平。
    ///
    /// <para>
    /// 定义：<c>level = sqrt(mean(|X[k]|²))</c>，即该频带内幅度谱的均方根。
    /// </para>
    ///
    /// <para>
    /// 为什么取<b>平均</b>而不是求和：高频带有一百多个 bin、低频带只有五个，
    /// 求和会让高频带的数值天然大一个数量级，三个轴之间根本没法比较。
    /// 取平均后各带量级接近，后续映射时只需微调幅度系数。
    /// </para>
    ///
    /// <para>
    /// 为什么开平方（取 RMS 而不是功率均値）：让数值量级和幅度谱一致。
    /// 功率均値在幅度小于 1 时会小得离谱（0.1² = 0.01），调试时看曲线很别扭。
    /// </para>
    ///
    /// <para>
    /// ⚠ 空频带（一个 bin 都没有）返回 0，不能让它走到除法。
    /// 这种情况在窗长过短、低频带落在 DC 附近时真的会发生。
    /// </para>
    /// </summary>
    /// <param name="magnitudes">该帧的单边幅度谱。</param>
    /// <param name="band">频带定义，提供预计算好的 bin 区间。</param>
    internal static float ComputeLevel(ReadOnlySpan<double> magnitudes, in FrequencyBand band)
    {
        int count = band.BinCount;

        if (count <= 0)
        {
            return 0f;
        }

        double sumOfSquares = 0.0;

        for (int k = band.StartBin; k <= band.EndBin; k++)
        {
            double m = magnitudes[k];
            sumOfSquares += m * m;
        }

        return (float)Math.Sqrt(sumOfSquares / count);
    }
}
