using WallPaperAudioProcessing.Model.Records;

namespace WallPaperAudioProcessing.Model.Analysis;

/// <summary>
/// 一次音频分析产出的「静态描述」，不含样本数据本体。
///
/// <para>
/// 这是给上层展示、日志、调试用的快照，体积很小，可以长期缓存或跨线程传递。
/// 想拿实际波形请用 <see cref="AudioAnalysis.Clip"/>。
/// </para>
///
/// <para>
/// 线程约定：所有属性都是 init-only，构造完成后不可变，多线程只读安全。
/// 由 <see cref="Core.AudioProbe"/> 负责填充，调用方不要手动构造半个实例。
/// </para>
/// </summary>
public sealed class AudioFileInfo
{
    /// <summary>音频文件的绝对或相对路径（按调用方传入的原样保留）。</summary>
    public required string FilePath { get; init; }

    /// <summary>文件名（含扩展名），方便在界面上只显示名字。</summary>
    public required string FileName { get; init; }

    /// <summary>文件字节数。</summary>
    public required long FileSizeBytes { get; init; }

    /// <summary>磁盘上的原始容器与编码信息。</summary>
    public required SourceFormatInfo SourceFormat { get; init; }

    /// <summary>解码后的采样率（Hz）。这是 DSP 里真正要用的那个值。</summary>
    public required int SampleRate { get; init; }

    /// <summary>声道数。1 = 单声道，2 = 立体声。</summary>
    public required int ChannelCount { get; init; }

    /// <summary>总帧数（每声道各自的样本数）。</summary>
    public required long SampleFrames { get; init; }

    /// <summary>音频时长。</summary>
    public required TimeSpan Duration { get; init; }

    /// <summary>解码后的每个样本位深，NAudio 统一输出 32 位浮点，此值恒为 32。</summary>
    public required int DecodedBitsPerSample { get; init; }

    /// <summary>全声道绝对峰值，线性值（0~1 区间，允许略微越界）。</summary>
    public required float Peak { get; init; }

    /// <summary>全声道均方根电平，线性值。</summary>
    public required float Rms { get; init; }

    /// <summary>各声道各自的绝对峰值，索引即声道索引。长度等于 <see cref="ChannelCount"/>。</summary>
    public required IReadOnlyList<float> ChannelPeaks { get; init; }

    /// <summary>下面这个阈值之下的信号按静音处理，比 float.Epsilon 宽松得多，能滤掉抖动噪声。</summary>
    public const float SilenceThreshold = 1e-6f;

    /// <summary>峰值是否为「无声」级别。</summary>
    public bool IsSilent => Peak <= SilenceThreshold;

    /// <summary>峰值电平，单位 dBFS（0 dBFS 为满刻度）。静音时返回负无穷。</summary>
    public double PeakDbfs => ToDbfs(Peak);

    /// <summary>RMS 电平，单位 dBFS。</summary>
    public double RmsDbfs => ToDbfs(Rms);

    /// <summary>
    /// 峰值因子（Crest Factor），等于峰值 dBFS 减去 RMS dBFS。
    /// 粗略反映动态范围：数值越大，说明音乐里「炸点」比平均响度高出越多，
    /// 后期做律动映射时越需要压缩包络。
    /// </summary>
    public double CrestFactorDb => PeakDbfs - RmsDbfs;

    /// <summary>声道布局的可读描述，用于控制台输出。</summary>
    public string ChannelLayout => ChannelCount switch
    {
        1 => "1（单声道）",
        2 => "2（立体声）",
        _ => $"{ChannelCount}（多声道）",
    };

    /// <summary>
    /// 线性幅度转 dBFS。传入 0 或极小值时返回负无穷而不是抛异常，
    /// 调用方在格式化前需要自己处理负无穷。
    /// </summary>
    /// <param name="linear">线性幅度，通常来自 <see cref="Peak"/> 或 <see cref="Rms"/>。</param>
    public static double ToDbfs(float linear)
    {
        if (linear <= SilenceThreshold)
        {
            return double.NegativeInfinity;
        }

        return 20.0 * Math.Log10(linear);
    }
}
