using System.Runtime.InteropServices;

namespace WallPaperAudioProcessing.WinAPI;

/// <summary>
/// kernel32.dll 的 P/Invoke 定义（只取当前规划真正需要的几个）。
///
/// <para>
/// 状态：高精度计时这组在本阶段「预留但未使用」。当前用 <see cref="System.Diagnostics.Stopwatch"/>
/// 就足够量解码耗时，它内部已经调用了同样的 QPC。
/// 之所以还是定义出来：等做到「按播放时间插值采样」时，需要比 Stopwatch
/// 更细的语义控制（比如取原始计数值做差值以避开浮点累计误差），
/// 那时候直接用手上这套，不用再翻一遍文档。
/// </para>
///
/// <para>
/// 线程约定：全部是无状态的系统调用，任意线程可并发调用。
/// 其中 <see cref="QueryPerformanceFrequency"/> 的返回值在进程生命周期内恒定，
/// 只需要取一次并缓存，不要放进循环里反复调用。
/// </para>
/// </summary>
internal static class Kernel32
{
    private const string Library = "kernel32.dll";

    /// <summary>
    /// 取高精度计数器当前值。分辨率依赖硬件，通常远高于 1 微秒。
    ///
    /// <para>
    /// 使用方式：读两次、相减、再除以 <see cref="QueryPerformanceFrequency"/> 给出的频率，
    /// 得到秒数。单次读数本身没有意义 —— 它的起点是随机的。
    /// </para>
    /// </summary>
    /// <param name="counter">接收计数值的输出参数。</param>
    /// <returns>成功返回 true；在极老的单核机器上可能失败。</returns>
    [DllImport(Library, EntryPoint = "QueryPerformanceCounter", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool QueryPerformanceCounter(out long counter);

    /// <summary>
    /// 取高精度计数器的频率（每秒计数次数）。
    /// 调用方注意：这个值不会变，缓存在静态字段里即可。
    /// </summary>
    /// <param name="frequency">接收频率的输出参数。</param>
    /// <returns>成功返回 true。</returns>
    [DllImport(Library, EntryPoint = "QueryPerformanceFrequency", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool QueryPerformanceFrequency(out long frequency);

    /// <summary>
    /// 系统已开机毫秒数（64 位，不会像 GetTickCount 那样 49 天回绕）。
    ///
    /// <para>
    /// 精度只有 10~16ms，不适合做特征采样的时间基准，只适合打日志时间戳
    /// 或者判断「两次调用隔了多久」的粗粒度场景。
    /// </para>
    /// </summary>
    [DllImport(Library, EntryPoint = "GetTickCount64")]
    internal static extern ulong GetTickCount64();
}
