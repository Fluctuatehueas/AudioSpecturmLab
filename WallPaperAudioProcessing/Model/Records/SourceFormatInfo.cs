namespace WallPaperAudioProcessing.Model.Records;

/// <summary>
/// 音频文件「容器/编码」层面的信息，描述的是磁盘上的原始格式，
/// 而不是解码后交给我们处理的内存格式。
///
/// <para>
/// 为什么要分开两个概念：无论源文件是 16 位 PCM 还是 MP3，
/// 解码后统一都是 32 位浮点。上层做 DSP 只看解码后格式，
/// 但排查「这个文件为什么音量偏小」时必须看源格式，所以两者都留。
/// </para>
///
/// <para>
/// 线程约定：不可变记录类型，跨线程传递安全。
/// 由 <see cref="Core.AudioProbe"/> 在探测阶段构造。
/// </para>
/// </summary>
/// <param name="Container">容器类型，如 WAV、MP3、AIFF；无法识别时给扩展名或「未知」。</param>
/// <param name="Encoding">编码方式描述，如 PCM 16-bit、MPEG Layer III。</param>
/// <param name="BitsPerSample">源文件的量化位深；压缩格式或探测失败时为 null。</param>
/// <param name="BitrateKbps">平均码率（kbps）；无法计算时为 null。</param>
public sealed record SourceFormatInfo(
    string Container,
    string Encoding,
    int? BitsPerSample = null,
    int? BitrateKbps = null)
{
    /// <summary>
    /// 构造一个「探测不出细节」的占位实例。
    /// 调用方拿到它时应当按「只有容器名可靠」来处理，不要据此推断位深。
    /// </summary>
    /// <param name="container">容器名或扩展名。</param>
    /// <param name="encoding">说明文案。</param>
    public static SourceFormatInfo Unresolved(string container, string encoding)
        => new(container, encoding);
}
