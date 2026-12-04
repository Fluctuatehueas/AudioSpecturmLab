using WallPaperAudioProcessing.Model;
using WallPaperAudioProcessing.Model.Analysis;
using WallPaperAudioProcessing.Model.Options;
using WallPaperAudioProcessing.Playback;
using WallPaperAudioProcessing.Rhythm;

namespace WallPaperAudioProcessing.Core;

/// <summary>
/// Core 的「当前音频」部分：持有当前律动会话、播放后端与播放位置。
///
/// <para>
/// 职责分工：
/// </para>
/// <list type="bullet">
/// <item>分析类方法（<c>CreateBundle</c> 等）仍然是无状态的，可以并发调用；</item>
/// <item>这里的成员描述「当前打开的那一首歌」，由 <c>AudioProcessor</c> 串行调用；</item>
/// <item>换歌时先构建新会话，成功后才替换代理目标 —— 失败不会把旧会话弄丢。</item>
/// </list>
///
/// <para>
/// 线程约定：<see cref="_audioGate"/> 只保护状态字段，不在持锁期间触发律动事件。
/// 会话的 <c>Update</c> 在锁外执行，避免事件处理器回调 Core 时死锁。
/// </para>
/// </summary>
public sealed partial class AudioProcessCore
{
    private readonly Lock _audioGate = new();

    // RhythmSession 明确不是线程安全的；所有 Update 都从这里串行化，
    // 避免「渲染线程 Update」和「UI 线程 Seek/Play」同时推进同一个会话。
    private readonly Lock _sessionGate = new();

    private RhythmSession? _rhythmSession;
    private AudioAnalysisBundle? _motionBundle;
    private IAudioPlayback? _playback;
    private string? _currentPath;
    private double _duration;
    private double _position;
    private double _pendingSeekSeconds = -1;
    private AudioPlaybackState _playbackState = AudioPlaybackState.Stopped;

    // 刚发出 play/resume/seek 时，后端的状态查询可能短暂滞后。
    // 结束判定要等这个时间窗过去，避免「刚拖到结尾附近就被误判为播完」。
    private long _playbackResumeTicks;

    // 每次播放控制 / 换歌都自增。Pump 在推进会话前后对比它：
    // 如果事件处理器在 Update 期间调用了 Seek/Play/Stop，这一帧的位置快照已过期，
    // 不能再写回状态，否则会把用户刚做的操作覆盖掉。
    private int _audioRevision;

    // RhythmSession.Update 的递归保护：事件处理器里如果又调用 Seek/Play，
    // 嵌套的那次会话推进会被跳过，留给下一帧按新位置处理。
    private bool _isUpdatingSession;

    /// <summary>
    /// 进程级律动事件源（代理）。订阅它即可跨歌接收事件；
    /// 当前没有音频时它只是不发声，不会抛异常。
    /// </summary>
    internal IRhythmEventSource RhythmSource => RhythmSessionHub.Source;

    /// <summary>当前音频的律动分析包；没有打开音频时为 null。</summary>
    internal AudioAnalysisBundle? CurrentMotionBundle
    {
        get
        {
            lock (_audioGate)
            {
                return _motionBundle;
            }
        }
    }

    /// <summary>当前音频的静态信息；没有打开音频时为 null。</summary>
    internal AudioFileInfo? CurrentInfo
    {
        get
        {
            lock (_audioGate)
            {
                return _motionBundle?.Info;
            }
        }
    }

    /// <summary>当前音频的完整路径；没有打开音频时为 null。</summary>
    internal string? CurrentPath
    {
        get
        {
            lock (_audioGate)
            {
                return _currentPath;
            }
        }
    }

    /// <summary>当前播放位置（秒）。未打开音频时为 0。</summary>
    internal double Position
    {
        get
        {
            lock (_audioGate)
            {
                return _position;
            }
        }
    }

    /// <summary>当前音频时长（秒）。未打开音频时为 0。</summary>
    internal double Duration
    {
        get
        {
            lock (_audioGate)
            {
                return _duration;
            }
        }
    }

    /// <summary>当前播放状态。</summary>
    internal AudioPlaybackState PlaybackState
    {
        get
        {
            lock (_audioGate)
            {
                return _playbackState;
            }
        }
    }

    /// <summary>
    /// 打开一段音频，只构建「律动包」并切换当前会话，不负责可视化数据。
    ///
    /// <para>
    /// 可视化用的频谱/柱状图数据仍由调用方按需调用
    /// <see cref="CreateBundle(string, SpectrumAnalysisOptions?, EnvelopeOptions?, NormalizationOptions?)"/>，
    /// 这样两边可以使用不同的窗长与频带数：律动要跟手（512 / 三带），
    /// 画柱子要分辨率（2048 / 十六带）。
    /// </para>
    ///
    /// <para>
    /// 成功后会停止并关闭旧的播放后端；新播放后端在第一次 <see cref="PlayAudio"/> 时才打开。
    /// 构建失败（解码错误、参数非法）时旧会话与旧播放状态保持不变。
    /// </para>
    /// </summary>
    /// <param name="filePath">音频文件路径。</param>
    /// <param name="motionOptions">律动分析参数；传 null 用三带 / 512 / Hann。</param>
    /// <param name="mappingOptions">三轴映射；传 null 按频带数自动选择。</param>
    /// <param name="rhythmEventOptions">事件判定参数；传 null 用默认值。</param>
    /// <returns>律动分析包。</returns>
    internal AudioAnalysisBundle OpenMotionBundle(
        string filePath,
        SpectrumAnalysisOptions? motionOptions = null,
        TransformMappingOptions? mappingOptions = null,
        RhythmEventOptions? rhythmEventOptions = null)
    {
        EnsureInitialized();
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        string fullPath = Path.GetFullPath(filePath);
        SpectrumAnalysisOptions options = motionOptions ?? CreateDefaultMotionOptions();

        AudioAnalysisBundle bundle = CreateBundle(fullPath, options, EnvelopeOptions.ForScale);
        RhythmSession session = RhythmSession.Create(bundle, mappingOptions, rhythmEventOptions);

        lock (_audioGate)
        {
            // 分析可能耗时几十到几百毫秒，期间引擎可能已被 Shutdown。
            // 重新断言一次，避免把新会话装进已关闭的引擎。
            EnsureInitialized();
            ApplyMotionBundleLocked(bundle, session, fullPath);
        }

        return bundle;
    }

    /// <summary>
    /// 用已经构建好的律动包切换当前会话，<b>不重新解码、不重新分析</b>。
    ///
    /// <para>
    /// 适合「已经为可视化解码过一次，顺便用同一个 <c>AudioClip</c> 建了三带律动包」的场景。
    /// 调用方负责保证 <paramref name="motionBundle"/> 是至少三带的律动包；
    /// 索引映射是否合理仍由 <see cref="RhythmSession.Create"/> 校验。
    /// </para>
    ///
    /// <para>
    /// 播放路径取自 <c>motionBundle.Info.FilePath</c>，第一次 <see cref="PlayAudio"/>
    /// 时惰性打开播放后端。
    /// </para>
    /// </summary>
    /// <param name="motionBundle">已构建好的律动分析包。</param>
    /// <param name="mappingOptions">三轴映射；传 null 按频带数自动选择。</param>
    /// <param name="rhythmEventOptions">事件判定参数；传 null 用默认值。</param>
    /// <returns>传入的律动包，方便链式使用。</returns>
    /// <exception cref="ArgumentNullException"><paramref name="motionBundle"/> 为 null。</exception>
    internal AudioAnalysisBundle OpenMotionBundle(
        AudioAnalysisBundle motionBundle,
        TransformMappingOptions? mappingOptions = null,
        RhythmEventOptions? rhythmEventOptions = null)
    {
        EnsureInitialized();
        ArgumentNullException.ThrowIfNull(motionBundle);

        string fullPath = Path.GetFullPath(motionBundle.Info.FilePath);
        RhythmSession session = RhythmSession.Create(motionBundle, mappingOptions, rhythmEventOptions);

        lock (_audioGate)
        {
            EnsureInitialized();
            ApplyMotionBundleLocked(motionBundle, session, fullPath);
        }

        return motionBundle;
    }

    /// <summary>调用方必须持有 <see cref="_audioGate"/>；完成会话切换并把播放状态归零。</summary>
    private void ApplyMotionBundleLocked(
        AudioAnalysisBundle bundle,
        RhythmSession session,
        string fullPath)
    {
        StopAndClosePlaybackLocked();

        _motionBundle = bundle;
        _rhythmSession = session;
        _currentPath = fullPath;
        _duration = bundle.Features.Duration;
        _position = 0;
        _pendingSeekSeconds = -1;
        _playbackState = AudioPlaybackState.Stopped;
        _audioRevision++;

        RhythmSessionHub.SetSession(session);
    }

    /// <summary>关闭当前音频：停止播放、清空会话，并让代理不再指向任何目标。</summary>
    internal void CloseAudio()
    {
        lock (_audioGate)
        {
            StopAndClosePlaybackLocked();

            _motionBundle = null;
            _rhythmSession = null;
            _currentPath = null;
            _duration = 0;
            _position = 0;
            _pendingSeekSeconds = -1;
            _playbackState = AudioPlaybackState.Stopped;
            _audioRevision++;

            RhythmSessionHub.SetSession(null);
        }
    }

    /// <summary>
    /// 开始或继续播放当前音频。播放后端在第一次调用时惰性打开。
    /// </summary>
    /// <exception cref="InvalidOperationException">当前没有打开音频，或后端拒绝播放。</exception>
    internal void PlayAudio()
    {
        RhythmSession session;

        lock (_audioGate)
        {
            session = _rhythmSession
                ?? throw new InvalidOperationException("当前没有打开的音频，请先调用 Open。");

            if (_currentPath is null)
            {
                throw new InvalidOperationException("当前没有打开的音频，请先调用 Open。");
            }

            IAudioPlayback playback = _playback ??= new MciAudioPlayback();

            bool openedNow = false;

            if (!playback.IsOpen)
            {
                playback.Open(_currentPath);
                openedNow = true;
            }

            if (_pendingSeekSeconds >= 0)
            {
                playback.Seek(TimeSpan.FromSeconds(_pendingSeekSeconds));
                _pendingSeekSeconds = -1;
            }
            else if (_duration > 0 && _position >= _duration - 0.05)
            {
                // 播到结尾后再次 Play：先回到起点。用 Stop 而不是 Seek，
                // 同时把播放器内部的「正在播放」意图清掉，避免紧接着的 Play 被当成重复起播。
                try
                {
                    playback.Stop();
                }
                catch
                {
                    playback.Seek(TimeSpan.Zero);
                }

                _position = 0;
            }
            else if (openedNow && _position > 0)
            {
                // 播放后端是刚打开的（例如中途换过后端），把逻辑位置同步过去。
                playback.Seek(TimeSpan.FromSeconds(_position));
            }

            playback.Play();
            _playbackState = AudioPlaybackState.Playing;
            _playbackResumeTicks = Environment.TickCount64;
            _audioRevision++;
        }

        // 锁外触发首帧（或继续帧），事件处理器可以安全回调 Core。
        // 多个线程同时推进会话时靠 _sessionGate 串行；嵌套推进直接跳过。
        TryAdvanceSession(session, _position);
    }

    /// <summary>暂停当前播放并保留位置。</summary>
    internal void PauseAudio()
    {
        lock (_audioGate)
        {
            if (_playbackState != AudioPlaybackState.Playing || _playback is not { IsOpen: true })
            {
                return;
            }

            try
            {
                _playback.Pause();
            }
            catch
            {
                // 刚发出 play 时后端可能还没进入 playing。Pause 失败也把逻辑状态
                // 记为暂停，否则界面会卡在「播放中」且没有任何办法退出去。
            }

            _playbackState = AudioPlaybackState.Paused;
            _audioRevision++;
        }
    }

    /// <summary>停止当前播放并把位置归零。</summary>
    internal void StopAudio()
    {
        RhythmSession? session;

        lock (_audioGate)
        {
            if (_playback is { IsOpen: true })
            {
                try
                {
                    _playback.Stop();
                }
                catch
                {
                    // 停止失败不应阻止把逻辑状态归零。
                }
            }

            _position = 0;
            _pendingSeekSeconds = -1;
            _playbackState = AudioPlaybackState.Stopped;
            _audioRevision++;
            session = _rhythmSession;
        }

        if (session is not null)
        {
            TryAdvanceSession(session, 0);
        }
    }

    /// <summary>跳转到指定位置；未打开播放后端时记为待生效位置。</summary>
    /// <param name="seconds">目标位置（秒），越界会被夹到 [0, 时长]。</param>
    /// <exception cref="ArgumentOutOfRangeException">位置不是有限数。</exception>
    internal void SeekAudio(double seconds)
    {
        if (!double.IsFinite(seconds))
        {
            throw new ArgumentOutOfRangeException(
                nameof(seconds), seconds, "播放位置必须是有限数。");
        }

        RhythmSession session;
        double clamped;

        lock (_audioGate)
        {
            if (_rhythmSession is null)
            {
                return;
            }

            clamped = _duration > 0
                ? Math.Clamp(seconds, 0, _duration)
                : Math.Max(0, seconds);

            if (_playback is { IsOpen: true })
            {
                _playback.Seek(TimeSpan.FromSeconds(clamped));

                // 播放中 seek 必须保持播放。某些后端在「恰好到结尾」时
                // 会先停下，单靠 Seek 不会重新开始，这里补一次 Play。
                if (_playbackState == AudioPlaybackState.Playing)
                {
                    _playback.Play();
                }

                _playbackResumeTicks = Environment.TickCount64;
            }
            else
            {
                _pendingSeekSeconds = clamped;
            }

            _position = clamped;
            _audioRevision++;
            session = _rhythmSession;
        }

        TryAdvanceSession(session, clamped);
    }

    /// <summary>
    /// 轮询播放后端并推进律动会话。由 <c>AudioProcessor.Update</c> 每帧调用。
    /// </summary>
    /// <param name="position">这一帧的位置（秒）。</param>
    /// <param name="duration">当前音频时长（秒）。</param>
    /// <param name="ended">是否在这一帧自然播放结束。</param>
    /// <returns>当前是否有音频可推进。</returns>
    internal bool PumpPlayback(out double position, out double duration, out bool ended)
    {
        RhythmSession? session;
        IAudioPlayback? playback;
        AudioPlaybackState state;
        double basePosition;
        double currentDuration;
        long resumeTicks;
        int revision;

        lock (_audioGate)
        {
            session = _rhythmSession;
            playback = _playback;
            state = _playbackState;
            basePosition = _position;
            currentDuration = _duration;
            resumeTicks = _playbackResumeTicks;
            revision = _audioRevision;
        }

        if (session is null)
        {
            position = 0;
            duration = 0;
            ended = false;
            return false;
        }

        double currentPosition = basePosition;
        bool isPlaying = false;

        // 停止状态下以 Core 的逻辑位置为准（Stop 后就是 0，自然结束后是时长），
        // 不再向后端查询；这样后端 Stop 失败或结束后归零都不会把界面位置带偏。
        if (playback is { IsOpen: true } && state != AudioPlaybackState.Stopped)
        {
            try
            {
                currentPosition = playback.Position.TotalSeconds;

                // 只有「逻辑上认为正在播放」时才需要问后端是否还在播。
                if (state == AudioPlaybackState.Playing)
                {
                    isPlaying = playback.IsPlaying;
                }
            }
            catch
            {
                isPlaying = false;
            }
        }

        currentPosition = currentDuration > 0
            ? Math.Clamp(currentPosition, 0, currentDuration)
            : Math.Max(0, currentPosition);

        bool wasPlaying = state == AudioPlaybackState.Playing;

        // 不能用「后端此刻不 playing」直接判定结束：刚发出 play / seek / resume 的
        // 头几百毫秒里，MCI 的 status mode 可能还短暂报告 stopped / paused。
        // 稳定期过后仍然 stopped，就认为这一遍播放结束；位置统一记为时长，
        // 避免后端在结束后把位置归零导致 UI 跳回开头。
        bool settled = Environment.TickCount64 - resumeTicks >= 200;

        ended = wasPlaying
            && !isPlaying
            && settled
            && currentDuration > 0;

        // 必须在推进会话之前修正位置：有些后端在自然结束后会把位置归零，
        // 若先把 0 喂给 session.Update，会触发一次多余的向后 seek 事件，
        // 并且让会话停在开头而 Core 报告时长，两者不一致。
        if (ended)
        {
            currentPosition = currentDuration;
        }

        // TryAdvanceSession 同时负责递归保护：事件处理器里再调 Update/Seek 时，
        // 嵌套的那次不会被真正执行。
        if (!TryAdvanceSession(session, currentPosition))
        {
            position = currentPosition;
            duration = currentDuration;
            ended = false;
            return false;
        }

        bool applied;

        lock (_audioGate)
        {
            // 期间可能已经 Close / Open 换了会话，或者事件处理器调用了 Seek/Play/Stop；
            // 这时这一帧的位置快照已经过期，不能再写回状态。
            applied = revision == _audioRevision
                && ReferenceEquals(_rhythmSession, session);

            if (applied)
            {
                _position = currentPosition;

                if (wasPlaying && ended)
                {
                    _playbackState = AudioPlaybackState.Stopped;
                }
            }
        }

        position = currentPosition;
        duration = currentDuration;

        if (!applied)
        {
            ended = false;
            return false;
        }

        return true;
    }

    /// <summary>
    /// 替换播放后端。用于测试或接入 WASAPI / 其它音频引擎。
    /// 旧后端会被停止并 Dispose。
    /// </summary>
    /// <param name="playback">新的播放后端。</param>
    internal void SetPlayback(IAudioPlayback playback)
    {
        ArgumentNullException.ThrowIfNull(playback);

        lock (_audioGate)
        {
            if (ReferenceEquals(_playback, playback))
            {
                return;
            }

            if (_playback is not null)
            {
                try
                {
                    _playback.Stop();
                }
                catch
                {
                }

                try
                {
                    _playback.Dispose();
                }
                catch
                {
                }
            }

            _playback = playback;
            _playbackState = AudioPlaybackState.Stopped;
            _audioRevision++;
        }
    }

    /// <summary>由 <see cref="Shutdown"/> 调用：释放播放后端并清空会话。</summary>
    private void ShutdownPlaybackCore()
    {
        lock (_audioGate)
        {
            if (_playback is not null)
            {
                try
                {
                    _playback.Stop();
                }
                catch
                {
                }

                try
                {
                    _playback.Dispose();
                }
                catch
                {
                }

                _playback = null;
            }

            _rhythmSession = null;
            _motionBundle = null;
            _currentPath = null;
            _duration = 0;
            _position = 0;
            _pendingSeekSeconds = -1;
            _playbackState = AudioPlaybackState.Stopped;
            _audioRevision++;

            RhythmSessionHub.SetSession(null);
        }
    }

    /// <summary>
    /// 串行推进会话，并阻止事件处理器里的嵌套推进。
    /// </summary>
    /// <param name="session">当前会话。</param>
    /// <param name="seconds">目标播放时间。</param>
    /// <returns>true 表示这次真正执行了 Update；false 表示正处于嵌套调用中，已跳过。</returns>
    private bool TryAdvanceSession(RhythmSession session, double seconds)
    {
        lock (_sessionGate)
        {
            // Monitor 对同一线程是可重入的，这里必须自己拦一层：
            // 否则 OnCompleted 里调用 Seek/Play 会重入 RhythmSession.Update。
            if (_isUpdatingSession)
            {
                return false;
            }

            _isUpdatingSession = true;

            try
            {
                session.Update(seconds);
                return true;
            }
            finally
            {
                _isUpdatingSession = false;
            }
        }
    }

    /// <summary>调用方必须持有 <see cref="_audioGate"/>。</summary>
    private void StopAndClosePlaybackLocked()
    {
        if (_playback is null)
        {
            return;
        }

        try
        {
            if (_playback.IsOpen)
            {
                _playback.Stop();
            }
        }
        catch
        {
        }

        try
        {
            _playback.Close();
        }
        catch
        {
        }
    }

    /// <summary>律动分析的默认参数：三带、窗长 512、50% 重叠、Hann。</summary>
    private static SpectrumAnalysisOptions CreateDefaultMotionOptions() => new()
    {
        WindowSizePreset = FftWindowSize.Size512,
        Overlap = OverlapRatio.Half,
        Bands = BandPreset.ThreeBand,
        WindowFunction = WindowType.Hann,
    };
}
