namespace WallPaperAudioProcessing.Model.Records;

/// <summary>
/// 一个频带在「bin 索引」上的实际覆盖范围。
///
/// <para>
/// 用户给的是频率边界（如 20 ~ 250 Hz），但 FFT 只能落在离散 bin 上，
/// 所以两者不会完全重合。这个类型同时保留「名义范围」和「实际覆盖范围」，
/// 排查「为什么低频带测到的是 47 Hz 而不是 20 Hz」时直接用得上。
/// </para>
///
/// <para>
/// 线程约定：只读结构体，拷贝即传值，无共享状态。
/// 由 <see cref="Core.Dsp.BandMapper"/> 在分析开始时一次性算好，之后整条轨道复用。
/// </para>
/// </summary>
/// <param name="Name">可读名称，形如 <c>"20-250 Hz"</c>，用于日志和控制台输出。</param>
/// <param name="LowHertz">名义下限，用户指定的值。</param>
/// <param name="HighHertz">名义上限，用户指定的值。</param>
/// <param name="StartBin">覆盖范围内第一个 bin 的索引（含）。</param>
/// <param name="EndBin">覆盖范围内最后一个 bin 的索引（含）。</param>
/// <param name="BinFrequencySpacing">相邻 bin 的频率间隔 <c>Fs / FftSize</c>，用于反算实际覆盖范围。</param>
public readonly record struct FrequencyBand(
    string Name,
    double LowHertz,
    double HighHertz,
    int StartBin,
    int EndBin,
    double BinFrequencySpacing)
{
    /// <summary>该频带包含的 bin 个数。<see cref="EndBin"/> 是闭区间右端，所以这里要 +1。</summary>
    public int BinCount => EndBin - StartBin + 1;

    /// <summary>
    /// 频带内一个 bin 都没有。
    ///
    /// <para>
    /// ⚠ 这是个真实会发生的情况：窗长太短时低频带可能完全落在 DC 附近而分不到有效 bin。
    /// 遇到时要返回 0 而不是让后续的「除以 bin 数」炸掉。
    /// </para>
    /// </summary>
    public bool IsEmpty => BinCount <= 0;

    /// <summary>实际覆盖的频率下限，等于 <c>StartBin × 间隔</c>。通常略高于 <see cref="LowHertz"/>。</summary>
    public double CoveredLowHertz => StartBin * BinFrequencySpacing;

    /// <summary>实际覆盖的频率上限，等于 <c>EndBin × 间隔</c>。通常略低于 <see cref="HighHertz"/>。</summary>
    public double CoveredHighHertz => EndBin * BinFrequencySpacing;

    /// <summary>
    /// 名义范围与实际覆盖的偏差描述，形如 <c>"名义 20-250 → 实际 46.9-234.4 Hz"</c>。
    /// 纯诊断用途，不参与计算。
    /// </summary>
    public string CoverageDescription =>
        IsEmpty
            ? $"名义 {LowHertz:0.#}-{HighHertz:0.#} Hz → 无可用 bin"
            : $"名义 {LowHertz:0.#}-{HighHertz:0.#} Hz → 实际 {CoveredLowHertz:0.#}-{CoveredHighHertz:0.#} Hz";
}
