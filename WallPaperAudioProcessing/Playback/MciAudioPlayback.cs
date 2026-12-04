using System.Globalization;
using System.Text;
using WallPaperAudioProcessing.WinAPI;

namespace WallPaperAudioProcessing.Playback;

/// <summary>
/// 基于 Windows MCI 的默认播放后端：零额外依赖，位置查询精度约几十毫秒。
///
/// <para>
/// 🎯 选它作为默认实现的原因：类库已经为「播放进度对齐」预留了
/// <see cref="WinMm"/> / <see cref="MciCommands"/>，MCI 又能直接告诉我们
/// 毫秒级位置，不需要自己打开音频设备、维护混音线程。
/// 对壁纸/律动这种视觉跟随场景，几十毫秒的精度足够。
/// </para>
///
/// <para>
/// ⚠ 仅支持 Windows；非 Windows 平台在 <see cref="Open"/> 时抛
/// <see cref="PlatformNotSupportedException"/>。需要跨平台或更严格的音画同步时，
/// 请实现 <see cref="IAudioPlayback"/> 并注入 <c>AudioProcessor</c>。
/// </para>
///
/// <para>
/// 格式支持取决于系统的 MCI 设备：WAV 走 <c>waveaudio</c>，MP3 走 <c>mpegvideo</c>；
/// 其它格式交给 MCI 自动选择，打不开时会抛出带 MCI 错误码的
/// <see cref="InvalidOperationException"/>。OGG 等格式请先转成 WAV。
/// </para>
///
/// <para>
/// 线程约定：同一 alias 的 MCI 命令必须串行（WinMm 文档的要求），
/// 本类用实例锁把 open/play/seek/close 与状态查询全部串起来。
/// </para>
/// </summary>
internal sealed class MciAudioPlayback : IAudioPlayback
{
    private readonly Lock _gate = new();

    // MCI 别名只允许短标识；加随机后缀，避免同进程多个实例互相干扰。
    private readonly string _alias = "wp" + Guid.NewGuid().ToString("N")[..12];

    private bool _isOpen;
    private bool _isPaused;
    private bool _isPlayingIntent;
    private long _playStartedTicks;
    private bool _disposed;

    // 位置查询失败时退回上一次成功值，避免一帧查询失败就让律动跳回 0 秒。
    private long _lastPositionMilliseconds;

    /// <inheritdoc />
    public bool IsOpen
    {
        get
        {
            lock (_gate)
            {
                return _isOpen;
            }
        }
    }

    /// <inheritdoc />
    public bool IsPlaying
    {
        get
        {
            lock (_gate)
            {
                return QueryIsPlayingCore();
            }
        }
    }

    /// <inheritdoc />
    public TimeSpan Position
    {
        get
        {
            lock (_gate)
            {
                if (!_isOpen)
                {
                    return TimeSpan.Zero;
                }

                try
                {
                    string text = Query(MciCommands.QueryPositionMilliseconds(_alias));

                    if (long.TryParse(
                        text,
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out long milliseconds))
                    {
                        _lastPositionMilliseconds = milliseconds;
                    }

                    return TimeSpan.FromMilliseconds(_lastPositionMilliseconds);
                }
                catch
                {
                    // 位置查询是每帧调用的「读」操作，失败不该把渲染循环炸掉；
                    // 退回上一次成功值，下一帧再试。
                    return TimeSpan.FromMilliseconds(_lastPositionMilliseconds);
                }
            }
        }
    }

    /// <inheritdoc />
    public void Open(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (!OperatingSystem.IsWindows())
            {
                throw new PlatformNotSupportedException(
                    "默认 MCI 播放器仅支持 Windows；请注入自定义 IAudioPlayback。");
            }

            if (!File.Exists(filePath))
            {
                throw new FileNotFoundException("找不到要播放的音频文件。", filePath);
            }

            CloseCore();

            Send(MciCommands.Open(filePath, _alias, ResolveDeviceType(filePath)));

            _isOpen = true;
            _isPaused = false;
            _isPlayingIntent = false;
            _lastPositionMilliseconds = 0;
        }
    }

    /// <inheritdoc />
    public void Play()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ThrowIfNotOpen();

            Send(_isPaused ? MciCommands.Resume(_alias) : MciCommands.Play(_alias));
            _isPaused = false;
            _isPlayingIntent = true;
            _playStartedTicks = Environment.TickCount64;
        }
    }

    /// <inheritdoc />
    public void Pause()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ThrowIfNotOpen();

            _isPlayingIntent = false;
            Send(MciCommands.Pause(_alias));
            _isPaused = true;
        }
    }

    /// <inheritdoc />
    public void Stop()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ThrowIfNotOpen();

            _isPlayingIntent = false;
            Send(MciCommands.Stop(_alias));
            _isPaused = false;
            _lastPositionMilliseconds = 0;
        }
    }

    /// <inheritdoc />
    public void Seek(TimeSpan position)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ThrowIfNotOpen();

            long milliseconds = Math.Max(0, (long)Math.Round(position.TotalMilliseconds));

            // 播放中直接 play from；暂停/停止时只定位，等 Play 决定继续还是重播。
            // 「意图 + 实际状态」一起看：刚发出 play 时 mode 可能还没切到 playing，
            // 给 300ms 宽限；自然结束后 mode 是 stopped，此时必须用 seek，
            // 不能因为意图还是「播放中」就把音频重新启动。
            bool keepPlaying = _isPlayingIntent
                && (QueryIsPlayingCore()
                    || Environment.TickCount64 - _playStartedTicks < 300);

            if (keepPlaying)
            {
                Send(MciCommands.Play(_alias, milliseconds));
                _isPaused = false;
            }
            else
            {
                Send(MciCommands.Seek(_alias, milliseconds));
                _isPlayingIntent = false;
            }

            _lastPositionMilliseconds = milliseconds;
        }
    }

    /// <inheritdoc />
    public void Close()
    {
        lock (_gate)
        {
            CloseCore();
        }
    }

    /// <summary>释放播放器。重复调用无副作用。</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            CloseCore();
            _disposed = true;
        }
    }

    private void CloseCore()
    {
        if (!_isOpen)
        {
            _isPaused = false;
            _isPlayingIntent = false;
            _playStartedTicks = 0;
            _lastPositionMilliseconds = 0;
            return;
        }

        // 清理路径尽量不抛：调用方可能正在换歌或关窗，不应被设备的偶发错误卡住。
        try
        {
            Send(MciCommands.Stop(_alias));
        }
        catch
        {
        }

        try
        {
            Send(MciCommands.Close(_alias));
        }
        catch
        {
        }

        _isOpen = false;
        _isPaused = false;
        _isPlayingIntent = false;
        _playStartedTicks = 0;
        _lastPositionMilliseconds = 0;
    }

    private bool QueryIsPlayingCore()
    {
        if (!_isOpen)
        {
            return false;
        }

        try
        {
            return string.Equals(
                Query(MciCommands.QueryMode(_alias)),
                "playing",
                StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private void ThrowIfNotOpen()
    {
        if (!_isOpen)
        {
            throw new InvalidOperationException("播放器尚未打开音频，请先调用 Open。");
        }
    }

    private static string? ResolveDeviceType(string filePath) => Path.GetExtension(filePath).ToLowerInvariant() switch
    {
        ".wav" => "waveaudio",
        ".mp3" => "mpegvideo",
        _ => null,
    };

    private static void Send(string command)
    {
        int code = WinMm.SendString(command, null, 0, IntPtr.Zero);
        ThrowIfError(code, command);
    }

    private static string Query(string command)
    {
        var buffer = new StringBuilder(256);
        int code = WinMm.SendString(command, buffer, buffer.Capacity, IntPtr.Zero);
        ThrowIfError(code, command);
        return buffer.ToString().Trim();
    }

    private static void ThrowIfError(int code, string command)
    {
        if (code == 0)
        {
            return;
        }

        var message = new StringBuilder(256);
        WinMm.GetErrorString(code, message, message.Capacity);

        throw new InvalidOperationException(
            $"MCI 命令执行失败（{code}）：{command}。{message.ToString().Trim()}");
    }
}
