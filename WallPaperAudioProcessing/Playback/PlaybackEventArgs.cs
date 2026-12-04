namespace WallPaperAudioProcessing.Playback;

/// <summary>
/// 每一帧（或每次手动轮询）的播放位置快照。
/// </summary>
public readonly struct PlaybackPositionEventArgs
{
    /// <summary>创建快照。</summary>
    /// <param name="positionSeconds">当前位置（秒）。</param>
    /// <param name="durationSeconds">总时长（秒）。0 表示未知。</param>
    public PlaybackPositionEventArgs(double positionSeconds, double durationSeconds)
    {
        PositionSeconds = positionSeconds;
        DurationSeconds = durationSeconds;
    }

    /// <summary>当前位置（秒）。</summary>
    public double PositionSeconds { get; }

    /// <summary>总时长（秒）。0 表示未知。</summary>
    public double DurationSeconds { get; }

    /// <summary>播放进度，0~1；时长未知时为 0。</summary>
    public double Progress => DurationSeconds > 0
        ? Math.Clamp(PositionSeconds / DurationSeconds, 0, 1)
        : 0;
}

/// <summary>
/// 播放状态发生迁移时的参数。
/// </summary>
public readonly struct PlaybackStateChangedEventArgs
{
    /// <summary>创建参数。</summary>
    /// <param name="previousState">迁移前状态。</param>
    /// <param name="state">迁移后状态。</param>
    /// <param name="positionSeconds">迁移发生时的位置（秒）。</param>
    public PlaybackStateChangedEventArgs(
        AudioPlaybackState previousState,
        AudioPlaybackState state,
        double positionSeconds)
    {
        PreviousState = previousState;
        State = state;
        PositionSeconds = positionSeconds;
    }

    /// <summary>迁移前状态。</summary>
    public AudioPlaybackState PreviousState { get; }

    /// <summary>迁移后状态。</summary>
    public AudioPlaybackState State { get; }

    /// <summary>迁移发生时的位置（秒）。</summary>
    public double PositionSeconds { get; }
}
