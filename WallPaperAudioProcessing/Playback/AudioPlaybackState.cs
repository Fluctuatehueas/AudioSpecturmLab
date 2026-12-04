namespace WallPaperAudioProcessing.Playback;

/// <summary>
/// 播放器的对外状态。只描述「当前这一刻」，不包含时间轴。
/// </summary>
public enum AudioPlaybackState
{
    /// <summary>已停止（或尚未开始）。位置通常归零。</summary>
    Stopped = 0,

    /// <summary>正在播放。</summary>
    Playing = 1,

    /// <summary>已暂停，位置保留。</summary>
    Paused = 2,
}
