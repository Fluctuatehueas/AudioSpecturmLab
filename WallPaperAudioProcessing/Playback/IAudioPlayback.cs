namespace WallPaperAudioProcessing.Playback;

/// <summary>
/// 播放后端抽象：Core 只依赖这组最小操作，不关心音频是走 MCI、WASAPI 还是别的。
///
/// <para>
/// 🎯 为什么把它抽出来：律动会话需要「当前播放到哪了」。这本来可以由调用方
/// 自己用渲染时钟推算，但那样会和真实声音慢慢漂移。把「谁在出声、放到哪」
/// 收成一个接口后，Core 每帧向它要位置，换成任何音频后端都不影响律动逻辑。
/// </para>
///
/// <para>
/// 默认实现是 Windows MCI（<c>MciAudioPlayback</c>，internal）。它零依赖、
/// 支持 wav / mp3 等系统编解码器认识的格式，但位置精度只有几十毫秒。
/// 需要严格音画同步或跨平台时，请实现本接口并通过
/// <c>new AudioProcessor(playback)</c> 注入。
/// </para>
///
/// <para>
/// 线程约定：Core 会从调用 <c>Update</c> 的线程串行访问同一实例，
/// 但实现仍应自己加锁 —— 属性查询可能在事件处理期间被间接调用。
/// </para>
///
/// <para>
/// 生命周期：<see cref="Close"/> 只释放当前文件，对象仍可再次 <see cref="Open"/>；
/// <see cref="IDisposable.Dispose"/> 表示彻底不再使用。所有方法在未打开时
/// 应有明确行为（属性返回零值，控制命令抛 <see cref="InvalidOperationException"/>）。
/// </para>
/// </summary>
public interface IAudioPlayback : IDisposable
{
    /// <summary>是否已经打开了一个文件。</summary>
    bool IsOpen { get; }

    /// <summary>当前是否正在出声。</summary>
    bool IsPlaying { get; }

    /// <summary>当前位置。未打开时应返回 <see cref="TimeSpan.Zero"/>。</summary>
    TimeSpan Position { get; }

    /// <summary>打开文件。重复打开应先关闭旧文件。</summary>
    /// <param name="filePath">音频文件的完整路径。</param>
    /// <exception cref="FileNotFoundException">文件不存在。</exception>
    /// <exception cref="InvalidOperationException">后端打不开该格式。</exception>
    /// <exception cref="PlatformNotSupportedException">当前平台不支持该后端。</exception>
    void Open(string filePath);

    /// <summary>开始或继续播放。必须先 <see cref="Open"/>。</summary>
    void Play();

    /// <summary>暂停并保留位置。</summary>
    void Pause();

    /// <summary>停止并把位置归零。</summary>
    void Stop();

    /// <summary>跳转到指定位置。</summary>
    /// <param name="position">目标位置；超出范围由实现夹取。</param>
    void Seek(TimeSpan position);

    /// <summary>关闭当前文件，保留对象以便再次打开。</summary>
    void Close();
}
