namespace WallPaperAudioProcessing.WinAPI;

/// <summary>
/// MCI 命令字符串的构造函数集合。
///
/// <para>
/// 和 <see cref="WinMm"/> 分开放的原因：那个文件是「怎么调 DLL」，
/// 这个是「命令怎么写」。MCI 的坑几乎全在命令字符串的语法上
/// （引号、别名、位置单位），跟 P/Invoke 签名没关系，
/// 混在一起写会让人以为改签名就能解决问题。
/// </para>
///
/// <para>
/// 状态：默认播放器 <c>MciAudioPlayback</c> 使用本类。
/// 这里是纯字符串拼接，<b>不做任何 IO</b>，所以随便调用都不会有副作用。
/// 真正发命令仍然要经过 <see cref="WinMm.SendString"/> 并检查返回码。
/// </para>
///
/// <para>
/// 线程约定：静态无状态，多线程并发调用安全。
/// 但拼出来的命令交给 MCI 后，同一个 alias 的操作必须由上层串行化。
/// </para>
/// </summary>
internal static class MciCommands
{
    /// <summary>
    /// 打开音频文件并登记一个设备别名。之后的 play/pause/close 都用别名寻址，
    /// 不用再重复传路径。
    ///
    /// <para>
    /// 注意：路径必须用双引号包住，否则含空格的路径（桌面用户十有八九放在
    /// <c>C:\Users\Some Name\Music</c>）会让 MCI 把路径从空格处截断。
    /// </para>
    /// </summary>
    /// <param name="filePath">音频文件的完整路径。</param>
    /// <param name="alias">设备别名，建议用不带空格和引号的短标识，例如 <c>wp_track</c>。</param>
    /// <param name="deviceType">
    /// 可选的 MCI 设备类型，例如 <c>waveaudio</c> / <c>mpegvideo</c>。
    /// 传 null 时让 MCI 按扩展名自动选择；WAV 建议显式传 <c>waveaudio</c>。
    /// </param>
    public static string Open(string filePath, string alias, string? deviceType = null)
        => deviceType is null
            ? $"open \"{filePath}\" alias {alias}"
            : $"open \"{filePath}\" type {deviceType} alias {alias}";

    /// <summary>
    /// 开始播放。不加 <c>wait</c> 参数即为异步返回，适合在 UI 线程调用 ——
    /// 一旦加上 wait，调用线程会被阻塞到整首歌播完。
    /// </summary>
    /// <param name="alias">设备别名。</param>
    /// <param name="fromMilliseconds">
    /// 起播位置（毫秒）。传 null 表示从头开始。用于「拖动进度条后跳转」的场景。
    /// </param>
    public static string Play(string alias, long? fromMilliseconds = null)
        => fromMilliseconds is { } ms
            ? $"play {alias} from {ms}"
            : $"play {alias}";

    /// <summary>暂停当前播放，保留位置以便后续 resume。</summary>
    /// <param name="alias">设备别名。</param>
    public static string Pause(string alias) => $"pause {alias}";

    /// <summary>从暂停位置继续播放。</summary>
    /// <param name="alias">设备别名。</param>
    public static string Resume(string alias) => $"resume {alias}";

    /// <summary>停止播放并把位置归零。注意与 <see cref="Pause"/> 的区别。</summary>
    /// <param name="alias">设备别名。</param>
    public static string Stop(string alias) => $"stop {alias}";

    /// <summary>
    /// 跳转到指定位置，不改变播放/暂停状态。
    /// 位置单位是毫秒，与 <see cref="QueryPositionMilliseconds"/> 一致。
    /// </summary>
    /// <param name="alias">设备别名。</param>
    /// <param name="milliseconds">目标位置（毫秒）。</param>
    public static string Seek(string alias, long milliseconds) => $"seek {alias} to {milliseconds}";

    /// <summary>关闭并释放设备别名。打开过的别名必须显式关闭，否则资源会一直挂着。</summary>
    /// <param name="alias">设备别名。</param>
    public static string Close(string alias) => $"close {alias}";

    /// <summary>
    /// 查询当前播放位置，单位毫秒。这条命令的返回值通过
    /// <see cref="WinMm.SendString"/> 的 <c>returnString</c> 参数回传，
    /// 拿到的是一串数字文本，需要再 <c>long.TryParse</c>。
    ///
    /// <para>
    /// 这是「相机跟随音频律动」的关键一环：用它把播放时间映射到特征轨道上的采样位置。
    /// 精度大约是几十毫秒（受 MCI 内部更新粒度限制），做视觉律动够用，
    /// 但如果你要做严格的音画同步（比如对口型），就得换 WASAPI 的播放位置。
    /// </para>
    /// </summary>
    /// <param name="alias">设备别名。</param>
    public static string QueryPositionMilliseconds(string alias) => $"status {alias} position";

    /// <summary>
    /// 查询播放状态，返回 <c>playing</c> / <c>paused</c> / <c>stopped</c> 之一。
    /// 同样通过 <c>returnString</c> 回传。
    /// </summary>
    /// <param name="alias">设备别名。</param>
    public static string QueryMode(string alias) => $"status {alias} mode";

    /// <summary>
    /// 查询总长度（毫秒），用于提前知道轨道时长。
    /// </summary>
    /// <param name="alias">设备别名。</param>
    public static string QueryLengthMilliseconds(string alias) => $"status {alias} length";
}
