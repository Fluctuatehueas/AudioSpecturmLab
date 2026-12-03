namespace WallPaperAudioProcessing.Model.Error;

/// <summary>
/// 音频文件读取失败时抛出。把 NAudio 内部五花八门的异常统一成一种，
/// 让上层的 catch 不需要认识第三方异常类型。
///
/// <para>
/// 只用来表达「这个文件读不了」这一类可预期的失败：文件不存在、格式不支持、
/// 文件被占用、内容损坏。编程错误（参数传错、空引用）仍然走标准的 .NET 异常，
/// 不要用这个类型包住。
/// </para>
///
/// <para>
/// 线程约定：异常对象构造后不可变，可以跨线程传递。
/// </para>
/// </summary>
public sealed class AudioLoadException : Exception
{
    /// <summary>
    /// 创建加载失败异常。
    /// </summary>
    /// <param name="filePath">出问题的文件路径，会原样保留在 <see cref="FilePath"/> 里供上层提示用户。</param>
    /// <param name="message">面向人的失败原因，建议写清「哪个环节失败」，而不是直接贴原始异常消息。</param>
    /// <param name="innerException">被包装的底层异常，调试时用得到。</param>
    public AudioLoadException(string filePath, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        FilePath = filePath;
    }

    /// <summary>导致失败的文件路径。</summary>
    public string FilePath { get; }
}
