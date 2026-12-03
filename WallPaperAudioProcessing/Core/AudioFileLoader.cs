using NAudio.Wave;
using WallPaperAudioProcessing.Model.Analysis;
using WallPaperAudioProcessing.Model.Error;

namespace WallPaperAudioProcessing.Core;

/// <summary>
/// 文件解码器：把磁盘上的音频文件读成统一的内存表示（32 位浮点交错样本）。
///
/// <para>
/// 它只负责「读」这一件事 —— 不统计、不归一化、不做任何 DSP。
/// 这样以后想换解码后端（比如换成 FFmpeg），只需要替换这一个类，
/// 上层的探测与特征提取完全不用动。
/// </para>
///
/// <para>
/// 线程约定：类本身无可变状态，<see cref="Load"/> 可以被任意多个线程并发调用，
/// 每次调用各自持有一个独立的文件读取器。真正写盘/读盘的 IO 是并行的，
/// 磁盘随机读性能差的时候，同时开太多会互相拖慢，需要自己控制并发度。
/// </para>
///
/// <para>
/// 调用方：由 <see cref="AudioProcessCore"/> 持有并对外暴露；
/// Engine 层的门面只通过 Core 间接使用，不要直接 new 这个类。
/// </para>
/// </summary>
public sealed class AudioFileLoader
{
    /// <summary>
    /// 分块读取时每次索要的帧数。
    /// 16384 帧在 44.1kHz 下约 0.37 秒，足够摊薄函数调用开销，
    /// 单块内存也只有几百 KB 量级，不会给大文件造成压力。
    /// </summary>
    private const int ReadChunkFrames = 16384;

    /// <summary>
    /// 读取并解码整个音频文件。
    ///
    /// <para>
    /// 格式支持：NAudio 的 <see cref="AudioFileReader"/> 按扩展名分发 ——
    /// wav 走 <see cref="WaveFileReader"/>，mp3 走 <see cref="Mp3FileReader"/>，
    /// aiff 走 <see cref="AiffFileReader"/>，其余格式在 Windows 上回退到
    /// Media Foundation（因此 m4a/wma 之类通常也能读，但依赖系统解码器是否存在）。
    /// 非 Windows 平台上「其余格式」会直接失败。
    /// </para>
    ///
    /// <para>
    /// 内存：整份 PCM 一次性读进内存。一分钟立体声 44.1kHz 约 21 MB，
    /// 一首五分钟的歌约 105 MB。做离线分析可以接受，但如果以后要处理长音频，
    /// 这里就是第一个需要改成流式/分块接口的地方。
    /// </para>
    /// </summary>
    /// <param name="filePath">音频文件路径。</param>
    /// <returns>解码完成的样本容器。</returns>
    /// <exception cref="AudioLoadException">文件不存在、无法打开、格式不支持或内容损坏。</exception>
    public AudioClip Load(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        if (!File.Exists(filePath))
        {
            throw new AudioLoadException(filePath, "文件不存在。");
        }

        try
        {
            using var reader = new AudioFileReader(filePath);

            int channels = reader.WaveFormat.Channels;
            int sampleRate = reader.WaveFormat.SampleRate;

            if (channels <= 0 || sampleRate <= 0)
            {
                throw new AudioLoadException(
                    filePath,
                    $"解码器返回了非法的波形格式（声道数 {channels}，采样率 {sampleRate}）。");
            }

            float[] samples = ReadAllSamples(reader, channels, filePath);

            return new AudioClip(filePath, sampleRate, channels, samples);
        }
        catch (AudioLoadException)
        {
            throw;
        }
        catch (OutOfMemoryException)
        {
            // 内存不足属于系统级故障，不该被吞成「文件读不了」，原样抛出。
            throw;
        }
        catch (Exception ex)
        {
            // 这里包住的是 NAudio 的各种 UnexpectedEndOfStreamException、
            // MmException、InvalidDataException 等等。统一成 AudioLoadException，
            // 让上层只需要认识一种失败类型。
            throw new AudioLoadException(filePath, $"解码失败：{ex.Message}", ex);
        }
    }

    /// <summary>
    /// 把解码器里的样本全部抽干到一个数组里。
    ///
    /// <para>
    /// 先用 <see cref="AudioFileReader.Length"/> 预估容量，再分块读、
    /// 不够就翻倍扩容。之所以不直接按预估长度 new 一个定长数组：
    /// 部分容器（尤其是 Media Foundation 兜底的格式）报告的 Length 并不精确，
    /// 按它分配会读不满或者越界。
    /// </para>
    /// </summary>
    /// <param name="reader">已打开的读取器，方法内部不会 Dispose 它。</param>
    /// <param name="channels">声道数，用于把容量算成「样本总数」而不是「帧数」。</param>
    /// <param name="filePath">仅用于异常信息。</param>
    private static float[] ReadAllSamples(AudioFileReader reader, int channels, string filePath)
    {
        float[] buffer = new float[ReadChunkFrames * channels];

        // Length 是「输出格式」的字节数（32 位浮点），换算成样本总数再夹到 int 上限。
        long estimatedSampleCount = reader.Length / sizeof(float);
        int initialCapacity = (int)Math.Clamp(estimatedSampleCount, 0, Array.MaxLength);

        float[] samples = initialCapacity > 0 ? new float[initialCapacity] : [];
        int written = 0;

        // 用 ISampleProvider 接口读取：它的 Read 直接给浮点样本，
        // 不需要我们先给 byte[] 再自己拆 32 位浮点。
        //
        // 注意 NAudio 3 的签名变更：Read 从 (float[] buffer, int offset, int count)
        // 改成了 Read(Span<float> buffer)，网上所有 2.x 的示例在这里都编译不过。
        ISampleProvider provider = reader;

        while (true)
        {
            int read = provider.Read(buffer);
            if (read <= 0)
            {
                break;
            }

            if (written + read > samples.Length)
            {
                int newSize = Math.Max(samples.Length * 2, written + read);
                if (newSize > Array.MaxLength)
                {
                    throw new AudioLoadException(
                        filePath,
                        $"音频过大：已读入 {written + read} 个样本，超过单数组上限，无法整体载入内存。");
                }

                Array.Resize(ref samples, newSize);
            }

            buffer.AsSpan(0, read).CopyTo(samples.AsSpan(written));
            written += read;
        }

        if (written == 0)
        {
            throw new AudioLoadException(filePath, "解码结果为空，文件里没有任何音频样本。");
        }

        // 末尾可能残留不足一帧的样本（某些解码器在文件尾会给出半个立体声帧）。
        // 直接丢掉，保证交错布局完整，否则 AudioClip 的构造函数会拒绝。
        int remainder = written % channels;
        if (remainder != 0)
        {
            written -= remainder;
            if (written == 0)
            {
                throw new AudioLoadException(filePath, "解码结果不足一个完整采样帧，无法处理。");
            }
        }

        if (written != samples.Length)
        {
            Array.Resize(ref samples, written);
        }

        return samples;
    }
}
