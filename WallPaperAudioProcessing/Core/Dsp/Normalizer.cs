using WallPaperAudioProcessing.Model.Options;

namespace WallPaperAudioProcessing.Core.Dsp;

/// <summary>
/// 归一化：把特征值映射到固定区间，让不同素材的视觉强度可比。
///
/// <para>
/// 用<b>分位数</b>而不是最大值。这不是细节偏好，而是决定成败：
/// 一段音频里如果有个爆炸音效，最大值会被顶到天花板，其余部分全被压到
/// 0.1 以下，视觉上整首歌都没反应；反过来轻音乐用最大值归一化又恰好全程满格。
/// </para>
///
/// <para>
/// 线程约定：方法本身无共享状态，可并发调用。但同一个输入的处理是两遍扫描
/// （先求分位数、再缩放），中间不持有状态，所以整体可以并发。
/// </para>
/// </summary>
public static class Normalizer
{
    /// <summary>
    /// 计算分位数，用线性插值（与 numpy 的默认行为一致）。
    ///
    /// <para>
    /// ⚠ 本方法会<b>复制并排序</b>输入。5 万个元素排序约几毫秒，一次性开销，
    /// 可以接受。但不要在热路径里反复调用。
    /// </para>
    ///
    /// <para>
    /// 线性插值 vs 最近秩：对归一化用途来说差别很小，但线性插值的结果更稳定
    /// （不会因为样本数变化而跳变），且能直接和 numpy 对拍。
    /// </para>
    /// </summary>
    /// <param name="values">待统计的数值。空序列返回 0。</param>
    /// <param name="percentile">分位数，范围 [0, 100]。</param>
    /// <returns>分位数值。输入为空时返回 0。</returns>
    /// <exception cref="ArgumentOutOfRangeException">分位数越界或非有限。</exception>
    public static float Percentile(ReadOnlySpan<float> values, double percentile)
    {
        if (!double.IsFinite(percentile) || percentile < 0 || percentile > 100)
        {
            throw new ArgumentOutOfRangeException(
                nameof(percentile), percentile, "分位数必须落在 [0, 100] 区间内。");
        }

        if (values.IsEmpty)
        {
            return 0f;
        }

        // 复制后排序，不改输入。Span.Sort 在 .NET 5+ 可用。
        float[] sorted = values.ToArray();
        Array.Sort(sorted);

        if (sorted.Length == 1)
        {
            return sorted[0];
        }

        // 线性插值分位数：rank 落在 [0, n-1]，在相邻两个元素间插值。
        double rank = percentile / 100.0 * (sorted.Length - 1);
        int lower = (int)Math.Floor(rank);
        int upper = (int)Math.Ceiling(rank);

        if (lower == upper)
        {
            return sorted[lower];
        }

        double weight = rank - lower;
        return (float)(sorted[lower] + (sorted[upper] - sorted[lower]) * weight);
    }

    /// <summary>
    /// 分位数归一化：<c>y = clamp((x / P) 映射到 [Floor, Ceiling])</c>。
    ///
    /// <para>
    /// 映射：先算 <c>x / P</c>（结果通常在 0~1 附近，少数尖峰可能略超 1），
    /// 再夹到 [0, 1]，最后线性映射到 [Floor, Ceiling]。
    /// </para>
    ///
    /// <para>
    /// ⚠ <b>静音门限是必需的</b>。如果 <c>P &lt; SilenceGate</c>，说明这个序列整段几乎
    /// 没有信号（比如一段完全干净的录音的 8 kHz 以上频带），此时归一化会把底噪
    /// 放大到满格，视觉上表现为一条疯狂跳动的线，而音乐里根本没有对应内容。
    /// 遇到这种情况整条序列输出 <paramref name="floor"/> 而不是放大噪声。
    /// </para>
    /// </summary>
    /// <param name="input">原始值（非负）。</param>
    /// <param name="options">归一化参数。</param>
    /// <param name="floor">静音或未启用时的填充值。</param>
    /// <returns>与输入等长的新数组。</returns>
    public static float[] PercentileNormalize(
        ReadOnlySpan<float> input,
        NormalizationOptions options,
        float floor = 0f)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (input.IsEmpty)
        {
            return [];
        }

        if (!options.Enabled)
        {
            return input.ToArray();
        }

        options.Validate();

        float pivot = Percentile(input, options.Percentile);

        var output = new float[input.Length];

        // 静音门限：整段几乎没有信号，归一化只会放大噪声，直接填 floor。
        if (pivot <= options.SilenceGate)
        {
            output.AsSpan().Fill(floor);
            return output;
        }

        float span = options.Ceiling - options.Floor;
        float inversePivot = 1f / pivot;

        for (int i = 0; i < input.Length; i++)
        {
            // 先归一化到 [0,1] 并夹紧（尖峰超过分位数的部分会被裁掉，这是刻意的）。
            float normalized = input[i] * inversePivot;
            normalized = Math.Clamp(normalized, 0f, 1f);

            output[i] = options.Floor + normalized * span;
        }

        return output;
    }

    /// <summary>
    /// 对二维数据（帧 × 频带）逐带独立归一化，一步到位。
    ///
    /// <para>
    /// 内部会调用 <see cref="ComputeBandPivots"/> 再按基准缩放。
    /// 如果你需要拿到各带的分位基准（排查用），改用那两步版本。
    /// </para>
    /// </summary>
    /// <param name="input">扁平化的帧主序数据，长度必须是 <paramref name="bandCount"/> 的整数倍。</param>
    /// <param name="bandCount">频带数。</param>
    /// <param name="options">归一化参数。</param>
    /// <returns>与输入等长的新数组。</returns>
    public static float[] NormalizeBands(
        ReadOnlySpan<float> input,
        int bandCount,
        NormalizationOptions options)
    {
        // 返回 null 表示归一化被禁用，此时 NormalizeWithPivots 会原样返回副本。
        float[]? pivots = ComputeBandPivots(input, bandCount, options);
        return NormalizeWithPivots(input, bandCount, pivots, options);
    }

    /// <summary>
    /// 逐带计算归一化基准（分位数）。
    ///
    /// <para>
    /// ⚠ <b>必须逐带独立</b>，不能对整块数据统一算分位数。
    /// 三个频带的量级差一个数量级（高频带有 128 个 bin 取平均、低频带只有 5 个），
    /// 统一归一化会让高频带的分位数主导结果，低频带永远压在 0.05 以下。
    /// </para>
    ///
    /// <para>
    /// 返回 null 表示归一化被禁用 —— 调用方应跳过缩放。
    /// </para>
    /// </summary>
    /// <param name="input">扁平化的帧主序数据。</param>
    /// <param name="bandCount">频带数。</param>
    /// <param name="options">归一化参数。</param>
    /// <returns>长度等于 <paramref name="bandCount"/> 的分位数数组；归一化禁用时返回 null。</returns>
    /// <exception cref="ArgumentException">数据长度不是频带数的整数倍。</exception>
    public static float[]? ComputeBandPivots(
        ReadOnlySpan<float> input,
        int bandCount,
        NormalizationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (input.IsEmpty || !options.Enabled)
        {
            return null;
        }

        ValidateBandLayout(input.Length, bandCount);
        options.Validate();

        int frameCount = input.Length / bandCount;
        var pivots = new float[bandCount];
        var bandValues = new float[frameCount];

        for (int band = 0; band < bandCount; band++)
        {
            for (int frame = 0; frame < frameCount; frame++)
            {
                bandValues[frame] = input[frame * bandCount + band];
            }

            pivots[band] = Percentile(bandValues, options.Percentile);
        }

        return pivots;
    }

    /// <summary>
    /// 按已算好的分位基准逐带缩放，不重复统计分位数。
    ///
    /// <para>
    /// 静音门限的处理在这里：某带基准低于 <see cref="NormalizationOptions.SilenceGate"/>
    /// 时，该带全部输出 Floor，不做放大。
    /// </para>
    ///
    /// <para>
    /// ⚠ 逐带归一化的固有特性：每条带都会「用满」自己的 [Floor, Ceiling] 区间，
    /// 所以一个本来就很弱但高于门限的频带也会被放大到满格。
    /// 如果你想让各带的绝对量级保留，就别用逐带归一化 ——
    /// 用 <see cref="PercentileNormalize"/> 对整块数据做全局归一化，
    /// 然后接受低频带数值偏小。
    /// </para>
    /// </summary>
    /// <param name="input">扁平化的帧主序数据。</param>
    /// <param name="bandCount">频带数。</param>
    /// <param name="pivots">各带的分位基准，长度必须等于 <paramref name="bandCount"/>。</param>
    /// <param name="options">归一化参数。</param>
    /// <returns>与输入等长的新数组。</returns>
    /// <exception cref="ArgumentException">长度不匹配。</exception>
    public static float[] NormalizeWithPivots(
        ReadOnlySpan<float> input,
        int bandCount,
        ReadOnlySpan<float> pivots,
        NormalizationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (input.IsEmpty)
        {
            return [];
        }

        // 归一化被禁用，或调用方没给基准：原样返回副本。
        if (!options.Enabled || pivots.IsEmpty)
        {
            return input.ToArray();
        }

        ValidateBandLayout(input.Length, bandCount);

        if (pivots.Length != bandCount)
        {
            throw new ArgumentException(
                $"基准数组长度 {pivots.Length} 应等于频带数 {bandCount}。", nameof(pivots));
        }

        options.Validate();

        int frameCount = input.Length / bandCount;
        var output = new float[input.Length];
        float span = options.Ceiling - options.Floor;

        for (int band = 0; band < bandCount; band++)
        {
            float pivot = pivots[band];

            // 静音门限：整带无信号时输出 Floor，不放大底噪。
            bool isSilent = pivot <= options.SilenceGate;
            float inversePivot = isSilent ? 0f : 1f / pivot;

            for (int frame = 0; frame < frameCount; frame++)
            {
                int index = frame * bandCount + band;

                if (isSilent)
                {
                    output[index] = options.Floor;
                    continue;
                }

                float normalized = Math.Clamp(input[index] * inversePivot, 0f, 1f);
                output[index] = options.Floor + normalized * span;
            }
        }

        return output;
    }

    /// <summary>
    /// 数据长度必须能被频带数整除，否则是布局错误。收拢成一个方法避免三处重复。
    /// </summary>
    private static void ValidateBandLayout(int length, int bandCount)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(bandCount, 1);

        if (length % bandCount != 0)
        {
            throw new ArgumentException(
                $"数据长度 {length} 不是频带数 {bandCount} 的整数倍，布局有误。");
        }
    }
}
