using System.Globalization;
using System.Text;
using WallPaperAudioProcessing.Core.Dsp;
using WallPaperAudioProcessing.Model;
using WallPaperAudioProcessing.Model.Analysis;
using WallPaperAudioProcessing.Model.Options;
using WallPaperAudioProcessing.Model.Records;
using WallPaperAudioProcessing.Model.Track;

namespace WallPaperAudioProcessing.Engine;

/// <summary>
/// 把 <see cref="AudioFileInfo"/> 渲染成控制台可读的文本。
///
/// <para>
/// 独立成静态类而不是塞进门面的原因：格式化逻辑后续还会被「导出报告到 txt」、
/// 「状态栏显示摘要」复用，绑在门面上就只能靠复制粘贴传播。
/// </para>
///
/// <para>
/// 线程约定：无状态，可被多线程并发调用。但传入同一个 TextWriter 时，
/// 输出内容会交错 —— 需要并发打印请各线程用自己的 StringWriter 再统一落盘。
/// </para>
/// </summary>
public static class AudioConsoleReporter
{
    /// <summary>分隔线宽度，按字符数算（中文占两列，所以实际视觉宽度会略宽）。</summary>
    private const int DividerWidth = 46;

    /// <summary>
    /// 打印完整信息。
    /// </summary>
    /// <param name="info">要渲染的信息快照。</param>
    /// <param name="writer">输出目标，调用方负责它的生命周期。</param>
    public static void Print(AudioFileInfo info, TextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(info);
        ArgumentNullException.ThrowIfNull(writer);

        string divider = new('─', DividerWidth);

        writer.WriteLine(divider);
        writer.WriteLine("音频文件信息");
        writer.WriteLine(divider);

        writer.WriteLine($"路径     : {info.FilePath}");
        writer.WriteLine($"大小     : {FormatBytes(info.FileSizeBytes)}");
        writer.WriteLine($"容器     : {info.SourceFormat.Container}");
        writer.WriteLine($"编码     : {info.SourceFormat.Encoding}");

        if (info.SourceFormat.BitsPerSample is { } bits)
        {
            writer.WriteLine($"源位深   : {bits}-bit");
        }

        if (info.SourceFormat.BitrateKbps is { } kbps)
        {
            writer.WriteLine($"码率     : {kbps} kbps");
        }

        writer.WriteLine();
        writer.WriteLine("解码后格式");
        writer.WriteLine(divider);
        writer.WriteLine($"采样率   : {info.SampleRate.ToString("N0", CultureInfo.InvariantCulture)} Hz");
        writer.WriteLine($"声道     : {info.ChannelLayout}");
        writer.WriteLine($"位深     : {info.DecodedBitsPerSample}-bit IEEE Float");
        writer.WriteLine($"帧数     : {info.SampleFrames.ToString("N0", CultureInfo.InvariantCulture)}");
        writer.WriteLine($"时长     : {FormatDuration(info.Duration)}");

        writer.WriteLine();
        writer.WriteLine("信号统计");
        writer.WriteLine(divider);
        writer.WriteLine($"峰值     : {info.Peak:0.0000}  ({FormatDbfs(info.PeakDbfs)})");
        writer.WriteLine($"RMS      : {info.Rms:0.0000}  ({FormatDbfs(info.RmsDbfs)})");
        writer.WriteLine($"峰值因子 : {FormatCrest(info)}");
        writer.WriteLine($"声道峰值 : {FormatChannelPeaks(info)}");
        writer.WriteLine($"静音判定 : {(info.IsSilent ? "是（整段几乎没有信号）" : "否")}");

        writer.WriteLine(divider);
        writer.WriteLine();
    }

    /// <summary>
    /// 打印一行摘要，适合放在状态栏或日志里。
    /// </summary>
    /// <param name="info">要渲染的信息快照。</param>
    /// <param name="writer">输出目标。</param>
    public static void PrintSummary(AudioFileInfo info, TextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(info);
        ArgumentNullException.ThrowIfNull(writer);

        writer.WriteLine(
            $"{info.FileName} | {info.SourceFormat.Container} | " +
            $"{info.SampleRate} Hz | {info.ChannelLayout} | " +
            $"{FormatDuration(info.Duration)} | RMS {FormatDbfs(info.RmsDbfs)}");
    }

    /// <summary>
    /// 字节数转可读大小。用 1024 进制，和资源管理器显示一致。
    /// </summary>
    private static string FormatBytes(long bytes)
    {
        if (bytes <= 0)
        {
            return "未知";
        }

        string[] units = ["B", "KB", "MB", "GB"];
        double value = bytes;
        int unitIndex = 0;

        while (value >= 1024 && unitIndex < units.Length - 1)
        {
            value /= 1024;
            unitIndex++;
        }

        return $"{value:0.##} {units[unitIndex]} ({bytes.ToString("N0", CultureInfo.InvariantCulture)} 字节)";
    }

    /// <summary>
    /// 时长的可读格式。用 TotalHours 而不是 TimeSpan 的 "hh" 格式符：
    /// 后者在超过 24 小时会抛异常，虽然音频不太可能，但没必要留个坑。
    /// </summary>
    private static string FormatDuration(TimeSpan duration)
    {
        int totalHours = (int)duration.TotalHours;
        return $"{totalHours:00}:{duration.Minutes:00}:{duration.Seconds:00}.{duration.Milliseconds:000}";
    }

    /// <summary>
    /// dBFS 格式化。静音时电平是负无穷，不能直接 ToString，否则会打印出 "-∞" 之外的东西。
    /// </summary>
    private static string FormatDbfs(double dbfs)
    {
        return double.IsNegativeInfinity(dbfs) || double.IsNaN(dbfs)
            ? "静音"
            : string.Create(CultureInfo.InvariantCulture, $"{dbfs:0.00} dBFS");
    }

    /// <summary>
    /// 峰值因子格式化。峰值是静音时它也是无穷，单独处理避免出现 "NaN dB"。
    /// </summary>
    private static string FormatCrest(AudioFileInfo info)
    {
        double crest = info.CrestFactorDb;

        return double.IsFinite(crest)
            ? string.Create(CultureInfo.InvariantCulture, $"{crest:0.00} dB")
            : "无法计算（存在静音声道或整段静音）";
    }

    /// <summary>
    /// 把各声道峰值拼成一行，双声道时形如 "0.9581 / 0.9512"。
    /// 声道数超过 4 个时只输出前 4 个和省略标记，避免刷屏。
    /// </summary>
    private static string FormatChannelPeaks(AudioFileInfo info)
    {
        const int maxShown = 4;
        var builder = new StringBuilder();

        for (int i = 0; i < info.ChannelPeaks.Count && i < maxShown; i++)
        {
            if (i > 0)
            {
                builder.Append(" / ");
            }

            builder.Append(info.ChannelPeaks[i].ToString("0.0000", CultureInfo.InvariantCulture));
        }

        if (info.ChannelPeaks.Count > maxShown)
        {
            builder.Append($" …（共 {info.ChannelPeaks.Count} 个声道）");
        }

        return builder.ToString();
    }

    /// <summary>
    /// 打印频谱分析的参数摘要与频带覆盖情况。
    ///
    /// <para>
    /// 重点看两件事：一是 <c>实际分辨率</c> 和 <c>bin 间隔</c> 是否一致
    /// （不一致说明补了零，真实分辨率并没有变好）；
    /// 二是每个频带的「名义 → 实际」偏差，低频带偏得最多是正常的，
    /// 但偏到只剩两三个 bin 就说明窗长选小了。
    /// </para>
    /// </summary>
    /// <param name="track">频谱分析结果。</param>
    /// <param name="writer">输出目标，调用方负责它的生命周期。</param>
    public static void PrintSpectrumInfo(SpectrumTrack track, TextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(track);
        ArgumentNullException.ThrowIfNull(writer);

        string divider = new('─', DividerWidth);

        writer.WriteLine(divider);
        writer.WriteLine("频谱分析参数");
        writer.WriteLine(divider);
        writer.WriteLine($"采样率     : {track.SampleRate.ToString("N0", CultureInfo.InvariantCulture)} Hz");
        writer.WriteLine($"窗长       : {track.WindowSize} 样本");
        writer.WriteLine($"帧移       : {track.HopSize} 样本（重叠率 {(1.0 - (double)track.HopSize / track.WindowSize) * 100:0.#}%）");
        writer.WriteLine($"FFT 点数   : {track.FftSize}");
        writer.WriteLine($"窗函数     : {FormatWindow(track.WindowFunction)}");

        writer.WriteLine();
        writer.WriteLine("分辨率");
        writer.WriteLine(divider);
        writer.WriteLine($"真实分辨率 : {FormatHz(track.FrequencyResolution)}   ← 由窗长决定");
        writer.WriteLine($"bin 间隔   : {FormatHz(track.BinFrequencySpacing)}   ← 由 FFT 点数决定");

        // 补零时两者不等。这不是错误，但很容易被误解成「分辨率提高了」。
        if (Math.Abs(track.FrequencyResolution - track.BinFrequencySpacing) > 1e-9)
        {
            writer.WriteLine("             ⚠ 两者不等：已补零，bin 变密但真实分辨率没有改善");
        }

        writer.WriteLine();
        writer.WriteLine("时间轴");
        writer.WriteLine(divider);
        writer.WriteLine($"帧率       : {track.FrameRate:0.##} Hz");
        writer.WriteLine($"总帧数     : {track.FrameCount.ToString("N0", CultureInfo.InvariantCulture)}");
        writer.WriteLine($"覆盖时长   : {track.Duration:0.000} s");

        writer.WriteLine();
        writer.WriteLine("频带划分");
        writer.WriteLine(divider);
        writer.WriteLine("  名称              bin 范围      bin 数   实际覆盖");
        writer.WriteLine("  ────────────────  ───────────   ──────   ───────────────────");

        for (int i = 0; i < track.Bands.Count; i++)
        {
            FrequencyBand band = track.Bands[i];
            string binRange = $"{band.StartBin,3} - {band.EndBin,3}";
            string coverage = band.IsEmpty
                ? "无可用 bin"
                : $"{band.CoveredLowHertz,8:0.0} - {band.CoveredHighHertz,7:0.0} Hz";

            writer.WriteLine($"  {band.Name,-16}  {binRange}   {band.BinCount,6}   {coverage}");
        }

        writer.WriteLine(divider);
        writer.WriteLine();
    }

    /// <summary>
    /// 频率的带单位格式化。小于 1000 Hz 用 Hz，否则用 kHz，避免出现「46875 Hz」这种难读的数。
    /// </summary>
    private static string FormatHz(double hertz)
    {
        return hertz < 1000
            ? string.Create(CultureInfo.InvariantCulture, $"{hertz:0.000} Hz")
            : string.Create(CultureInfo.InvariantCulture, $"{hertz / 1000:0.000} kHz");
    }

    /// <summary>
    /// 打印数据包的完整摘要：文件信息、频谱参数、每根柱子统计。
    ///
    /// <para>
    /// 这是接界面之前该看的那一眼。重点关注柱子表格里的
    /// 「bin 数」列 —— 小于 3 的柱子在视觉上必然抖动，
    /// 那不是代码问题，是 FFT 分辨率不够。
    /// </para>
    /// </summary>
    /// <param name="bundle">数据包。</param>
    /// <param name="writer">输出目标。</param>
    public static void PrintBundleInfo(AudioAnalysisBundle bundle, TextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        ArgumentNullException.ThrowIfNull(writer);

        string divider = new('─', DividerWidth);

        // 复用已有的文件信息打印，避免两处各写一遍格式。
        Print(bundle.Info, writer);

        writer.WriteLine(divider);
        writer.WriteLine("频谱与特征参数");
        writer.WriteLine(divider);
        writer.WriteLine($"采样率     : {bundle.Spectrum.SampleRate.ToString("N0", CultureInfo.InvariantCulture)} Hz");
        writer.WriteLine($"窗长       : {bundle.Spectrum.WindowSize} 样本");
        writer.WriteLine($"帧移       : {bundle.Spectrum.HopSize} 样本");
        writer.WriteLine($"窗函数     : {FormatWindow(bundle.Spectrum.WindowFunction)}");
        writer.WriteLine($"分辨率     : {FormatHz(bundle.Spectrum.FrequencyResolution)}");
        writer.WriteLine($"帧率       : {bundle.Bars.FrameRate:0.##} Hz   ← α 换算与时间插值都用这个");
        writer.WriteLine($"帧数       : {bundle.Bars.FrameCount.ToString("N0", CultureInfo.InvariantCulture)}");
        writer.WriteLine($"柱数       : {bundle.Bars.BandCount}");

        EnvelopeOptions env = bundle.EnvelopeOptions;
        writer.WriteLine($"平滑       : attack {env.AttackTimeConstantMs:0.#} ms / release {env.ReleaseTimeConstantMs:0.#} ms");

        NormalizationOptions norm = bundle.NormalizationOptions;
        writer.WriteLine(norm.Enabled
            ? $"归一化     : {norm.Percentile:0.#} 分位数 → [{norm.Floor:0.##}, {norm.Ceiling:0.##}]"
            : "归一化     : 已禁用");

        writer.WriteLine();
        writer.WriteLine("柱子统计（归一化后）");
        writer.WriteLine(divider);
        writer.WriteLine("  频带              bin范围      bin数    最大    均值    P95");
        writer.WriteLine("  ────────────────  ───────────  ──────  ──────  ──────  ──────");

        int unstableCount = 0;

        foreach (BarSummary summary in bundle.Bars.Summaries)
        {
            if (summary.IsUnstable)
            {
                unstableCount++;
            }

            string binRange = $"{summary.StartBin,4} -{summary.EndBin,4}";
            string flag = summary.IsUnstable ? "  ⚠" : string.Empty;

            writer.WriteLine(
                $"  {summary.Label,-16}  {binRange}  {summary.BinCount,6}  " +
                $"{summary.Max,6:0.000}  {summary.Mean,6:0.000}  {summary.P95,6:0.000}{flag}");
        }

        if (unstableCount > 0)
        {
            writer.WriteLine();
            writer.WriteLine($"  ⚠ 有 {unstableCount} 根柱子的 bin 数少于 3，视觉上会明显抖动。");
            writer.WriteLine("    改善办法：加长窗长（FftWindowSize），或抬高频带起点（ShiftLogBandStart）。");
        }
        else
        {
            writer.WriteLine();
            writer.WriteLine("  所有柱子的 bin 数都 ≥ 3，数值稳定。");
        }

        writer.WriteLine(divider);
        writer.WriteLine();
        writer.WriteLine(bundle.Summary);
        writer.WriteLine(divider);
        writer.WriteLine();
    }

    /// <summary>
    /// 窗函数类型的中文说明，附带相干增益。
    ///
    /// <para>
    /// 把相干增益一起打出来是有用的：数值不对时能立刻判断是不是换了窗导致的整体缩放。
    /// 矩形窗不给增益值 —— 按定义是 1.0，写出来反而容易被误解成「也要除一下」。
    /// </para>
    /// </summary>
    private static string FormatWindow(WindowType windowType) => windowType switch
    {
        WindowType.Rectangular => "矩形窗（不加窗）",
        WindowType.Hann => "Hann 周期版（相干增益 0.50）",
        WindowType.Hamming => "Hamming 周期版（相干增益 0.54）",
        WindowType.Blackman => "Blackman 周期版（相干增益 0.42）",
        _ => windowType.ToString(),
    };

    /// <summary>
    /// 打印特征轨道的参数与分布统计。
    ///
    /// <para>
    /// 设计重点是把「调参该看什么」直接摆出来：
    /// </para>
    /// <list type="bullet">
    /// <item>τ → α 的换算结果，方便核对是不是用错了帧率；</item>
    /// <item>每带的归一化基准（pivot），为 0 说明整带被判静音；</item>
    /// <item>归一化后的分布（&gt;0.9 与 &lt;0.1 的比例），直接对应「太松 / 太紧」。</item>
    /// </list>
    /// </summary>
    /// <param name="track">特征轨道。</param>
    /// <param name="writer">输出目标。</param>
    public static void PrintFeatureInfo(FeatureTrack track, TextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(track);
        ArgumentNullException.ThrowIfNull(writer);

        string divider = new('─', DividerWidth);
        double frameRate = track.FrameRate;

        writer.WriteLine(divider);
        writer.WriteLine("特征提取参数");
        writer.WriteLine(divider);
        writer.WriteLine($"帧率       : {frameRate:0.###} Hz   ← α 换算用的是这个，不是采样率");
        writer.WriteLine($"帧数       : {track.FrameCount.ToString("N0", CultureInfo.InvariantCulture)}");
        writer.WriteLine($"覆盖时长   : {track.Duration:0.000} s");

        writer.WriteLine();
        writer.WriteLine("包络平滑");
        writer.WriteLine(divider);

        EnvelopeOptions env = track.EnvelopeOptions;
        double alphaAttack = EnvelopeFollower.AlphaFromTimeConstant(env.AttackTimeConstantMs, frameRate);
        double alphaRelease = EnvelopeFollower.AlphaFromTimeConstant(env.ReleaseTimeConstantMs, frameRate);

        writer.WriteLine($"attack     : τ = {env.AttackTimeConstantMs:0.#} ms  →  α = {alphaAttack:0.00000}");
        writer.WriteLine($"release    : τ = {env.ReleaseTimeConstantMs:0.#} ms  →  α = {alphaRelease:0.00000}");
        writer.WriteLine($"模式       : {(env.Asymmetric ? "非对称（上升快 / 下降慢）" : "对称（两个方向同系数）")}");

        // 比值过小说明三轴会「一起动」，视觉上机械。
        double ratio = env.ReleaseTimeConstantMs / env.AttackTimeConstantMs;
        writer.WriteLine($"rel/att    : {ratio:0.##} 倍{(ratio < 1.5 ? "   ⚠ 太接近，打击感和余韵区分不开" : "")}");

        writer.WriteLine();
        writer.WriteLine("归一化");
        writer.WriteLine(divider);

        NormalizationOptions norm = track.NormalizationOptions;

        if (!norm.Enabled)
        {
            writer.WriteLine("状态       : 已禁用（保留原始电平，量级随素材变化）");
        }
        else
        {
            writer.WriteLine($"状态       : 启用，{norm.Percentile:0.#} 分位数");
            writer.WriteLine($"输出区间   : [{norm.Floor:0.##}, {norm.Ceiling:0.##}]");
            writer.WriteLine($"静音门限   : {norm.SilenceGate:0.#######}");

            writer.WriteLine();
            writer.WriteLine("各带分布（归一化后）");
            writer.WriteLine(divider);
            writer.WriteLine("  频带             基准P     >0.9    <0.1    均值    峰值");
            writer.WriteLine("  ───────────────  ────────  ──────  ──────  ──────  ──────");

            for (int band = 0; band < track.BandCount; band++)
            {
                BandStatistics stats = ComputeBandStatistics(track, band);
                string flag = stats.HighRatio > 0.30 ? "  ←太松"
                    : stats.LowRatio > 0.50 ? "  ←太紧"
                    : string.Empty;

                writer.WriteLine(
                    $"  {track.Bands[band].Name,-16}  {stats.Pivot,8:0.0000}  " +
                    $"{stats.HighRatio * 100,5:0.#}%  {stats.LowRatio * 100,5:0.#}%  " +
                    $"{stats.Mean,6:0.000}  {stats.Max,6:0.000}{flag}");
            }

            writer.WriteLine();
            writer.WriteLine("  判读：>0.9 超过 30% → 归一化太松（往高分位调）");
            writer.WriteLine("        <0.1 超过 50% → 归一化太紧（往低分位调）");
        }

        writer.WriteLine(divider);
        writer.WriteLine();
    }

    /// <summary>
    /// 单个频带在归一化后的分布统计。
    ///
    /// <para>
    /// 单独定义成 record struct 而不是用 out 参数堆四个变量，
    /// 是因为调用点要同时用四个值做判断和格式化，散着传容易串位置。
    /// </para>
    /// </summary>
    private readonly record struct BandStatistics(
        float Pivot,
        double HighRatio,
        double LowRatio,
        double Mean,
        float Max);

    /// <summary>
    /// 打印三轴映射的配置与实际输出统计。
    ///
    /// <para>
    /// 调映射参数时只需要看这一份输出。三个数字决定判断：
    /// </para>
    /// <list type="bullet">
    /// <item><b>区间</b> —— 实际最小值/最大值。只用到了区间的一小部分说明幅度太大，
    /// 顶到两端说明幅度太小或夹取太紧。</item>
    /// <item><b>贴顶比例</b> —— 有多少帧接近极限。超过 20% 就说明这个轴长期饱和，
    /// 看起来会像「不响应」而不是「响应到最大」。</item>
    /// <item><b>均值</b> —— 缩放轴应该略高于静息值（1.0），位移和旋转应该在静息值附近。</item>
    /// </list>
    /// </summary>
    /// <param name="mapper">映射器。</param>
    /// <param name="writer">输出目标。</param>
    public static void PrintTransformInfo(TransformMapper mapper, TextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(mapper);
        ArgumentNullException.ThrowIfNull(writer);

        string divider = new('─', DividerWidth);
        TransformMappingOptions options = mapper.Options;
        FeatureTrack track = mapper.Track;

        writer.WriteLine(divider);
        writer.WriteLine("三轴映射");
        writer.WriteLine(divider);
        writer.WriteLine($"来源       : {track.BandCount} 带 × {track.FrameCount.ToString("N0", CultureInfo.InvariantCulture)} 帧 @ {track.FrameRate:0.##} Hz");
        writer.WriteLine($"导数窗口   : {mapper.GetDerivativeWindow(options.OffsetX) * 1000:0.#} ms   ← 位移轴的采样间隔");
        writer.WriteLine();
        writer.WriteLine("  轴      频带  模式  幅度      单位  静息  死区  实际区间");
        writer.WriteLine("  ──────  ────  ────  ────────  ────  ────  ────  ────────────────");

        WriteAxisRow(writer, "缩放", options.Scale, "倍");
        WriteAxisRow(writer, "位移X", options.OffsetX, "%视口");
        WriteAxisRow(writer, "位移Y", options.OffsetY, "%视口");
        WriteAxisRow(writer, "旋转", options.Rotation, "度");

        writer.WriteLine();
        writer.WriteLine("实际输出");
        writer.WriteLine(divider);
        writer.WriteLine("  轴        最小      最大      均值    贴顶    判定");
        writer.WriteLine("  ──────  ────────  ────────  ────────  ──────  ──────────────");

        var scaleStats = ComputeAxisStatistics(mapper, AxisKind.Scale);
        var offsetXStats = ComputeAxisStatistics(mapper, AxisKind.OffsetX);
        var offsetYStats = ComputeAxisStatistics(mapper, AxisKind.OffsetY);
        var rotationStats = ComputeAxisStatistics(mapper, AxisKind.Rotation);

        WriteAxisStatistics(writer, "缩放", scaleStats, options.Scale, isScale: true);
        WriteAxisStatistics(writer, "位移X", offsetXStats, options.OffsetX, isScale: false);
        WriteAxisStatistics(writer, "位移Y", offsetYStats, options.OffsetY, isScale: false);
        WriteAxisStatistics(writer, "旋转", rotationStats, options.Rotation, isScale: false);

        // 多带轨道 + 索引挤在最低几条带 → 三个轴会被同一段低音同时拉动。
        // 这不会抛异常（索引本身合法），所以只能靠这一条提示。
        WriteNarrowIndexWarning(writer, options, track.BandCount);

        writer.WriteLine(divider);
        writer.WriteLine();
    }

    /// <summary>
    /// 提示「多带轨道用了低索引」这个静默陷阱。
    ///
    /// <para>
    /// 判据：频带数 ≥ 8，但所有启用的轴都把索引压在最低三分之一里。
    /// 八带是个经验分界 —— 六带时索引 0/1/2 已经跨了低中高，不算问题。
    /// </para>
    /// </summary>
    /// <param name="writer">输出目标。</param>
    /// <param name="options">映射配置。</param>
    /// <param name="bandCount">频带数。</param>
    private static void WriteNarrowIndexWarning(
        TextWriter writer,
        TransformMappingOptions options,
        int bandCount)
    {
        if (bandCount < 8)
        {
            return;
        }

        int highest = -1;
        bool anyEnabled = false;

        foreach (AxisMapping mapping in new[] { options.Scale, options.OffsetX, options.OffsetY, options.Rotation })
        {
            if (!mapping.Enabled)
            {
                continue;
            }

            anyEnabled = true;
            highest = Math.Max(highest, mapping.BandIndex);
        }

        if (!anyEnabled || highest < 0)
        {
            return;
        }

        int narrowLimit = Math.Max(2, bandCount / 3);

        if (highest <= narrowLimit)
        {
            writer.WriteLine();
            writer.WriteLine($"  ⚠ 轨道有 {bandCount} 带，但所有轴都只用到第 {highest} 带以内的索引。");
            writer.WriteLine("    多带情况下这几条带通常落在同一频段，三个轴会同步运动。");
            writer.WriteLine("    相机律动建议单独用三带分析，或改用 TransformMappingOptions.ForBandCount。");
        }
    }

    /// <summary>三轴统计时用来选轴的枚举，避免用魔法数字做分支。</summary>
    private enum AxisKind
    {
        Scale,
        OffsetX,
        OffsetY,
        Rotation,
    }

    /// <summary>单个轴的输出统计。</summary>
    private readonly record struct AxisStatistics(
        float Min,
        float Max,
        double Mean,
        double TopRatio,
        bool IsFlat);

    /// <summary>
    /// 遍历整条轨道，统计某个轴的实际输出范围。
    ///
    /// <para>
    /// 逐帧调 <see cref="TransformMapper.MapFrame"/> 而不是按时间采样：
    /// 分析帧就是数据的最小粒度，逐帧已经覆盖所有信息，再密就是重复采样了。
    /// </para>
    ///
    /// <para>
    /// 两趟遍历：第一趟求极值和均值，第二趟算「贴顶比例」。
    /// 必须两趟 —— 「贴顶」的阈值依赖最大值，一趟里最大值还在变，
    /// 边算边判会把早期帧全部误判为贴顶。
    /// </para>
    /// </summary>
    /// <param name="mapper">映射器。</param>
    /// <param name="kind">要统计哪个轴。</param>
    private static AxisStatistics ComputeAxisStatistics(TransformMapper mapper, AxisKind kind)
    {
        int frameCount = mapper.Track.FrameCount;

        if (frameCount == 0)
        {
            return new AxisStatistics(0f, 0f, 0.0, 0.0, true);
        }

        float min = float.PositiveInfinity;
        float max = float.NegativeInfinity;
        double sum = 0.0;

        for (int frame = 0; frame < frameCount; frame++)
        {
            float value = Select(mapper.MapFrame(frame), kind);
            min = Math.Min(min, value);
            max = Math.Max(max, value);
            sum += value;
        }

        // 贴顶判据：落在实际区间的最高 5% 内。
        // 用实际区间而不是配置的夹取区间 —— 配置留了余量时不该算饱和。
        float threshold = max - (max - min) * 0.05f;
        int topCount = 0;

        for (int frame = 0; frame < frameCount; frame++)
        {
            if (Select(mapper.MapFrame(frame), kind) >= threshold)
            {
                topCount++;
            }
        }

        double mean = sum / frameCount;
        bool flat = max - min < 1e-6f;

        return new AxisStatistics(min, max, mean, (double)topCount / frameCount, flat);
    }

    /// <summary>从一次变换里取出指定的轴。</summary>
    /// <param name="transform">变换结果。</param>
    /// <param name="kind">轴。</param>
    private static float Select(VisualTransform transform, AxisKind kind) => kind switch
    {
        AxisKind.Scale => transform.Scale,
        AxisKind.OffsetX => transform.OffsetX,
        AxisKind.OffsetY => transform.OffsetY,
        AxisKind.Rotation => transform.RotationDegrees,
        _ => 0f,
    };

    /// <summary>打印配置表格里的一行。</summary>
    /// <param name="writer">输出目标。</param>
    /// <param name="name">轴名。</param>
    /// <param name="mapping">该轴配置。</param>
    /// <param name="unit">单位名。刻意独立成一列 —— 三种轴的单位不同（倍/%、度），
    /// 混在数字后面会让整张表对不齐。</param>
    private static void WriteAxisRow(TextWriter writer, string name, AxisMapping mapping, string unit)
    {
        if (!mapping.Enabled)
        {
            writer.WriteLine($"  {name,-6}  已关闭");
            return;
        }

        string mode = mapping.Mode == AxisMode.Derivative ? "导数" : "单极";

        // 位移用「视口比例」表达，但显示成百分数更直观：0.035 → 3.5%
        float amplitude = unit == "%视口" ? mapping.Amplitude * 100f : mapping.Amplitude;
        string range = FormatRange(mapping, unit == "%视口");

        writer.WriteLine(
            $"  {name,-6}  {mapping.BandIndex,4}  {mode}  {amplitude,8:0.###}  {unit,-4}  " +
            $"{mapping.Neutral,4:0.###}  {mapping.DeadZone,4:0.00}  {range}");
    }

    /// <summary>把静息到满幅的取值范围格式化成人能读的形式。</summary>
    /// <param name="mapping">该轴配置。</param>
    /// <param name="asPercent">是否把数值换算成百分数显示。</param>
    private static string FormatRange(AxisMapping mapping, bool asPercent)
    {
        float low;
        float high;

        if (mapping.Mode == AxisMode.Derivative)
        {
            low = mapping.Neutral - mapping.Amplitude;
            high = mapping.Neutral + mapping.Amplitude;
        }
        else
        {
            low = mapping.Neutral;
            high = mapping.Neutral + mapping.Amplitude;
        }

        if (asPercent)
        {
            low *= 100f;
            high *= 100f;
            return $"{low:0.##}% ~ {high:0.##}%";
        }

        return $"{low:0.###} ~ {high:0.###}";
    }

    /// <summary>打印统计表格里的一行，并给出判定。</summary>
    /// <param name="writer">输出目标。</param>
    /// <param name="name">轴名。</param>
    /// <param name="stats">统计结果。</param>
    /// <param name="mapping">该轴配置。</param>
    /// <param name="isScale">是否是缩放轴（判定措辞不同）。</param>
    private static void WriteAxisStatistics(
        TextWriter writer,
        string name,
        AxisStatistics stats,
        AxisMapping mapping,
        bool isScale)
    {
        if (!mapping.Enabled)
        {
            writer.WriteLine($"  {name,-6}  （已关闭）");
            return;
        }

        string verdict;

        if (stats.IsFlat)
        {
            verdict = mapping.Mode == AxisMode.Derivative
                ? "完全不响应 ← 查导数窗口是否短于一帧"
                : "完全不响应 ← 查 BandIndex 与死区";
        }
        else if (stats.TopRatio > 0.20)
        {
            verdict = "长期饱和 ← 幅度调小或调高参考速率";
        }
        else if (stats.TopRatio < 0.01)
        {
            verdict = "几乎不达上限 ← 幅度可加大";
        }
        else
        {
            verdict = "正常";
        }

        if (isScale && stats.Max <= 1.000001f && !stats.IsFlat)
        {
            verdict = "只用得到下限 ← 幅度或死区过大";
        }

        // 百分比手工乘 100 而不是用 P0 格式：InvariantCulture 的百分号带前置空格
        // （输出 "4 %"），在表格里会把整列挤歪。
        writer.WriteLine(
            $"  {name,-6}  {stats.Min,8:0.0000}  {stats.Max,8:0.0000}  " +
            $"{stats.Mean,8:0.0000}  {stats.TopRatio * 100,4:0}%  {verdict}");
    }

    /// <summary>
    /// 统计某个频带的分布。一趟遍历算完四个指标。
    /// </summary>
    /// <param name="track">特征轨道。</param>
    /// <param name="bandIndex">频带索引。</param>
    private static BandStatistics ComputeBandStatistics(FeatureTrack track, int bandIndex)
    {
        int frameCount = track.FrameCount;
        int highCount = 0;
        int lowCount = 0;
        double sum = 0.0;
        float max = 0f;

        for (int frame = 0; frame < frameCount; frame++)
        {
            float value = track.GetValues(frame)[bandIndex];
            sum += value;

            if (value > 0.9f)
            {
                highCount++;
            }

            if (value < 0.1f)
            {
                lowCount++;
            }

            if (value > max)
            {
                max = value;
            }
        }

        float pivot = bandIndex < track.NormalizationPivots.Length
            ? track.NormalizationPivots[bandIndex]
            : 0f;

        return new BandStatistics(
            pivot,
            frameCount > 0 ? (double)highCount / frameCount : 0.0,
            frameCount > 0 ? (double)lowCount / frameCount : 0.0,
            frameCount > 0 ? sum / frameCount : 0.0,
            max);
    }
}
