using WallPaperAudioProcessing.Model;
using WallPaperAudioProcessing.Model.Analysis;
using WallPaperAudioProcessing.Model.Error;
using WallPaperAudioProcessing.Model.Options;
using WallPaperAudioProcessing.Playback;
using WallPaperAudioProcessing.Rhythm;

namespace WallPaperAudioProcessing.Engine;

/// <summary>
/// <see cref="AudioProcessor"/> 的「当前音频 + 播放控制」部分。
///
/// <para>
/// 🎯 典型用法（WPF 渲染循环）：
/// </para>
/// <code>
/// using var processor = new AudioProcessor();
///
/// // 1. 打开音频：只构建律动包，并切换 Core 的当前会话。
/// processor.Open(@"D:\music\song.mp3");
///
/// // 2. 律动对象只订阅一次，换歌不需要重建。
/// var cover = new AlbumCover();          // RhythmBehaviour 无参构造自动接代理
/// var binding = processor.RhythmSource.Bind(RhythmAxis.Scale, v =&gt; Glow = v);
///
/// // 3. 可视化数据用另一套参数按需构建（不要和律动包混用）。
/// var bars = processor.CreateBundle(path, new SpectrumAnalysisOptions
/// {
///     WindowSizePreset = FftWindowSize.Size2048,
///     Bands = BandPreset.SixteenBand,
/// });
///
/// // 4. 渲染循环
/// void OnRendering()
/// {
///     processor.Update();   // 轮询播放位置 → 推进律动会话 → 抛事件
/// }
///
/// processor.Play();
/// </code>
///
/// <para>
/// ⚠ <see cref="Update"/> 是必须的：播放位置由后端轮询，律动事件只在 Update 里触发。
/// WPF 用 <c>CompositionTarget.Rendering</c> 或 <c>DispatcherTimer</c>、
/// Unity 用 <c>Update</c>、控制台演示用定时器都可以，频率建议与渲染帧率一致。
/// </para>
///
/// <para>
/// ⚠ 事件都在调用 <see cref="Update"/> / 播放控制方法的线程上同步触发。
/// 如果在 UI 线程调用 Update，就可以直接在事件里改控件属性。
/// </para>
/// </summary>
public sealed partial class AudioProcessor
{
    /// <summary>
    /// 一段音频被打开、当前律动会话完成切换后触发。
    /// 换歌时每个新文件都会触发一次；旧文件不会额外触发
    /// <see cref="AudioClosed"/>，以最新的 <see cref="CurrentMotionBundle"/> 为准。
    /// </summary>
    public event EventHandler<AudioOpenedEventArgs>? AudioOpened;

    /// <summary>当前音频被关闭（<see cref="Close"/>）后触发。</summary>
    public event EventHandler? AudioClosed;

    /// <summary>播放 / 暂停 / 停止 / 自然结束导致的状态迁移。</summary>
    public event EventHandler<PlaybackStateChangedEventArgs>? PlaybackStateChanged;

    /// <summary>
    /// 每次 <see cref="Update"/> 且当前有音频时触发的位置快照。
    /// 即使暂停也会触发（位置不变），方便界面无脑刷新。
    /// </summary>
    public event EventHandler<PlaybackPositionEventArgs>? PositionChanged;

    /// <summary>自然播放到结尾时触发一次；往回 seek 后再次播放到结尾会再次触发。</summary>
    public event EventHandler? PlaybackEnded;

    /// <summary>
    /// 稳定的律动事件源：订阅一次即可跨歌接收事件。
    /// 当前没有打开音频时订阅也是安全的，只是暂时不会收到事件。
    /// </summary>
    public IRhythmEventSource RhythmSource => _core.RhythmSource;

    /// <summary>当前音频的律动分析包；没有打开音频时为 null。</summary>
    public AudioAnalysisBundle? CurrentMotionBundle => _core.CurrentMotionBundle;

    /// <summary>当前音频的静态信息；没有打开音频时为 null。</summary>
    public AudioFileInfo? CurrentInfo => _core.CurrentInfo;

    /// <summary>当前音频的完整路径；没有打开音频时为 null。</summary>
    public string? CurrentFilePath => _core.CurrentPath;

    /// <summary>当前播放位置（秒）。没有音频时为 0。</summary>
    public double PositionSeconds => _core.Position;

    /// <summary>当前音频时长（秒）。没有音频时为 0。</summary>
    public double DurationSeconds => _core.Duration;

    /// <summary>当前播放状态。</summary>
    public AudioPlaybackState PlaybackState => _core.PlaybackState;

    /// <summary>是否正在播放。</summary>
    public bool IsPlaying => PlaybackState == AudioPlaybackState.Playing;

    /// <summary>
    /// 打开一段音频：构建律动包、切换当前会话，并停止旧的播放。
    ///
    /// <para>
    /// 这里<b>只</b>构建律动分析（三带 / 窗长 512）。可视化用的频谱与柱状图
    /// 仍然由调用方按需调用 <see cref="CreateBundle(string, SpectrumAnalysisOptions?, EnvelopeOptions?, NormalizationOptions?)"/>，
    /// 两套参数互不影响。
    /// </para>
    ///
    /// <para>
    /// 播放后端不在这里打开，第一次 <see cref="Play"/> 时才惰性打开；
    /// 因此没有音频设备时也能先完成分析与可视化准备。
    /// </para>
    /// </summary>
    /// <param name="filePath">音频文件路径。</param>
    /// <param name="motionOptions">律动分析参数；传 null 用三带 / 512 / Hann。</param>
    /// <param name="mappingOptions">三轴映射；传 null 按频带数自动选择。</param>
    /// <param name="rhythmEventOptions">事件判定参数；传 null 用默认值。</param>
    /// <returns>律动分析包。</returns>
    /// <exception cref="ObjectDisposedException">门面已经 Dispose。</exception>
    /// <exception cref="AudioLoadException">文件读不了或解不开。</exception>
    /// <exception cref="ArgumentException">参数非法或音频过短。</exception>
    public AudioAnalysisBundle Open(
        string filePath,
        SpectrumAnalysisOptions? motionOptions = null,
        TransformMappingOptions? mappingOptions = null,
        RhythmEventOptions? rhythmEventOptions = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        AudioPlaybackState before = _core.PlaybackState;

        AudioAnalysisBundle bundle = _core.OpenMotionBundle(
            filePath, motionOptions, mappingOptions, rhythmEventOptions);

        RaiseStateChanged(before, _core.PlaybackState);
        AudioOpened?.Invoke(this, new AudioOpenedEventArgs(bundle));
        return bundle;
    }

    /// <summary>
    /// 用已经构建好的律动包切换当前会话，不重复解码或分析。
    ///
    /// <para>
    /// 适合已经为可视化解码过一次、再用同一个 <c>AudioClip</c> 建好三带律动包的场景：
    /// 在后台线程调 <c>CreateBundle(clip, path, 三带/512)</c>，回到 UI 线程调用本方法即可。
    /// 播放路径取自 <c>motionBundle.Info.FilePath</c>。
    /// </para>
    /// </summary>
    /// <param name="motionBundle">已构建好的律动分析包。</param>
    /// <param name="mappingOptions">三轴映射；传 null 按频带数自动选择。</param>
    /// <param name="rhythmEventOptions">事件判定参数；传 null 用默认值。</param>
    /// <returns>传入的律动包。</returns>
    /// <exception cref="ObjectDisposedException">门面已经 Dispose。</exception>
    /// <exception cref="ArgumentNullException"><paramref name="motionBundle"/> 为 null。</exception>
    public AudioAnalysisBundle Open(
        AudioAnalysisBundle motionBundle,
        TransformMappingOptions? mappingOptions = null,
        RhythmEventOptions? rhythmEventOptions = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        AudioPlaybackState before = _core.PlaybackState;

        AudioAnalysisBundle bundle = _core.OpenMotionBundle(
            motionBundle, mappingOptions, rhythmEventOptions);

        RaiseStateChanged(before, _core.PlaybackState);
        AudioOpened?.Invoke(this, new AudioOpenedEventArgs(bundle));
        return bundle;
    }

    /// <summary>
    /// <see cref="Open(string, SpectrumAnalysisOptions?, TransformMappingOptions?, RhythmEventOptions?)"/>
    /// 的异步版本：分析在后台线程完成，事件回到调用时的上下文触发。
    ///
    /// <para>
    /// ⚠ 取消令牌只保证「还没开始就不开始」；一旦分析已经开始，
    /// 会继续做完并把状态切换过去，随后本方法正常返回。
    /// </para>
    /// </summary>
    /// <param name="filePath">音频文件路径。</param>
    /// <param name="motionOptions">律动分析参数；传 null 用默认值。</param>
    /// <param name="mappingOptions">三轴映射；传 null 按频带数自动选择。</param>
    /// <param name="rhythmEventOptions">事件判定参数；传 null 用默认值。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>律动分析包。</returns>
    public async Task<AudioAnalysisBundle> OpenAsync(
        string filePath,
        SpectrumAnalysisOptions? motionOptions = null,
        TransformMappingOptions? mappingOptions = null,
        RhythmEventOptions? rhythmEventOptions = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        AudioPlaybackState before = _core.PlaybackState;

        // 不 ConfigureAwait(false)：事件默认要在调用方的上下文（通常是 UI 线程）触发。
        AudioAnalysisBundle bundle = await Task.Run(
            () => _core.OpenMotionBundle(
                filePath, motionOptions, mappingOptions, rhythmEventOptions),
            cancellationToken);

        // 等待期间门面可能已经被 Dispose；不要在已关闭的引擎上再抛事件。
        ObjectDisposedException.ThrowIf(_disposed, this);

        RaiseStateChanged(before, _core.PlaybackState);
        AudioOpened?.Invoke(this, new AudioOpenedEventArgs(bundle));
        return bundle;
    }

    /// <summary>
    /// 关闭当前音频：停止播放、释放播放设备、清空当前会话。
    /// 律动代理仍在，订阅者不用退订，下次 <c>Open</c> 会自动接上新会话。
    /// </summary>
    /// <exception cref="ObjectDisposedException">门面已经 Dispose。</exception>
    public void Close()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        AudioPlaybackState before = _core.PlaybackState;

        _core.CloseAudio();

        RaiseStateChanged(before, _core.PlaybackState);
        AudioClosed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// 开始或继续播放。第一次调用时才打开播放后端。
    /// </summary>
    /// <exception cref="ObjectDisposedException">门面已经 Dispose。</exception>
    /// <exception cref="InvalidOperationException">当前没有打开音频，或后端拒绝播放。</exception>
    public void Play()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        AudioPlaybackState before = _core.PlaybackState;
        _core.PlayAudio();

        RaiseStateChanged(before, _core.PlaybackState);
        Update();
    }

    /// <summary>暂停并保留位置。</summary>
    /// <exception cref="ObjectDisposedException">门面已经 Dispose。</exception>
    public void Pause()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        AudioPlaybackState before = _core.PlaybackState;
        _core.PauseAudio();

        RaiseStateChanged(before, _core.PlaybackState);
        Update();
    }

    /// <summary>停止并把位置归零。</summary>
    /// <exception cref="ObjectDisposedException">门面已经 Dispose。</exception>
    public void Stop()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        AudioPlaybackState before = _core.PlaybackState;
        _core.StopAudio();

        RaiseStateChanged(before, _core.PlaybackState);
        Update();
    }

    /// <summary>
    /// 跳转到指定位置。播放中、暂停中、甚至还没开始播放都可以调用；
    /// 未打开播放后端时位置会记下来，等第一次 <see cref="Play"/> 生效。
    /// </summary>
    /// <param name="seconds">目标位置（秒），越界会被夹到 [0, 时长]。</param>
    /// <exception cref="ObjectDisposedException">门面已经 Dispose。</exception>
    /// <exception cref="ArgumentOutOfRangeException">位置不是有限数。</exception>
    public void Seek(double seconds)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        _core.SeekAudio(seconds);
        Update();
    }

    /// <summary>
    /// 推进一帧：轮询播放位置、驱动当前律动会话、触发位置与状态事件。
    ///
    /// <para>
    /// 🎯 这是律动系统的心跳。渲染循环每帧调一次；不调用就不会有
    /// <c>Frame / AxisChanged / Impulse</c> 事件，播放本身不受影响。
    /// </para>
    ///
    /// <para>
    /// 在律动事件处理器里调用 <see cref="Seek"/> / <see cref="Play"/> /
    /// <see cref="Stop"/> 是安全的：嵌套的会话推进会跳过，新位置从下一帧生效。
    /// 不要在事件处理器里阻塞等待另一个线程再调用本类，否则可能互相等待。
    /// </para>
    /// </summary>
    /// <exception cref="ObjectDisposedException">门面已经 Dispose。</exception>
    public void Update()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        AudioPlaybackState before = _core.PlaybackState;

        if (!_core.PumpPlayback(out double position, out double duration, out bool ended))
        {
            return;
        }

        AudioPlaybackState after = _core.PlaybackState;

        if (ended)
        {
            PlaybackEnded?.Invoke(this, EventArgs.Empty);
        }

        if (before != after)
        {
            PlaybackStateChanged?.Invoke(
                this,
                new PlaybackStateChangedEventArgs(before, after, position));
        }

        PositionChanged?.Invoke(this, new PlaybackPositionEventArgs(position, duration));
    }

    private void RaiseStateChanged(AudioPlaybackState previous, AudioPlaybackState current)
    {
        if (previous == current)
        {
            return;
        }

        PlaybackStateChanged?.Invoke(
            this,
            new PlaybackStateChangedEventArgs(previous, current, _core.Position));
    }
}
