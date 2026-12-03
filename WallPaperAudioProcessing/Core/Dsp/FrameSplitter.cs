namespace WallPaperAudioProcessing.Core.Dsp;

/// <summary>
/// 分帧：把连续样本切成重叠的等长片段。
///
/// <para>
/// 这里刻意不做加窗、不做 FFT —— 只负责「哪几个样本属于第几帧」。
/// 把索引计算单独拎出来，是因为绝大多数 DSP bug 都出在索引上，
/// 而不是出在算法上。这样一旦帧数不对，范围一眼就能定位。
/// </para>
///
/// <para>
/// 线程约定：全部是纯静态方法，输入只读，无共享状态。
/// </para>
/// </summary>
public static class FrameSplitter
{
    /// <summary>
    /// 计算在给定样本数下能切出多少完整帧。
    ///
    /// <para>
    /// <c>帧数 = (样本数 − 窗长) / 帧移 + 1</c>（整除，向下取整）。
    /// </para>
    ///
    /// <para>
    /// 末尾不足一帧的样本会被丢弃，不补零。这是 STFT 的标准做法：
    /// 补零会造出一帧「半真半假」的数据，让结尾的能量看起来突然下降，
    /// 对律动映射是有害的。宁可少一帧。
    /// </para>
    ///
    /// <para>
    /// 举例验证（窗长 512、帧移 256）：
    /// <code>
    /// 样本数 1000 → (1000−512)/256 + 1 = 1 + 1 = 2 帧
    ///   帧 0 覆盖 [0, 512)，帧 1 覆盖 [256, 768)，剩余的 768..1000 被丢弃
    /// 样本数 512  → (512−512)/256 + 1 = 0 + 1 = 1 帧（刚好一帧）
    /// 样本数 511  → 不足一帧，返回 0
    /// </code>
    /// </para>
    /// </summary>
    /// <param name="sampleCount">可用的单声道样本总数。</param>
    /// <param name="windowSize">窗长（样本）。</param>
    /// <param name="hopSize">帧移（样本）。</param>
    /// <returns>完整的帧数，可能为 0。</returns>
    /// <exception cref="ArgumentOutOfRangeException">窗长或帧移小于 1。</exception>
    public static int CountFrames(int sampleCount, int windowSize, int hopSize)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(windowSize, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(hopSize, 1);

        if (sampleCount < windowSize)
        {
            return 0;
        }

        return (sampleCount - windowSize) / hopSize + 1;
    }

    /// <summary>
    /// 取第 <paramref name="frameIndex"/> 帧对应的样本切片，不复制。
    ///
    /// <para>
    /// 第 i 帧的起点是 <c>i × hopSize</c>，长度固定为 <c>windowSize</c>。
    /// 返回的是原数组上的视图，生命周期与原数组一致。
    /// </para>
    ///
    /// <para>
    /// ⚠ 调用前请先用 <see cref="CountFrames"/> 算出总帧数并校验索引，
    /// 否则这里的边界检查会抛异常（这是刻意的 —— 静默截断比抛异常难查得多）。
    /// </para>
    /// </summary>
    /// <param name="samples">单声道样本。</param>
    /// <param name="frameIndex">帧索引，从 0 开始。</param>
    /// <param name="windowSize">窗长（样本）。</param>
    /// <param name="hopSize">帧移（样本）。</param>
    /// <exception cref="ArgumentOutOfRangeException">帧索引越界，或窗长/帧移非法。</exception>
    public static ReadOnlySpan<float> GetFrame(
        ReadOnlySpan<float> samples,
        int frameIndex,
        int windowSize,
        int hopSize)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(windowSize, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(hopSize, 1);

        if (frameIndex < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(frameIndex), frameIndex, "帧索引不能为负。");
        }

        long start = (long)frameIndex * hopSize;

        if (start + windowSize > samples.Length)
        {
            throw new ArgumentOutOfRangeException(
                nameof(frameIndex),
                frameIndex,
                $"帧索引越界：第 {frameIndex} 帧需要样本 [{start}, {start + windowSize})，" +
                $"但只有 {samples.Length} 个样本。请先用 CountFrames 校验。");
        }

        return samples.Slice((int)start, windowSize);
    }
}
