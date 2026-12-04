namespace WallPaperAudioProcessing.Rhythm;

/// <summary>
/// 律动事件源。消费方只依赖事件，不关心采样、平滑、映射、跳转检测这些机制。
///
/// <para>
/// 接口刻意只声明事件，不掺播放控制或数据访问 —— 这样
/// <see cref="RhythmBehaviour"/>、<see cref="RhythmBinding"/> 之类的消费端
/// 可以依赖最小契约，测试时也能用假实现替换。
/// </para>
///
/// <para>
/// 线程约定：事件在调用 <c>Update</c> 的线程上<b>同步</b>触发。
/// WPF 里如果 Update 在渲染循环（UI 线程）里调，处理函数可以直接改属性；
/// 如果在后台线程驱动，需要自己 Dispatcher 回 UI。
/// </para>
/// </summary>
public interface IRhythmEventSource
{
    /// <summary>
    /// 每个有新数据的帧触发。<see cref="RhythmEventOptions.SkipDuplicateFrames"/>
    /// 为 true 时，重复帧不会触发。
    /// </summary>
    event EventHandler<RhythmFrameEventArgs>? Frame;

    /// <summary>
    /// 任一轴的值变化超过阈值时触发。位移的 X / Y 分别触发。
    /// </summary>
    event EventHandler<RhythmAxisChangedEventArgs>? AxisChanged;

    /// <summary>
    /// 任一轴变化得足够快时触发（瞬态，不是节拍）。可用
    /// <see cref="RhythmEventOptions.ImpulseThreshold"/> 关闭。
    /// </summary>
    event EventHandler<RhythmImpulseEventArgs>? Impulse;

    /// <summary>
    /// 播放时间不连续（拖动进度条、循环回绕）时触发。
    /// </summary>
    event EventHandler<RhythmSeekEventArgs>? Seeked;

    /// <summary>
    /// 播放到结尾时触发一次；往回跳转后会重新武装。
    /// </summary>
    event EventHandler? Completed;
}
