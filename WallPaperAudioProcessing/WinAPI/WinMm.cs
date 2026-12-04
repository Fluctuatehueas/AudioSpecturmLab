using System.Runtime.InteropServices;
using System.Text;

namespace WallPaperAudioProcessing.WinAPI;

/// <summary>
/// winmm.dll 的 P/Invoke 定义。
///
/// <para>
/// 状态：默认播放器 <c>MciAudioPlayback</c> 通过本类发命令。
/// 解码与信息统计仍走 NAudio，winmm 只负责播放与位置查询。
/// </para>
///
/// <para>
/// 线程约定：这些是纯函数式的外部调用，本身无状态可共享。
/// 但 MCI 是<b>命令队列式</b>的全局资源，同一个 alias（设备别名）的操作必须串行 ——
/// 多线程同时对同一 alias 发 open/close 会让内部状态错乱。
/// 默认播放器 <c>MciAudioPlayback</c> 用实例锁串行化了同一 alias 的所有命令。
/// </para>
///
/// <para>
/// 为什么用 <see cref="DllImportAttribute"/> 而不是新的 LibraryImport 源生成器：
/// 后者要求项目开启 unsafe 相关的生成配置，且对字符串封送有额外约束。
/// 这个类库目前没有 Native AOT 需求，DllImport 更省事、可读性也更好。
/// 等真的要做 AOT 发布时再统一迁移。
/// </para>
/// </summary>
internal static class WinMm
{
    /// <summary>winmm.dll 的模块名，集中在这里避免每个签名重复字符串。</summary>
    private const string Library = "winmm.dll";

    /// <summary>
    /// MCI 万能命令入口。所有播放控制最后都翻译成一条命令行字符串发出去。
    ///
    /// <para>
    /// 这条 API 的坑：它通过返回码报告错误，而不是抛异常。
    /// 返回 0 表示成功，非 0 需要用 <c>mciGetErrorString</c> 翻译成文本。
    /// 调用方务必检查返回值，否则会得到「命令没执行但程序毫不知情」的静默失败。
    /// </para>
    /// </summary>
    /// <param name="command">MCI 命令字符串，例如 <c>open "C:\a.mp3" alias track</c>。</param>
    /// <param name="returnString">
    /// 用于接收查询结果的缓冲区。发 <c>status</c> / <c>position</c> 这类查询命令时传入；
    /// 纯控制命令（play/pause/close）传 null 即可。
    /// </param>
    /// <param name="returnLength">缓冲区字符数。<paramref name="returnString"/> 为 null 时忽略。</param>
    /// <param name="callbackWindowHandle">通知窗口句柄，不需要回调时传 <see cref="IntPtr.Zero"/>。</param>
    /// <returns>MCI 错误码，0 为成功。</returns>
    [DllImport(Library, EntryPoint = "mciSendStringW", CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern int SendString(
        string command,
        StringBuilder? returnString,
        int returnLength,
        IntPtr callbackWindowHandle);

    /// <summary>
    /// 把 MCI 错误码翻译成可读文本。
    ///
    /// <para>
    /// 调用方：只在 <see cref="SendString"/> 返回非 0 时调用，
    /// 并且一定要先确认缓冲区够大（256 字符起步），否则会拿到截断的说明。
    /// </para>
    /// </summary>
    /// <param name="errorCode">来自 <see cref="SendString"/> 的返回码。</param>
    /// <param name="errorText">接收错误描述的缓冲区。</param>
    /// <param name="errorTextLength">缓冲区字符数。</param>
    /// <returns>成功返回 true。</returns>
    [DllImport(Library, EntryPoint = "mciGetErrorStringW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetErrorString(
        int errorCode,
        StringBuilder errorText,
        int errorTextLength);

    /// <summary>
    /// 提高系统计时器精度到指定毫秒（1 表示最高精度）。
    ///
    /// <para>
    /// 用途：做「按播放时间采样特征」的轮询循环时，默认 15.6ms 的调度粒度会导致
    /// 采样点抖动，视觉效果就是相机一顿一顿的。当前默认播放器<b>没有</b>调用它：
    /// 位置由宿主渲染循环按帧查询，视觉节奏由宿主决定；需要更细的调度时再启用。
    /// </para>
    ///
    /// <para>
    /// 重要约束：这是<b>全局</b>设置，会影响整机功耗（阻止 CPU 进入深睡）。
    /// 必须成对调用 <see cref="EndPeriod"/>，且只在播放期间持有。
    /// 从 Windows 10 2004 起，进程级别的粒度改变会优先于全局设置，
    /// 但成对释放这个习惯仍然要保留。
    /// </para>
    /// </summary>
    /// <param name="periodMilliseconds">期望的计时器周期（毫秒），1 为最高精度。</param>
    /// <returns>0 表示成功，非 0 为设备错误码。</returns>
    [DllImport(Library, EntryPoint = "timeBeginPeriod", SetLastError = true)]
    internal static extern uint BeginPeriod(uint periodMilliseconds);

    /// <summary>
    /// 恢复计时器精度。必须与 <see cref="BeginPeriod"/> 配对，异常路径上也要记得调用
    /// （建议用 try/finally，否则一次崩溃就把整机精度永久拉高了）。
    /// </summary>
    /// <param name="periodMilliseconds">与 BeginPeriod 相同的数值。</param>
    /// <returns>0 表示成功。</returns>
    [DllImport(Library, EntryPoint = "timeEndPeriod", SetLastError = true)]
    internal static extern uint EndPeriod(uint periodMilliseconds);
}
