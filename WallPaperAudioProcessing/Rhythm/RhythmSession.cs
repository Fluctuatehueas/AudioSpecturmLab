using WallPaperAudioProcessing.Core.Dsp;
using WallPaperAudioProcessing.Model;
using WallPaperAudioProcessing.Model.Options;
using WallPaperAudioProcessing.Model.Records;
using WallPaperAudioProcessing.Model.Track;

namespace WallPaperAudioProcessing.Rhythm;

/// <summary>
/// 律动事件源：把「特征轨道 → 三轴变换」这段机制包起来，对外只暴露
/// 一个 <see cref="Update"/> 和一组事件。
///
/// <para>
/// 🎯 <b>典型用法</b>（WPF 渲染循环里）：
/// </para>
/// <code>
/// var session = RhythmSession.Create(bundle);
///
/// session.Frame    += (_, e) => ApplyTransform(e.Transform);
/// session.Impulse  += (_, e) => Flash(e.Axis, e.Strength);
/// session.Completed += (_, _) => ShowFinished();
///
/// void OnRendering()
/// {
///     session.Update(playbackSeconds);   // 其它什么都不用管
/// }
/// </code>
///
/// <para>
/// 内部替你做了这些事，都不需要调用方知道：
/// </para>
/// <list type="bullet">
/// <item>按缩放 / 位移 / 旋转三套包络各建一条特征轨（复用同一份频谱，不重做 FFT）</item>
/// <item>每帧把三个映射器的结果合成一个 <see cref="VisualTransform"/></item>
/// <item>判断时间是否跳变（拖动进度条、循环回绕），跳变时不产生虚假瞬态</item>
/// <item>按「变化量 / 轴幅度 / 时间」归一化后判定瞬态，同一轴有冷却</item>
/// <item>判断是否播放到结尾，往回跳转后重新武装</item>
/// </list>
///
/// <para>
/// ⚠ 本类<b>不拥有时钟和播放器</b>：由调用方每帧传入播放时间。
/// 这样它既能配 WPF 的渲染循环，也能配 Unity 的 Update，或者离线逐帧导出。
/// </para>
///
/// <para>
/// ⚠ 非线程安全：<see cref="Update"/> 与事件处理都在同一个线程上串行调用，
/// 不要并发 Update，也不要在事件处理里重入 Update。
/// </para>
/// </summary>
public sealed class RhythmSession : IRhythmEventSource
{
    private readonly IRhythmSampler _sampler;
    private readonly TransformMappingOptions _mapping;
    private readonly RhythmEventOptions _options;

    // 下标是 RhythmAxis，四根轴各自的瞬态冷却时间戳。
    private readonly double[] _lastImpulseTimes = new double[4];

    private VisualTransform _previous = VisualTransform.Identity;
    private VisualTransform _current = VisualTransform.Identity;
    private double _position;
    private bool _hasFrame;
    private bool _completed;

    private RhythmSession(
        IRhythmSampler sampler,
        TransformMappingOptions mapping,
        RhythmEventOptions options)
    {
        ArgumentNullException.ThrowIfNull(sampler);
        ArgumentNullException.ThrowIfNull(mapping);
        ArgumentNullException.ThrowIfNull(options);

        _sampler = sampler;
        _mapping = mapping;
        _options = options;

        ResetImpulseTimes();
    }

    /// <summary>
    /// 为一个分析数据包创建律动会话。
    ///
    /// <para>
    /// 建议传入专门的<b>三带、窗长 512</b> 数据包（专为律动分析），
    /// 帧率高、跟手。传可视化用的 16 带包也能用：不指定映射时会按
    /// <see cref="TransformMappingOptions.ForBandCount"/> 自动选索引，
    /// 不会出现三个轴全被低频支配的情况，但帧率较低、轴间区分度也差一些。
    /// </para>
    ///
    /// <para>
    /// ⚠ 会话内部按缩放 / 位移 / 旋转三套预设包络重新提取特征，会覆盖数据包
    /// 原有的 <see cref="EnvelopeOptions"/>；频谱和归一化参数不变，也不会重新解码或做 FFT。
    /// </para>
    /// </summary>
    /// <param name="bundle">分析数据包。</param>
    /// <param name="mapping">三轴映射；传 null 按频带数自动选一组。</param>
    /// <param name="eventOptions">事件判定参数；传 null 用默认值。</param>
    /// <returns>可反复 <see cref="Update"/> 的会话。</returns>
    /// <exception cref="ArgumentNullException"><paramref name="bundle"/> 为 null。</exception>
    /// <exception cref="ArgumentException">频带少于 3，或映射参数非法。</exception>
    public static RhythmSession Create(
        AudioAnalysisBundle bundle,
        TransformMappingOptions? mapping = null,
        RhythmEventOptions? eventOptions = null)
    {
        ArgumentNullException.ThrowIfNull(bundle);

        int bandCount = bundle.Features.BandCount;

        if (bandCount < 3)
        {
            throw new ArgumentException(
                $"律动会话至少需要 3 个频带，当前只有 {bandCount} 个。" +
                "请使用 ThreeBand / SixBand 之类的预设，或传入至少 4 个边界。",
                nameof(bundle));
        }

        RhythmEventOptions options = eventOptions ?? new RhythmEventOptions();
        ValidateOptions(options);

        // 不指定映射时按频带数分配索引：十六带会让 0/1/2 全落在低频，
        // 三个轴一起抽；按比例挑 0 / 1/3 / 2/3 至少能分开低中高。
        TransformMappingOptions resolvedMapping =
            mapping ?? TransformMappingOptions.ForBandCount(bandCount);

        resolvedMapping.Validate(bandCount);

        // 三条特征轨共用同一份频谱，只重做平滑与归一化（每次几毫秒）。
        FeatureTrack scaleTrack = bundle.WithEnvelope(EnvelopeOptions.ForScale).Features;
        FeatureTrack offsetTrack = bundle.WithEnvelope(EnvelopeOptions.ForOffset).Features;
        FeatureTrack rotationTrack = bundle.WithEnvelope(EnvelopeOptions.ForRotation).Features;

        var scaleOnly = resolvedMapping with
        {
            OffsetX = AxisMapping.Disabled(),
            OffsetY = AxisMapping.Disabled(),
            Rotation = AxisMapping.Disabled(),
        };

        var offsetOnly = resolvedMapping with
        {
            Scale = AxisMapping.Disabled(neutral: 1f),
            Rotation = AxisMapping.Disabled(),
        };

        var rotationOnly = resolvedMapping with
        {
            Scale = AxisMapping.Disabled(neutral: 1f),
            OffsetX = AxisMapping.Disabled(),
            OffsetY = AxisMapping.Disabled(),
        };

        var sampler = new ThreeAxisSampler(
            new TransformMapper(scaleTrack, scaleOnly),
            new TransformMapper(offsetTrack, offsetOnly),
            new TransformMapper(rotationTrack, rotationOnly),
            bundle.Features.Duration);

        return new RhythmSession(sampler, resolvedMapping, options);
    }

    /// <inheritdoc />
    public event EventHandler<RhythmFrameEventArgs>? Frame;

    /// <inheritdoc />
    public event EventHandler<RhythmAxisChangedEventArgs>? AxisChanged;

    /// <inheritdoc />
    public event EventHandler<RhythmImpulseEventArgs>? Impulse;

    /// <inheritdoc />
    public event EventHandler<RhythmSeekEventArgs>? Seeked;

    /// <inheritdoc />
    public event EventHandler? Completed;

    /// <summary>覆盖时长（秒），来自特征轨道。</summary>
    public double Duration => _sampler.Duration;

    /// <summary>上一次 <see cref="Update"/> 传入的时间（已夹到时长范围内）。</summary>
    public double Position => _position;

    /// <summary>播放进度，0~1。</summary>
    public double Progress
    {
        get
        {
            double duration = _sampler.Duration;
            return duration > 0 ? Math.Clamp(_position / duration, 0, 1) : 0;
        }
    }

    /// <summary>最近一帧的三轴变换。</summary>
    public VisualTransform Current => _current;

    /// <summary>是否已经触发过 <see cref="Completed"/>。</summary>
    public bool IsCompleted => _completed;

    /// <summary>本次使用的三轴映射，排查「某个轴为什么不动」时对照它。</summary>
    public TransformMappingOptions Mapping => _mapping;

    /// <summary>本次使用的事件判定参数。</summary>
    public RhythmEventOptions Options => _options;

    /// <summary>
    /// 推进到指定播放时间并触发相应事件。
    ///
    /// <para>
    /// 每帧调用一次即可；返回值就是这一帧的三轴变换，方便不订阅事件的调用方直接用。
    /// </para>
    ///
    /// <para>
    /// 首帧和 seek 帧只发 <see cref="Frame"/>（seek 时另发 <see cref="Seeked"/>），
    /// 不发 <see cref="AxisChanged"/> / <see cref="Impulse"/> ——
    /// 否则一开播或拖动进度条，所有轴都会因为「从 0 突然变成当前值」闪一下。
    /// </para>
    /// </summary>
    /// <param name="seconds">播放时间（秒）。越界会夹到 [0, 时长]。</param>
    /// <returns>这一帧的三轴变换。</returns>
    /// <exception cref="ArgumentOutOfRangeException">时间是 NaN 或无穷。</exception>
    public VisualTransform Update(double seconds)
    {
        if (!double.IsFinite(seconds))
        {
            throw new ArgumentOutOfRangeException(
                nameof(seconds), seconds, "播放时间必须是有限数。");
        }

        double from = _position;
        bool wasFirst = !_hasFrame;

        double duration = _sampler.Duration;
        double clamped = duration > 0
            ? Math.Clamp(seconds, 0, duration)
            : Math.Max(0, seconds);

        // 往回跳 1 ms 以上就算 seek（容忍渲染时钟的一点点抖动，但不放过真正的回拖）；
        // 往前跳要超过阈值才算。正常渲染循环的步长只有十几毫秒。
        bool isSeek = !wasFirst
            && (clamped < from - 1e-3 || clamped - from > _options.SeekThresholdSeconds);

        // seek 帧和首帧的 delta 都记 0：下游不会把一次跳转当成「变化得极快」。
        double delta = wasFirst || isSeek ? 0 : clamped - from;

        VisualTransform current = _sampler.Map(clamped);

        // 先更新可读状态，事件处理里拿到的 Current / Position 才是这一帧的。
        _current = current;
        _position = clamped;

        bool duplicate = _options.SkipDuplicateFrames
            && !wasFirst
            && !isSeek
            && delta <= 1e-9
            && current.Equals(_previous);

        if (!duplicate)
        {
            var frameArgs = new RhythmFrameEventArgs(
                clamped,
                delta,
                duration > 0 ? Math.Clamp(clamped / duration, 0, 1) : 0,
                current,
                wasFirst,
                isSeek);

            Frame?.Invoke(this, frameArgs);

            if (isSeek)
            {
                Seeked?.Invoke(this, new RhythmSeekEventArgs(from, clamped));
                ResetImpulseTimes();
            }
            else if (!wasFirst && delta > 0 && !current.Equals(_previous))
            {
                RaiseAxisChanges(_previous, current);

                if (_options.ImpulseThreshold > 0)
                {
                    RaiseImpulses(_previous, current, delta);
                }
            }
        }

        UpdateCompletion(clamped);

        _previous = current;
        _hasFrame = true;

        return current;
    }

    /// <summary>
    /// 清空会话状态（当前位置、上一帧、完成标记）。循环播放时在回绕处调用。
    /// </summary>
    public void Reset()
    {
        _previous = VisualTransform.Identity;
        _current = VisualTransform.Identity;
        _position = 0;
        _hasFrame = false;
        _completed = false;

        ResetImpulseTimes();
    }

    /// <summary>逐轴比较，超过阈值才发事件。</summary>
    private void RaiseAxisChanges(in VisualTransform previous, in VisualTransform current)
    {
        double epsilon = _options.ChangeEpsilon;

        RaiseAxisChanged(RhythmAxis.Scale, previous.Scale, current.Scale, epsilon, current);
        RaiseAxisChanged(RhythmAxis.OffsetX, previous.OffsetX, current.OffsetX, epsilon, current);
        RaiseAxisChanged(RhythmAxis.OffsetY, previous.OffsetY, current.OffsetY, epsilon, current);
        RaiseAxisChanged(RhythmAxis.Rotation, previous.RotationDegrees, current.RotationDegrees, epsilon, current);
    }

    private void RaiseAxisChanged(
        RhythmAxis axis,
        double before,
        double after,
        double epsilon,
        in VisualTransform transform)
    {
        if (Math.Abs(after - before) <= epsilon)
        {
            return;
        }

        AxisChanged?.Invoke(this, new RhythmAxisChangedEventArgs(axis, before, after, transform));
    }

    /// <summary>
    /// 逐轴判断瞬态。归一化后四个轴共用同一个阈值：
    /// <c>|Δ值| / 幅度 / Δt</c>，单位是「每秒多少个满幅度」。
    /// </summary>
    private void RaiseImpulses(in VisualTransform previous, in VisualTransform current, double delta)
    {
        if (delta <= 1e-9)
        {
            return;
        }

        double threshold = _options.ImpulseThreshold;
        double cooldown = _options.ImpulseCooldownSeconds;
        double now = _position;

        CheckImpulse(RhythmAxis.Scale, _mapping.Scale, previous.Scale, current.Scale, delta, threshold, cooldown, now, current);
        CheckImpulse(RhythmAxis.OffsetX, _mapping.OffsetX, previous.OffsetX, current.OffsetX, delta, threshold, cooldown, now, current);
        CheckImpulse(RhythmAxis.OffsetY, _mapping.OffsetY, previous.OffsetY, current.OffsetY, delta, threshold, cooldown, now, current);
        CheckImpulse(RhythmAxis.Rotation, _mapping.Rotation, previous.RotationDegrees, current.RotationDegrees, delta, threshold, cooldown, now, current);
    }

    private void CheckImpulse(
        RhythmAxis axis,
        AxisMapping mapping,
        double before,
        double after,
        double delta,
        double threshold,
        double cooldown,
        double now,
        in VisualTransform transform)
    {
        if (!mapping.Enabled)
        {
            return;
        }

        double amplitude = Math.Max(mapping.Amplitude, 1e-6);
        double normalizedRate = Math.Abs(after - before) / amplitude / delta;

        if (normalizedRate < threshold)
        {
            return;
        }

        int index = (int)axis;

        if (now - _lastImpulseTimes[index] < cooldown)
        {
            return;
        }

        _lastImpulseTimes[index] = now;

        double strength = Math.Clamp(normalizedRate / (threshold * 2.0), 0, 1);
        Impulse?.Invoke(this, new RhythmImpulseEventArgs(axis, strength, after, now, transform));
    }

    /// <summary>到达结尾发一次 Completed；往回跳转后重新武装。</summary>
    private void UpdateCompletion(double time)
    {
        double duration = _sampler.Duration;

        if (duration <= 0)
        {
            return;
        }

        if (time >= duration - _options.CompletionEpsilonSeconds)
        {
            if (!_completed)
            {
                _completed = true;
                Completed?.Invoke(this, EventArgs.Empty);
            }

            return;
        }

        _completed = false;
    }

    private void ResetImpulseTimes() => Array.Fill(_lastImpulseTimes, double.NegativeInfinity);

    private static void ValidateOptions(RhythmEventOptions options)
    {
        if (!double.IsFinite(options.ChangeEpsilon) || options.ChangeEpsilon < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options), "ChangeEpsilon 必须是非负有限数。");
        }

        if (!double.IsFinite(options.ImpulseThreshold) || options.ImpulseThreshold < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options), "ImpulseThreshold 必须是非负有限数（0 表示关闭瞬态事件）。");
        }

        if (!double.IsFinite(options.ImpulseCooldownSeconds) || options.ImpulseCooldownSeconds < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options), "ImpulseCooldownSeconds 必须是非负有限数。");
        }

        if (!double.IsFinite(options.SeekThresholdSeconds) || options.SeekThresholdSeconds < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options), "SeekThresholdSeconds 必须是非负有限数。");
        }

        if (!double.IsFinite(options.CompletionEpsilonSeconds) || options.CompletionEpsilonSeconds < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options), "CompletionEpsilonSeconds 必须是非负有限数。");
        }
    }
}
