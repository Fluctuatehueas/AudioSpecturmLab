using System;
using System.IO;
using System.Text;
using System.Threading;
using NVorbis;

namespace AudioWPFDemo.Services;

/// <summary>
/// Ogg Vorbis → WAV（16 位 PCM）转换器。
///
/// <para>
/// 类库的 NAudio 解码链和 Windows Media Foundation 都不保证能读 OGG，
/// 所以这里用纯托管的 NVorbis 解码，再手写一个标准 RIFF/WAVE 头 ——
/// 不依赖 NAudio 的输出 API，也就不会被它的版本变更牵连。
/// </para>
///
/// <para>
/// 先写到同目录的临时文件，成功后再覆盖目标，失败不会毁掉已有的 WAV。
/// </para>
/// </summary>
public static class OggToWavConverter
{
    /// <summary>输出位深。Vorbis 是有损格式，落成 16 位 PCM 足够。</summary>
    private const int BitsPerSample = 16;

    /// <summary>每次解码的帧数。16384 帧在 44.1 kHz 下约 0.37 秒。</summary>
    private const int ReadChunkFrames = 16384;

    /// <summary>
    /// 把一个 OGG 文件解码并写成 WAV。
    /// </summary>
    /// <param name="inputPath">源 OGG 文件。</param>
    /// <param name="outputPath">目标 WAV 文件；已存在会被覆盖。</param>
    /// <param name="progress">进度回调，参数为 0~1；可为 null。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <exception cref="FileNotFoundException">源文件不存在。</exception>
    /// <exception cref="InvalidDataException">文件里没有音频样本。</exception>
    /// <exception cref="IOException">源和目标相同，或写盘失败。</exception>
    public static void Convert(
        string inputPath,
        string outputPath,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);

        if (!File.Exists(inputPath))
        {
            throw new FileNotFoundException("找不到 OGG 文件。", inputPath);
        }

        if (string.Equals(
                Path.GetFullPath(inputPath),
                Path.GetFullPath(outputPath),
                StringComparison.OrdinalIgnoreCase))
        {
            throw new IOException("输出路径不能和输入文件相同。");
        }

        // 先写临时文件：失败、取消、磁盘满都不会破坏目标位置的旧文件。
        string temporaryPath = $"{outputPath}.{Guid.NewGuid():N}.tmp";

        try
        {
            using (var reader = new VorbisReader(inputPath))
            {
                WriteWav(reader, temporaryPath, progress, cancellationToken);
            }

            File.Move(temporaryPath, outputPath, overwrite: true);
        }
        catch
        {
            TryDelete(temporaryPath);
            throw;
        }
    }

    private static void WriteWav(
        VorbisReader reader,
        string outputPath,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        int channels = reader.Channels;
        int sampleRate = reader.SampleRate;

        if (channels <= 0 || sampleRate <= 0)
        {
            throw new InvalidDataException(
                $"OGG 返回了非法的音频格式（{channels} 声道，{sampleRate} Hz）。");
        }

        // 用时长估算总交错样本数：VorbisReader.TotalSamples 的语义（每声道 / 交错）
        // 在不同版本里有歧义，进度用 TotalTime 更稳妥。
        TimeSpan totalTime = reader.TotalTime;
        long totalInterleaved = totalTime > TimeSpan.Zero
            ? (long)Math.Round(totalTime.TotalSeconds * sampleRate) * channels
            : 0;

        // WAV 的 RIFF/data 长度是 32 位有符号，超过 4 GB 就没法写。
        if (totalInterleaved > (int.MaxValue - 44) / 2L)
        {
            throw new InvalidOperationException("音频太长，超过 WAV 文件 4 GB 的长度上限。");
        }

        int blockAlign = channels * (BitsPerSample / 8);
        int byteRate = sampleRate * blockAlign;

        using var output = new FileStream(
            outputPath,
            FileMode.Create,
            FileAccess.ReadWrite,
            FileShare.None);

        using var writer = new BinaryWriter(output, Encoding.ASCII, leaveOpen: true);

        // ---- RIFF / WAVE 头（大小先占位，写完再回填） ----
        WriteAscii(writer, "RIFF");
        long riffSizePosition = output.Position;
        writer.Write(0);
        WriteAscii(writer, "WAVE");

        WriteAscii(writer, "fmt ");
        writer.Write(16);                 // fmt 块长度
        writer.Write((short)1);           // 1 = PCM
        writer.Write((short)channels);
        writer.Write(sampleRate);
        writer.Write(byteRate);
        writer.Write((short)blockAlign);
        writer.Write((short)BitsPerSample);

        WriteAscii(writer, "data");
        long dataSizePosition = output.Position;
        writer.Write(0);                  // data 长度占位

        // ---- 解码并写样本 ----
        var buffer = new float[ReadChunkFrames * channels];
        long writtenSamples = 0;
        int lastPercent = -1;
        int read;

        while ((read = reader.ReadSamples(buffer, 0, buffer.Length)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // 只写完整帧，否则 blockAlign 会对不齐。
            read -= read % channels;

            if (read == 0)
            {
                break;
            }

            for (int i = 0; i < read; i++)
            {
                writer.Write(ToPcm16(buffer[i]));
            }

            writtenSamples += read;

            if (progress is not null && totalInterleaved > 0)
            {
                int percent = (int)(writtenSamples * 100 / totalInterleaved);

                if (percent != lastPercent)
                {
                    lastPercent = percent;
                    progress.Report(Math.Clamp(percent / 100.0, 0, 1));
                }
            }
        }

        if (writtenSamples == 0)
        {
            throw new InvalidDataException("OGG 里没有可解码的音频样本。");
        }

        // ---- 回填两个长度字段 ----
        long dataBytes = writtenSamples * 2;
        long fileEnd = output.Position;

        if (fileEnd - 8 > int.MaxValue || dataBytes > int.MaxValue)
        {
            throw new InvalidOperationException("输出超过 WAV 文件 4 GB 的长度上限。");
        }

        writer.Flush();
        output.Position = riffSizePosition;
        writer.Write((int)(fileEnd - 8));
        output.Position = dataSizePosition;
        writer.Write((int)dataBytes);
        writer.Flush();

        progress?.Report(1.0);
    }

    /// <summary>写 4 个 ASCII 字节。用带长度的重载，避免依赖 <c>Write(byte[])</c> 的细节。</summary>
    private static void WriteAscii(BinaryWriter writer, string text)
        => writer.Write(Encoding.ASCII.GetBytes(text), 0, text.Length);

    private static short ToPcm16(float sample)
    {
        float clamped = sample > 1f ? 1f : (sample < -1f ? -1f : sample);
        return (short)MathF.Round(clamped * 32767f);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // 临时文件删不掉不影响结果，留着让系统清理。
        }
        catch (UnauthorizedAccessException)
        {
            // 同上。
        }
    }
}
