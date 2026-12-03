using NAudio.Wave;
using WallPaperAudioProcessing.Model.Analysis;
using WallPaperAudioProcessing.Model.Records;

namespace WallPaperAudioProcessing.Core;

/// <summary>
/// 信号探测器：从已解码的样本里统计电平信息，并尝试还原源文件的容器格式。
///
/// <para>
/// 它只做「只读的测量」，绝不修改样本。所有输出的数值都是线性的，
/// 转 dBFS 的事情交给 <see cref="AudioFileInfo"/> 的派生属性，避免两处各算一遍。
/// </para>
///
/// <para>
/// 线程约定：无可变字段，<see cref="Inspect"/> 可被多线程并发调用；
/// 传入的 <see cref="AudioClip"/> 本身也只读，因此不存在共享状态被踩的问题。
/// </para>
///
/// <para>
/// 调用方：由 <see cref="AudioProcessCore"/> 持有。上层若只想要信息、不要样本，
/// 仍然必须先解码 —— 电平统计离不开样本，这点没有捷径。
/// </para>
/// </summary>
public sealed class AudioProbe
{
    /// <summary>
    /// 探测一个已解码音频的完整信息。
    /// </summary>
    /// <param name="filePath">来源文件路径，用于读文件大小与容器信息。调用方保证文件此刻仍存在。</param>
    /// <param name="clip">已解码的样本，必须与 <paramref name="filePath"/> 对应。</param>
    /// <returns>不可变的信息快照。</returns>
    public AudioFileInfo Inspect(string filePath, AudioClip clip)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentNullException.ThrowIfNull(clip);

        (float peak, double rms, float[] channelPeaks) = MeasureLevels(clip);

        long fileSize = 0;
        try
        {
            fileSize = new FileInfo(filePath).Length;
        }
        catch (IOException)
        {
            // 文件可能在解码之后被挪走或删掉了。信息快照仍然有展示价值，
            // 没必要因为这个把整个分析结果作废，大小留 0 即可。
        }
        catch (UnauthorizedAccessException)
        {
            // 同上，拿不到元数据不算致命。
        }

        return new AudioFileInfo
        {
            FilePath = filePath,
            FileName = Path.GetFileName(filePath),
            FileSizeBytes = fileSize,
            SourceFormat = DetectSourceFormat(filePath),
            SampleRate = clip.SampleRate,
            ChannelCount = clip.ChannelCount,
            SampleFrames = clip.SampleFrames,
            Duration = clip.Duration,
            DecodedBitsPerSample = 32,
            Peak = peak,
            Rms = (float)rms,
            ChannelPeaks = channelPeaks,
        };
    }

    /// <summary>
    /// 单趟遍历统计峰值、RMS 与各声道峰值。
    ///
    /// <para>
    /// 为什么用一趟循环而不是 Linq 的 Max/Average：样本动辄上千万个，
    /// Linq 会为此分配枚举器并产生多次遍历，热启动时能差出几十毫秒。
    /// 用 Span 直接扫是最省的做法。
    /// </para>
    ///
    /// <para>
    /// RMS 在「交错样本总数」上求平均，也就是把两个声道当成一个整体看待。
    /// 对立体声而言这等价于各声道能量平均，符合「整体响度」的直觉。
    /// </para>
    /// </summary>
    private static (float Peak, double Rms, float[] ChannelPeaks) MeasureLevels(AudioClip clip)
    {
        ReadOnlySpan<float> samples = clip.InterleavedSamples.Span;
        int channels = clip.ChannelCount;

        float peak = 0f;
        double sumOfSquares = 0d;
        float[] channelPeaks = new float[channels];

        for (int i = 0; i < samples.Length; i++)
        {
            float value = samples[i];
            float magnitude = MathF.Abs(value);

            if (magnitude > peak)
            {
                peak = magnitude;
            }

            int channel = i % channels;
            if (magnitude > channelPeaks[channel])
            {
                channelPeaks[channel] = magnitude;
            }

            sumOfSquares += (double)value * value;
        }

        double rms = samples.Length > 0 ? Math.Sqrt(sumOfSquares / samples.Length) : 0d;
        return (peak, rms, channelPeaks);
    }

    /// <summary>
    /// 尝试识别磁盘上音频的原始容器与编码。
    ///
    /// <para>
    /// 这里的探测是可选的「锦上添花」：拿不到就降级为只知道扩展名，
    /// 绝不能因为它失败导致整个文件读不了。所以内部把所有异常都吞掉。
    /// </para>
    ///
    /// <para>
    /// 为什么不用 <see cref="AudioFileReader"/> 直接取格式：它对外报告的是
    /// 解码后的格式（恒为 32 位浮点），源文件的位深和码率在那一层已经丢了。
    /// 想展示「这个 mp3 是 320k 还是 128k」就必须绕回具体的读取器。
    /// </para>
    /// </summary>
    private static SourceFormatInfo DetectSourceFormat(string filePath)
    {
        string extension = Path.GetExtension(filePath).TrimStart('.').ToUpperInvariant();
        string containerName = extension.Length > 0 ? extension : "未知";

        try
        {
            switch (extension)
            {
                case "WAV":
                {
                    using var reader = new WaveFileReader(filePath);
                    return Describe(containerName, reader.WaveFormat);
                }

                case "MP3":
                {
                    // NAudio 3 给 Mp3FileReader 标了 Windows-only（ACME 解码器依赖
                    // 平台实现），所以这里先做平台判断，非 Windows 直接降级。
                    if (!OperatingSystem.IsWindows())
                    {
                        return SourceFormatInfo.Unresolved(containerName, "MPEG Layer III（非 Windows 平台不做容器级探测）");
                    }

                    using var reader = new Mp3FileReader(filePath);
                    return Describe(containerName, reader.WaveFormat);
                }

                default:
                    // m4a / wma / flac 之类交给 Media Foundation 解码，
                    // 拿原始格式需要平台相关调用，本阶段不做，标注清楚来源即可。
                    return SourceFormatInfo.Unresolved(containerName, "由 NAudio 解码（未做容器级探测）");
            }
        }
        catch (Exception)
        {
            // 探测失败不影响主流程：样本已经解出来了，只是格式细节缺失。
            return SourceFormatInfo.Unresolved(containerName, "容器探测失败，已回退到解码器信息");
        }
    }

    /// <summary>
    /// 把 NAudio 的 <see cref="WaveFormat"/> 翻译成我们自己的描述记录。
    /// </summary>
    /// <param name="containerName">容器名，由扩展名得出，不参与翻译。</param>
    /// <param name="format">读取器报告的源格式。</param>
    private static SourceFormatInfo Describe(string containerName, WaveFormat format)
    {
        string encoding = format.Encoding switch
        {
            WaveFormatEncoding.Pcm => "PCM",
            WaveFormatEncoding.IeeeFloat => "IEEE Float",
            WaveFormatEncoding.Extensible => "WAVE_FORMAT_EXTENSIBLE（PCM 或浮点）",
            WaveFormatEncoding.MpegLayer3 => "MPEG Layer III",
            _ => format.Encoding.ToString(),
        };

        // 位深只对未压缩格式有意义。mp3 这类压缩格式的 BitsPerSample 通常是 0，
        // 报出去会误导人，所以置空。
        int? bitsPerSample = format.Encoding is WaveFormatEncoding.Pcm or WaveFormatEncoding.IeeeFloat or WaveFormatEncoding.Extensible
            ? format.BitsPerSample
            : null;

        int? bitrateKbps = format.AverageBytesPerSecond > 0
            ? format.AverageBytesPerSecond * 8 / 1000
            : null;

        string fullEncoding = bitsPerSample is > 0
            ? $"{encoding} {bitsPerSample}-bit"
            : encoding;

        return new SourceFormatInfo(containerName, fullEncoding, bitsPerSample, bitrateKbps);
    }
}
