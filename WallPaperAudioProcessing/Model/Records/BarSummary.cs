namespace WallPaperAudioProcessing.Model.Records;

/// <summary>
/// 单根柱子的静态统计摘要。可以直接绑定到 XAML（所有属性都是只读值类型）。
///
/// <para>
/// 用途：图例、调试表格、「这根柱子是不是一直没信号」的快速判断。
/// 它不含时间维度，所以和实时跳动无关 —— 想画跳动柱请用
/// <see cref="AudioBarData.GetFrame"/>。
/// </para>
///
/// <para>
/// 线程约定：只读结构体，拷贝即传值。
/// </para>
/// </summary>
/// <param name="Label">可读名称，形如 <c>"60-81 Hz"</c>。</param>
/// <param name="LowHertz">名义频率下限。</param>
/// <param name="HighHertz">名义频率上限。</param>
/// <param name="StartBin">实际覆盖的第一个 bin 索引。</param>
/// <param name="EndBin">实际覆盖的最后一个 bin 索引。</param>
/// <param name="Max">该带在整条音频里的最大值（已平滑、已归一化）。</param>
/// <param name="Mean">该带的平均值。</param>
/// <param name="P95">该带的 95 分位数。</param>
public readonly record struct BarSummary(
    string Label,
    double LowHertz,
    double HighHertz,
    int StartBin,
    int EndBin,
    float Max,
    float Mean,
    float P95)
{
    /// <summary>该带覆盖的 bin 个数。</summary>
    public int BinCount => EndBin - StartBin + 1;

    /// <summary>
    /// 这根柱子覆盖的 bin 太少，数值会明显抖动。
    ///
    /// <para>
    /// 判据取「少于 3 个 bin」。1 个 bin 是纯粹的单点采样，2 个也只有两次机会，
    /// 都会随音乐的频谱细节剧烈跳动；3 个以上开始有平均效应，视觉上稳得住。
    /// </para>
    ///
    /// <para>
    /// ⚠ 这个属性为 true 不代表数据错了，只代表「这根柱子不好看」。
    /// 想改善只能加长窗长或抬高频率起点。
    /// </para>
    /// </summary>
    public bool IsUnstable => BinCount < 3;

    /// <summary>
    /// 诊断用的一行描述，适合直接写日志。
    /// </summary>
    public string Description =>
        $"{Label,-14} bin {StartBin,3}-{EndBin,3} ({BinCount,3})  " +
        $"max {Max:0.000}  mean {Mean:0.000}  p95 {P95:0.000}" +
        (IsUnstable ? "  ⚠ bin 太少" : string.Empty);
}
