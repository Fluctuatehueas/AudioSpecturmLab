using System.IO;
using System.Windows.Media;
using WallPaperAudioProcessing.Playback;

namespace AudioWPFDemo.Services;

/// <summary>
/// 用 WPF <see cref="MediaPlayer"/> 实现的演示播放后端。
///
/// <para>
/// 🎯 为什么演示不直接用默认 MCI：这个界面有音量滑块，并且希望尽量沿用
/// Windows 的系统解码器（m4a / wma 等）。MCI 的位置查询够用，但按别名调音量
/// 并不通用；WPF 的 MediaPlayer 在这两点上更合适。
/// </para>
///
/// <para>
/// 这不影响「用户层简洁」：<c>MainViewModel</c> 只负责
/// <c>new AudioProcessor(playback)</c> 注入它，然后照常调用
/// Open / Play / Pause / Stop / Seek / Update；位置、状态和律动推进仍由类库接管。
/// 想用默认 MCI 时，删掉这个类、改回 <c>new AudioProcessor()</c> 即可。
/// </para>
///
/// <para>
/// ⚠ 线程约定：<see cref="MediaPlayer"/> 是 WPF DispatcherObject，
/// 所有方法都必须在创建它的 UI 线程上调用。当前演示的 Open / 播放控制 / 定时器
/// 都在 UI 线程，满足这个前提。
/// </para>
/// </summary>
public sealed class MediaPlayerAudioPlayback : IAudioPlayback
{
    private readonly MediaPlayer _player = new();

    private bool _isOpen;
    private bool _mediaOpened;
    private bool _isPlaying;
    private bool _playRequested;
    private bool _disposed;
    private TimeSpan? _pendingSeek;
    private double _volume = 0.5;

    /// <summary>创建播放器。请确保在 UI 线程构造。</summary>
    public MediaPlayerAudioPlayback()
    {
        _player.MediaOpened += OnMediaOpened;
        _player.MediaEnded += OnMediaEnded;
        _player.MediaFailed += OnMediaFailed;
    }

    /// <summary>
    /// 播放失败（解码器缺失、文件损坏等）。<see cref="IAudioPlayback"/> 本身没有
    /// 错误事件，演示层用它来更新状态栏；Core 只会看到 <see cref="IsPlaying"/> 变为 false。
    /// </summary>
    public event EventHandler<ExceptionEventArgs>? MediaFailed;

    /// <summary>音量，0~1。只影响这一个播放器，不碰系统音量。</summary>
    public double Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(value, 0, 1);
            _player.Volume = _volume;
        }
    }

    /// <inheritdoc />
    public bool IsOpen => _isOpen;

    /// <inheritdoc />
    public bool IsPlaying => _isPlaying;

    /// <inheritdoc />
    public TimeSpan Position
    {
        get
        {
            if (_mediaOpened)
            {
                return _player.Position;
            }

            return _pendingSeek ?? TimeSpan.Zero;
        }
    }

    /// <inheritdoc />
    public void Open(string filePath)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException("找不到要播放的音频文件。", filePath);
        }

        CloseCore();

        _player.Open(new Uri(Path.GetFullPath(filePath)));
        _player.Volume = _volume;

        _isOpen = true;
        _mediaOpened = false;
        _isPlaying = false;
        _playRequested = false;
        _pendingSeek = null;
    }

    /// <inheritdoc />
    public void Play()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ThrowIfNotOpen();

        _playRequested = true;
        _isPlaying = true;

        // MediaPlayer.Open 是异步的；还没打开时先记下意图，MediaOpened 里再真正播放。
        if (_mediaOpened)
        {
            try
            {
                _player.Play();
            }
            catch
            {
                _isPlaying = false;
                _playRequested = false;
                throw;
            }
        }
    }

    /// <inheritdoc />
    public void Pause()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ThrowIfNotOpen();

        _playRequested = false;
        _isPlaying = false;

        if (_mediaOpened)
        {
            _player.Pause();
        }
    }

    /// <inheritdoc />
    public void Stop()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ThrowIfNotOpen();

        _playRequested = false;
        _isPlaying = false;
        _pendingSeek = null;

        if (_mediaOpened)
        {
            _player.Stop();
            _player.Position = TimeSpan.Zero;
        }
    }

    /// <inheritdoc />
    public void Seek(TimeSpan position)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ThrowIfNotOpen();

        TimeSpan target = position < TimeSpan.Zero ? TimeSpan.Zero : position;

        if (_mediaOpened)
        {
            _player.Position = target;
        }
        else
        {
            _pendingSeek = target;
        }
    }

    /// <inheritdoc />
    public void Close()
    {
        if (_disposed)
        {
            return;
        }

        CloseCore();
    }

    /// <summary>释放播放器。重复调用无副作用。</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        _player.MediaOpened -= OnMediaOpened;
        _player.MediaEnded -= OnMediaEnded;
        _player.MediaFailed -= OnMediaFailed;

        CloseCore();
    }

    private void CloseCore()
    {
        // 先清标志再 Close：MediaPlayer 在关闭过程中若同步抛出事件，
        // 事件处理器会看到 !IsOpen 并直接忽略，避免在 Core 持锁时回调播放控制。
        _isOpen = false;
        _mediaOpened = false;
        _isPlaying = false;
        _playRequested = false;
        _pendingSeek = null;

        _player.Close();
    }

    private void OnMediaOpened(object? sender, EventArgs e)
    {
        if (!_isOpen)
        {
            return;
        }

        _mediaOpened = true;

        if (_pendingSeek is { } seek)
        {
            _player.Position = seek;
            _pendingSeek = null;
        }

        if (_playRequested)
        {
            _player.Play();
        }
    }

    private void OnMediaEnded(object? sender, EventArgs e)
    {
        if (!_isOpen)
        {
            return;
        }

        _isPlaying = false;
        _playRequested = false;
    }

    private void OnMediaFailed(object? sender, ExceptionEventArgs e)
    {
        if (!_isOpen)
        {
            return;
        }

        _isPlaying = false;
        _playRequested = false;
        _isOpen = false;

        MediaFailed?.Invoke(this, e);
    }

    private void ThrowIfNotOpen()
    {
        if (!_isOpen)
        {
            throw new InvalidOperationException("播放器尚未打开音频，请先调用 Open。");
        }
    }
}
