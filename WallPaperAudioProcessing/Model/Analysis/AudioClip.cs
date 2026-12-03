namespace WallPaperAudioProcessing.Model.Analysis;

/// <summary>
/// 解码完成后的音频样本容器。
///
/// <para>
/// 存储布局：所有声道以「交错（interleaved）」方式压在一个一维数组里，
/// 第 n 帧、第 c 个声道的样本位于 <c>Samples[n * ChannelCount + c]</c>。
/// 单声道与双声道共用这一套布局，因此上层代码不需要为声道数写分支。
/// </para>
///
/// <para>
/// 线程约定：实例构造完成后内部数组不再变化，是事实只读的，
/// 可以安全地被多个线程同时读取，也可以直接跨线程传递。
/// 但 <see cref="GetChannel"/> 与 <see cref="MixToMono"/> 每次调用都会分配一个新数组，
/// 在逐帧循环里调用会造成大量 GC 压力 —— 需要反复读取时请先取一次并自行缓存。
/// </para>
///
/// <para>
/// 调用方信息：由 <see cref="Core.AudioFileLoader"/> 负责构造，
/// 上层（壁纸侧、Engine 层的门面）只消费，不要自己 new。
/// </para>
/// </summary>
public sealed class AudioClip
{
    private readonly float[] _samples;

    /// <summary>
    /// 创建一个音频样本容器。
    /// </summary>
    /// <param name="sourcePath">样本来源文件路径，仅用于诊断与日志，不会被再次读取。</param>
    /// <param name="sampleRate">采样率（Hz），必须大于 0。</param>
    /// <param name="channelCount">声道数，必须大于 0；1 为单声道，2 为立体声。</param>
    /// <param name="interleavedSamples">
    /// 交错排列的 32 位浮点样本，取值范围通常是 [-1.0, 1.0]（允许越界，不做裁剪）。
    /// 长度必须是 <paramref name="channelCount"/> 的整数倍，否则说明末尾有残缺帧。
    /// </param>
    /// <exception cref="ArgumentException">样本长度不是声道数的整数倍。</exception>
    /// <exception cref="ArgumentOutOfRangeException">采样率或声道数小于 1。</exception>
    public AudioClip(string sourcePath, int sampleRate, int channelCount, float[] interleavedSamples)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentOutOfRangeException.ThrowIfLessThan(sampleRate, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(channelCount, 1);
        ArgumentNullException.ThrowIfNull(interleavedSamples);

        if (interleavedSamples.Length % channelCount != 0)
        {
            throw new ArgumentException(
                $"样本总数 {interleavedSamples.Length} 不是声道数 {channelCount} 的整数倍，交错布局末尾有残缺帧。",
                nameof(interleavedSamples));
        }

        SourcePath = sourcePath;
        SampleRate = sampleRate;
        ChannelCount = channelCount;
        _samples = interleavedSamples;
    }

    /// <summary>样本来源文件路径，只用于诊断，实例不会反过来去读文件。</summary>
    public string SourcePath { get; }

    /// <summary>采样率（Hz）。</summary>
    public int SampleRate { get; }

    /// <summary>声道数。1 = 单声道，2 = 立体声。</summary>
    public int ChannelCount { get; }

    /// <summary>
    /// 原始交错样本的只读视图。热路径上建议直接用它做 Span 遍历，
    /// 比逐个声道取数组再合并要快，也不产生额外分配。
    /// </summary>
    public ReadOnlyMemory<float> InterleavedSamples => _samples;

    /// <summary>
    /// 总帧数（每个声道各自的样本数量），等于交错数组长度除以声道数。
    /// 注意不是数组长度 —— 双声道时数组长度是它的两倍。
    /// </summary>
    public long SampleFrames => _samples.LongLength / ChannelCount;

    /// <summary>音频时长。用 double 计算秒数，避免长时间音频的精度损失。</summary>
    public TimeSpan Duration => TimeSpan.FromSeconds((double)SampleFrames / SampleRate);

    /// <summary>是否为单声道。</summary>
    public bool IsMono => ChannelCount == 1;

    /// <summary>是否为双声道（立体声）。</summary>
    public bool IsStereo => ChannelCount == 2;

    /// <summary>
    /// 抽取指定声道的全部样本，结果是一个新分配的独立数组。
    ///
    /// <para>
    /// 调用方注意：这个方法是一次 O(帧数) 的拷贝，不要在渲染循环里每帧调用。
    /// 需要长期持有某个声道的数据时，调用一次并缓存结果即可。
    /// </para>
    /// </summary>
    /// <param name="channelIndex">声道索引，0 为第一声道（通常是左），1 为第二声道（通常是右）。</param>
    public float[] GetChannel(int channelIndex)
    {
        if (channelIndex < 0 || channelIndex >= ChannelCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(channelIndex),
                channelIndex,
                $"声道索引必须落在 [0, {ChannelCount - 1}] 区间内。");
        }

        int frames = checked((int)SampleFrames);
        var result = new float[frames];

        for (int i = 0; i < frames; i++)
        {
            result[i] = _samples[i * ChannelCount + channelIndex];
        }

        return result;
    }

    /// <summary>
    /// 下混成单声道并包装成新的 <see cref="AudioClip"/>，便于后续 DSP 阶段
    /// 只面对一种声道布局。
    ///
    /// <para>
    /// 已经是单声道时直接返回当前实例（不复制），所以调用方不要假设
    /// 返回对象一定是新对象、也不要拿它做可变共享。
    /// </para>
    ///
    /// <para>
    /// 这一步会产生一次全量拷贝，属于一次性开销；
    /// 分析流程里建议在读完文件后立刻做一次，然后把结果一路传下去。
    /// </para>
    /// </summary>
    public AudioClip ToMono()
    {
        if (IsMono)
        {
            return this;
        }

        return new AudioClip(SourcePath, SampleRate, 1, MixToMono());
    }

    /// <summary>
    /// 下混为单声道样本数组。单声道源直接返回一份拷贝，不做任何运算。
    ///
    /// <para>
    /// 当前策略是对各声道取算术平均，这是最中性的做法。
    /// 需要注意的坑：如果左右声道内容相位相反，平均后会互相抵消、音量骤降甚至接近静音。
    /// 真实音乐里很少见，但某些测试音轨和「人声消除」处理过的素材会出现。
    /// 后续如果发现这类素材判错，再考虑换成取绝对值后平均或取能量较大的一侧。
    /// </para>
    ///
    /// <para>
    /// 调用方注意：同样是一次全量拷贝，不要在热路径反复调用。
    /// </para>
    /// </summary>
    public float[] MixToMono()
    {
        if (IsMono)
        {
            return (float[])_samples.Clone();
        }

        int frames = checked((int)SampleFrames);
        var result = new float[frames];
        float scale = 1f / ChannelCount;

        for (int i = 0; i < frames; i++)
        {
            int baseIndex = i * ChannelCount;
            float sum = 0f;

            for (int c = 0; c < ChannelCount; c++)
            {
                sum += _samples[baseIndex + c];
            }

            result[i] = sum * scale;
        }

        return result;
    }
}
