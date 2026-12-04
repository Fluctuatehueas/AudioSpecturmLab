using AudioWPFDemo.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows.Threading;
using WallPaperAudioProcessing.Engine;
using WallPaperAudioProcessing.Model;
using WallPaperAudioProcessing.Model.Analysis;
using WallPaperAudioProcessing.Model.Options;
using WallPaperAudioProcessing.Model.Records;
using WallPaperAudioProcessing.Model.Track;
using WallPaperAudioProcessing.Playback;
using WallPaperAudioProcessing.Rhythm;
using WallPaperAudioProcessing.Utils;

namespace AudioWPFDemo.ViewModels;

/// <summary>
/// 演示主视图模型。
///
/// <para>
/// 播放与律动都交给 <see cref="AudioProcessor"/>：本类只负责加载/分析数据、
/// 每帧调用一次 <c>Update()</c>、刷新柱状图。律动通过
/// <c>RhythmSource.Frame</c> 一次性订阅，换歌不需要重新挂事件。
/// </para>
///
/// <para>
/// 演示注入了一个 <see cref="MediaPlayerAudioPlayback"/> 作为播放后端，
/// 用来保留音量控制和系统解码器支持；类库默认的 MCI 后端只需要
/// <c>new AudioProcessor()</c>，用户层不必实现任何播放逻辑。
/// </para>
///
/// <para>
/// ⚠ 类库的 <see cref="AudioProcessor"/> 是进程级单例门面，Dispose 会关停共享引擎，
/// 所以这里只创建一个实例，并且只在 <see cref="Dispose"/>（窗口关闭）时释放。
/// </para>
/// </summary>
public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly MediaPlayerAudioPlayback _playback;
    private readonly AudioProcessor _processor;
    private readonly DispatcherTimer _timer;

    public RhythmViewModel RhythmViewModel { get; }

    private AudioAnalysisBundle? _bundle;
    private string? _currentPath;
    private float[] _frameBuffer = Array.Empty<float>();
    private bool _playbackFailed;

    private BandPreset _bandPreset = BandPreset.SixteenBand;
    private double[]? _customBandEdges;
    private bool _syncingBandCount;
    private FftWindowSize _windowSize = FftWindowSize.Size2048;
    private EnvelopeOptions _envelopeOptions = EnvelopeOptions.ForScale;
    private bool _disposed;
    private long _tickCounter;

    public MainViewModel()
    {
        _playback = new MediaPlayerAudioPlayback();
        _processor = new AudioProcessor(_playback);

        _playback.Volume = Volume;
        _playback.MediaFailed += OnPlaybackMediaFailed;

        _timer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(8),
        };
        _timer.Tick += OnTick;

        // 律动只订阅一次：Core 换歌时只替换代理目标，这里不需要重新订阅。
        _processor.RhythmSource.Frame += OnRhythmFrame;
        _processor.PlaybackStateChanged += OnPlaybackStateChanged;
        _processor.PositionChanged += OnPositionChanged;
        _processor.PlaybackEnded += OnPlaybackEnded;

        RhythmViewModel = new RhythmViewModel();
    }

    #region 状态属性
    [ObservableProperty]
    private int bandCount = 16;

    [ObservableProperty]
    private string _statusText = "就绪 · 选择音频文件或拖入窗口";

    [ObservableProperty]
    private bool _hasAudio;

    [ObservableProperty]
    private bool _isBusy;

    /// <summary>正在把 OGG 转成 WAV。和 <see cref="IsBusy"/> 分开，避免弹出「正在分析」遮罩。</summary>
    [ObservableProperty]
    private bool _isConverting;

    [ObservableProperty]
    private bool _isPlaying;

    [ObservableProperty]
    private string _fileNameText = "未选择文件";

    [ObservableProperty]
    private string _fileMetaText = "支持 WAV / MP3 / AIFF / M4A / WMA 等常见格式";

    [ObservableProperty]
    private string _positionText = "0:00.0";

    [ObservableProperty]
    private string _durationText = "0:00.0";

    [ObservableProperty]
    private double _positionSeconds;

    [ObservableProperty]
    private double _durationSeconds;

    [ObservableProperty]
    private double _volume = 0.8;

    /// <summary>当前帧的柱高（每个元素 0~1）。每帧换成新数组以触发重绘。</summary>
    [ObservableProperty]
    private float[] _chartValues = Array.Empty<float>();

    /// <summary>柱子标签，来自 <see cref="AudioBarData.Labels"/>。</summary>
    [ObservableProperty]
    private string[] _chartLabels = Array.Empty<string>();

    /// <summary>
    /// 整首歌的能量概览：按时间聚合的静态序列（0~1），加载文件时算一次。
    /// 进度条上方的能量条直接绑定它。
    /// </summary>
    [ObservableProperty]
    private float[] _energyValues = Array.Empty<float>();

    /// <summary>播放进度（0~1），驱动能量条的已播 / 未播分色。</summary>
    public double EnergyProgress => DurationSeconds > 0
        ? Math.Clamp(PositionSeconds / DurationSeconds, 0, 1)
        : 0;

    partial void OnPositionSecondsChanged(double value) => OnPropertyChanged(nameof(EnergyProgress));

    partial void OnDurationSecondsChanged(double value) => OnPropertyChanged(nameof(EnergyProgress));

    #endregion

    #region 音频信息卡

    [ObservableProperty]
    private string _sourceFormatText = "—";

    [ObservableProperty]
    private string _sampleRateText = "—";

    [ObservableProperty]
    private string _channelText = "—";

    [ObservableProperty]
    private string _bitsText = "—";

    [ObservableProperty]
    private string _fileSizeText = "—";

    [ObservableProperty]
    private string _peakDbfsText = "—";

    [ObservableProperty]
    private string _rmsDbfsText = "—";

    [ObservableProperty]
    private string _crestFactorText = "—";

    [ObservableProperty]
    private double _peakLinear;

    [ObservableProperty]
    private double _rmsLinear;

    #endregion

    #region 分析参数卡

    [ObservableProperty]
    private string _windowSizeText = "—";

    [ObservableProperty]
    private string _hopSizeText = "—";

    [ObservableProperty]
    private string _fftSizeText = "—";

    [ObservableProperty]
    private string _windowFunctionText = "—";

    [ObservableProperty]
    private string _resolutionText = "—";

    [ObservableProperty]
    private string _frameRateText = "—";

    [ObservableProperty]
    private string _frameCountText = "—";

    [ObservableProperty]
    private string _bandCountText = "—";

    [ObservableProperty]
    private string _analysisSampleRateText = "—";

    [ObservableProperty]
    private string _normalizationText = "—";

    [ObservableProperty]
    private string _attackText = "—";

    [ObservableProperty]
    private string _releaseText = "—";

    #endregion

    #region 实时遥测卡

    [ObservableProperty]
    private string _dominantBandText = "—";

    [ObservableProperty]
    private string _averageEnergyText = "—";

    [ObservableProperty]
    private string _peakValueText = "—";

    [ObservableProperty]
    private string _currentFrameText = "—";

    #endregion

    /// <summary>每个频带一行的实时统计。</summary>
    public ObservableCollection<BandStatRow> BandRows { get; } = new();

    /// <summary>用户是否正在拖动进度条。拖动期间播放位置不覆盖滑块。</summary>
    public bool IsUserSeeking { get; set; }

    public bool CanInteract => !IsBusy && !IsConverting;

    public bool CanPlayback => HasAudio && !IsBusy;

    public bool CanConfigure => HasAudio && !IsBusy;

    public bool IsEmptyState => !HasAudio && !IsBusy;

    /// <summary>转换 OGG 不要求已经加载音频，只要没有别的任务在跑。</summary>
    public bool CanConvert => !IsBusy && !IsConverting;

    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(CanInteract));
        OnPropertyChanged(nameof(CanPlayback));
        OnPropertyChanged(nameof(CanConfigure));
        OnPropertyChanged(nameof(IsEmptyState));
        OnPropertyChanged(nameof(CanConvert));
    }

    partial void OnIsConvertingChanged(bool value)
    {
        // 转换期间锁住文件操作，避免转换完自动载入和用户另选的文件互相打架。
        OnPropertyChanged(nameof(CanInteract));
        OnPropertyChanged(nameof(CanConvert));
    }

    partial void OnHasAudioChanged(bool value)
    {
        OnPropertyChanged(nameof(CanPlayback));
        OnPropertyChanged(nameof(CanConfigure));
        OnPropertyChanged(nameof(IsEmptyState));
    }

    partial void OnVolumeChanged(double value)
    {
        _playback.Volume = Math.Clamp(value, 0, 1);
    }
    partial void OnBandCountChanged(int value)
    {
        // 点预设按钮时会同步 TextBox 的数字，那种改动不该再走自定义边界。
        if (_syncingBandCount)
        {
            return;
        }

        // TextBox 里可能被输入 0 / 负数 / 超大值，夹到可用范围，避免分析器抛异常。
        int count = Math.Clamp(value, 3, 64);

        if (count != value)
        {
            BandCount = count;   // 触发第二次回调，这次通过校验
            return;
        }

        double[] edges = BandPresets.MakeLogarithmicEdges(
            lowHertz: 60, highHertz: 8000, bandCount: count);

        // 记住自定义边界：换窗长、重新加载文件时都继续用它，直到用户点回预设按钮。
        _customBandEdges = edges;
        _ = RebuildBundleAsync();
    }
    #region 命令

    [RelayCommand]
    private async Task OpenFileAsync()
    {
        var dialog = new OpenFileDialog
        {
            Title = "选择音频文件",
            Filter = "音频文件|*.wav;*.mp3;*.aiff;*.aif;*.m4a;*.wma;*.flac|所有文件|*.*",
            CheckFileExists = true,
            Multiselect = false,
        };

        if (dialog.ShowDialog() == true)
        {
            await LoadFileAsync(dialog.FileName);
        }
    }

    /// <summary>
    /// 把 OGG 解码并另存为 WAV。
    ///
    /// <para>
    /// 类库的 NAudio 解码链不保证能读 OGG，所以先用 NVorbis 转成标准 WAV，
    /// 之后就能正常走 <c>Analyze</c> / <c>CreateBundle</c>。
    /// 转换在后台线程，进度写进状态栏；失败时不会留下半个文件；
    /// 成功后会直接载入转换结果，省掉再点一次「选择音频」。
    /// </para>
    /// </summary>
    [RelayCommand]
    private async Task ConvertOggToWavAsync()
    {
        if (IsBusy || IsConverting)
        {
            return;
        }

        var open = new OpenFileDialog
        {
            Title = "选择要转换的 OGG 文件",
            Filter = "Ogg 音频|*.ogg;*.oga|所有文件|*.*",
            CheckFileExists = true,
            Multiselect = false,
        };

        if (open.ShowDialog() != true)
        {
            return;
        }

        var save = new SaveFileDialog
        {
            Title = "另存为 WAV",
            Filter = "WAV 音频|*.wav",
            DefaultExt = ".wav",
            AddExtension = true,
            OverwritePrompt = true,
            FileName = Path.GetFileNameWithoutExtension(open.FileName) + ".wav",
        };

        if (save.ShowDialog() != true)
        {
            return;
        }

        IsConverting = true;
        StatusText = "正在转换 OGG → WAV…";

        try
        {
            string inputPath = open.FileName;
            string outputPath = save.FileName;

            // Progress<T> 在创建时捕获 UI 上下文，回调自然回到界面线程。
            var progress = new Progress<double>(fraction =>
                StatusText = $"正在转换 OGG → WAV… {fraction * 100:0}%");

            await Task.Run(() => OggToWavConverter.Convert(inputPath, outputPath, progress));

            // 转完直接载入，省掉再点一次「选择音频」。
            StatusText = $"已转换为 WAV · {Path.GetFileName(outputPath)}";
            await LoadFileAsync(outputPath);
        }
        catch (Exception ex)
        {
            StatusText = "转换失败：" + ex.Message;
        }
        finally
        {
            IsConverting = false;
        }
    }

    /// <summary>
    /// 更换律动盘上的图像。图片按显示尺寸解码（宽 256），不会把原图整张留在内存里。
    /// </summary>
    [RelayCommand]
    private void ChangeRhythmImage()
    {
        var dialog = new OpenFileDialog
        {
            Title = "更换律动盘图像",
            Filter = "图片|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff|所有文件|*.*",
            CheckFileExists = true,
            Multiselect = false,
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            RhythmViewModel.SetImageFromFile(dialog.FileName);
            StatusText = $"律动盘图像已更换 · {Path.GetFileName(dialog.FileName)}";
        }
        catch (Exception ex)
        {
            StatusText = "更换图像失败：" + ex.Message;
        }
    }

    [RelayCommand]
    private void ClearAudio()
    {
        if (IsBusy)
        {
            return;
        }

        StopPlaybackInternal();
        _processor.Close();

        _bundle = null;
        _currentPath = null;
        _playbackFailed = false;
        _tickCounter = 0;
        _frameBuffer = Array.Empty<float>();

        HasAudio = false;
        ChartValues = Array.Empty<float>();
        ChartLabels = Array.Empty<string>();
        EnergyValues = Array.Empty<float>();
        BandRows.Clear();
        RhythmViewModel.OnRhythm(VisualTransform.Identity);

        PositionSeconds = 0;
        PositionText = FormatTime(0);
        DurationSeconds = 0;
        DurationText = FormatTime(0);

        FileNameText = "未选择文件";
        FileMetaText = "支持 WAV / MP3 / AIFF / M4A / WMA 等常见格式";
        SourceFormatText = "—";
        SampleRateText = "—";
        ChannelText = "—";
        BitsText = "—";
        FileSizeText = "—";
        PeakDbfsText = "—";
        RmsDbfsText = "—";
        CrestFactorText = "—";
        PeakLinear = 0;
        RmsLinear = 0;

        WindowSizeText = "—";
        HopSizeText = "—";
        FftSizeText = "—";
        WindowFunctionText = "—";
        ResolutionText = "—";
        FrameRateText = "—";
        FrameCountText = "—";
        BandCountText = "—";
        AnalysisSampleRateText = "—";
        NormalizationText = "—";
        AttackText = "—";
        ReleaseText = "—";

        DominantBandText = "—";
        AverageEnergyText = "—";
        PeakValueText = "—";
        CurrentFrameText = "—";

        StatusText = "就绪 · 选择音频文件或拖入窗口";
    }

    [RelayCommand]
    private void TogglePlayback()
    {
        if (!HasAudio || IsBusy)
        {
            return;
        }

        if (IsPlaying)
        {
            PausePlayback();
        }
        else
        {
            StartPlayback();
        }
    }

    [RelayCommand]
    private void StopPlayback()
    {
        if (_bundle is null)
        {
            return;
        }

        StopPlaybackInternal();
        PositionSeconds = 0;
        PositionText = FormatTime(0);
        RefreshFrame(0, force: true);
        StatusText = "已停止";
    }

    #endregion

    #region 加载与分析

    /// <summary>
    /// 分析并加载一个音频文件。分析在后台线程完成，UI 不冻结。
    /// 如果加载失败，之前已加载的文件仍然可用。
    /// </summary>
    public async Task LoadFileAsync(string path)
    {
        if (IsBusy)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            StatusText = "找不到该文件";
            return;
        }

        IsBusy = true;
        StatusText = "正在分析音频…";

        try
        {
            string fullPath = Path.GetFullPath(path);
            SpectrumAnalysisOptions spectrumOptions = BuildSpectrumOptions();
            EnvelopeOptions envelopeOptions = _envelopeOptions;
            SpectrumAnalysisOptions motionOptions = CreateMotionOptions();

            var result = await Task.Run(() =>
            {
                AudioAnalysis analysis = _processor.Analyze(fullPath);

                // 可视化和律动共用同一份解码样本，只做两套参数不同的 FFT。
                AudioAnalysisBundle visual = _processor.CreateBundle(
                    analysis.Clip,
                    fullPath,
                    spectrumOptions,
                    envelopeOptions);

                AudioAnalysisBundle motion = _processor.CreateBundle(
                    analysis.Clip,
                    fullPath,
                    motionOptions,
                    EnvelopeOptions.ForScale);

                return (visual, motion);
            });

            // 会话切换很轻（只建三个映射器），回到 UI 线程做即可。
            // 成功后 Core 才停旧播放、换代理目标；失败会保留旧会话。
            _processor.Open(result.motion);

            _bundle = result.visual;
            _currentPath = fullPath;
            _playbackFailed = false;
            _tickCounter = 0;

            _timer.Stop();
            IsPlaying = false;
            ApplyAnalysis(resetPosition: true);

            // 让新会话在 0 秒处先产出一帧，律动盘不会停留在上一首歌的姿势。
            _processor.Update();

            HasAudio = true;
            StatusText = "已加载 · 点击播放开始律动";
        }
        catch (Exception ex)
        {
            StatusText = "加载失败：" + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>切换频带预设后重新分析（复用已解码的样本，不重读文件）。</summary>
    public void SetBandPreset(int bandCount)
    {
        if (IsBusy || !HasAudio)
        {
            return;
        }

    

        BandPreset preset = bandCount switch
        {
            3 => BandPreset.ThreeBand,
            6 => BandPreset.SixBand,
            8 => BandPreset.EightBand,
            16 => BandPreset.SixteenBand,
            _ => BandPreset.SixteenBand
        };

        // 点预设就放弃自定义边界，否则「自定义 20 带」之后点 16 带会没反应。
        _customBandEdges = null;
        _bandPreset = preset;

        // 让输入框跟着预设走，但不触发「自定义边界」那条路径。
        _syncingBandCount = true;
        BandCount = bandCount;
        _syncingBandCount = false;

        _ = RebuildBundleAsync();
    }

    /// <summary>切换窗长后重新分析（复用已解码的样本）。</summary>
    public void SetWindowSize(int windowSize)
    {
        if (IsBusy || !HasAudio)
        {
            return;
        }

        FftWindowSize preset = windowSize switch
        {
            1024 => FftWindowSize.Size1024,
            4096 => FftWindowSize.Size4096,
            _ => FftWindowSize.Size2048,
        };

        if (preset == _windowSize)
        {
            return;
        }

        _windowSize = preset;
        _ = RebuildBundleAsync();
    }

    /// <summary>
    /// 切换包络预设。只重跑平滑与归一化（几毫秒），不重算 FFT。
    /// </summary>
    public void SetEnvelopePreset(int index)
    {
        if (IsBusy)
        {
            return;
        }

        EnvelopeOptions options = index switch
        {
            1 => EnvelopeOptions.ForOffset,
            2 => EnvelopeOptions.ForRotation,
            _ => EnvelopeOptions.ForScale,
        };

        _envelopeOptions = options;

        if (_bundle is null)
        {
            return;
        }

        try
        {
            _bundle = _bundle.WithEnvelope(options);
            ApplyAnalysis(resetPosition: false);
            StatusText = $"包络已切换 · attack {options.AttackTimeConstantMs:0} ms / release {options.ReleaseTimeConstantMs:0} ms";
        }
        catch (Exception ex)
        {
            StatusText = "切换包络失败：" + ex.Message;
        }
    }

    private async Task RebuildBundleAsync(SpectrumAnalysisOptions?  specOP = null)
    {
        if (_bundle is null || _currentPath is null)
        {
            return;
        }

        bool wasPlaying = IsPlaying;

        if (wasPlaying)
        {
            PausePlayback();
        }

        IsBusy = true;
        StatusText = "正在按新参数重新分析…";

        try
        {
            AudioClip clip = _bundle.Clip;
            string path = _currentPath;
            // 在 UI 线程上把参数定下来，避免后台线程读到半更新的字段。
            SpectrumAnalysisOptions spectrumOptions = specOP ?? BuildSpectrumOptions();
            EnvelopeOptions envelopeOptions = _envelopeOptions;

            _bundle = await Task.Run(() => _processor.CreateBundle(
                clip,
                path,
                spectrumOptions,
                envelopeOptions));

            ApplyAnalysis(resetPosition: false);
            StatusText = "参数已更新";
        }
        catch (Exception ex)
        {
            StatusText = "重新分析失败：" + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }

        if (wasPlaying)
        {
            StartPlayback();
        }
    }

    private SpectrumAnalysisOptions BuildSpectrumOptions()
    {
        var options = new SpectrumAnalysisOptions
        {
            WindowSizePreset = _windowSize,
            Overlap = OverlapRatio.Half,
            WindowFunction = WindowType.Hann,
        };

        // 自定义边界优先；没有自定义时才用预设。
        double[]? customEdges = _customBandEdges;

        return customEdges is null
            ? options with { Bands = _bandPreset }
            : options with { BandEdgesHertz = customEdges };
    }

    /// <summary>
    /// 律动分析专用参数：3 带、窗长 512，帧率约 47 Hz。
    ///
    /// <para>
    /// 不要和画柱的 16 带 / 2048 混用：律动包只负责驱动三轴，
    /// 三套包络由 <see cref="RhythmSession.Create"/> 在内部重建。
    /// </para>
    /// </summary>
    private static SpectrumAnalysisOptions CreateMotionOptions() => new()
    {
        WindowSizePreset = FftWindowSize.Size512,
        Overlap = OverlapRatio.Half,
        Bands = BandPreset.ThreeBand,
        WindowFunction = WindowType.Hann,
    };

    /// <summary>
    /// 把整首歌按时间聚合成固定数量的能量柱，作为进度条上方的静态概览。
    ///
    /// <para>
    /// 每根柱 = 该时间片内所有频带归一化值的平均，再归一化到最高柱，
    /// 这样安静的歌和响的歌都能填满高度。它不参与渲染循环，加载时算一次。
    /// </para>
    /// </summary>
    private static float[] BuildEnergyHistogram(AudioBarData bars, int targetBins = 240)
    {
        if (bars.FrameCount == 0)
        {
            return Array.Empty<float>();
        }

        int bins = Math.Clamp(targetBins, 32, Math.Max(32, bars.FrameCount));
        var sums = new double[bins];
        var counts = new int[bins];
        double duration = bars.Duration;

        for (int frameIndex = 0; frameIndex < bars.FrameCount; frameIndex++)
        {
            double time = bars.GetFrameTime(frameIndex);
            int bin = duration > 0 ? (int)(time / duration * bins) : 0;
            bin = Math.Clamp(bin, 0, bins - 1);

            ReadOnlySpan<float> frame = bars.GetFrame(frameIndex);
            double sum = 0;

            for (int band = 0; band < frame.Length; band++)
            {
                sum += frame[band];
            }

            sums[bin] += frame.Length > 0 ? sum / frame.Length : 0;
            counts[bin]++;
        }

        var values = new float[bins];
        float peak = 0;

        for (int i = 0; i < bins; i++)
        {
            values[i] = counts[i] > 0 ? (float)(sums[i] / counts[i]) : 0f;
            peak = Math.Max(peak, values[i]);
        }

        if (peak > 1e-4f)
        {
            for (int i = 0; i < bins; i++)
            {
                // 开方提一下暗部，安静段落也看得见；只改观感，不改变先后顺序。
                values[i] = MathF.Sqrt(values[i] / peak);
            }
        }

        return values;
    }

    private void ApplyAnalysis(bool resetPosition)
    {
        if (_bundle is null)
        {
            return;
        }

        AudioFileInfo info = _bundle.Info;
        SpectrumTrack spectrum = _bundle.Spectrum;
        AudioBarData bars = _bundle.Bars;

        FileNameText = info.FileName;
        FileMetaText = $"{info.SampleRate:N0} Hz · {info.ChannelLayout} · {FormatBytes(info.FileSizeBytes)}";
        DurationText = FormatTime(info.Duration.TotalSeconds);
        DurationSeconds = Math.Max(0, info.Duration.TotalSeconds);

        SourceFormatText = FormatSourceFormat(info.SourceFormat);
        SampleRateText = $"{info.SampleRate:N0} Hz";
        ChannelText = info.ChannelLayout;
        BitsText = $"{info.DecodedBitsPerSample} 位浮点";
        FileSizeText = FormatBytes(info.FileSizeBytes);

        PeakDbfsText = FormatDbfs(info.PeakDbfs);
        RmsDbfsText = FormatDbfs(info.RmsDbfs);
        CrestFactorText = FormatCrestFactor(info.CrestFactorDb);
        PeakLinear = Math.Clamp(info.Peak, 0f, 1f);
        RmsLinear = Math.Clamp(info.Rms, 0f, 1f);

        WindowSizeText = $"{spectrum.WindowSize:N0} 样本";
        HopSizeText = $"{spectrum.HopSize:N0} 样本";
        FftSizeText = $"{spectrum.FftSize:N0} 点";
        WindowFunctionText = spectrum.WindowFunction.ToString();
        ResolutionText = $"{spectrum.FrequencyResolution:0.#} Hz";
        FrameRateText = $"{bars.FrameRate:0.#} Hz";
        FrameCountText = $"{bars.FrameCount:N0} 帧";
        BandCountText = $"{bars.BandCount} 带";
        AnalysisSampleRateText = $"{spectrum.SampleRate:N0} Hz";
        NormalizationText = FormatNormalization(_bundle.NormalizationOptions);
        AttackText = $"{_bundle.EnvelopeOptions.AttackTimeConstantMs:0} ms";
        ReleaseText = $"{_bundle.EnvelopeOptions.ReleaseTimeConstantMs:0} ms";

        BandRows.Clear();
        foreach (BarSummary summary in bars.Summaries)
        {
            BandRows.Add(new BandStatRow(summary));
        }

        ChartLabels = bars.Labels.ToArray();
        _frameBuffer = new float[bars.BandCount];
        EnergyValues = BuildEnergyHistogram(bars);

        double target = resetPosition
            ? 0
            : Math.Clamp(_processor.PositionSeconds, 0, DurationSeconds);

        PositionSeconds = target;
        PositionText = FormatTime(target);
        RefreshFrame(target, force: true);
    }

    #endregion

    #region 播放控制

    private void StartPlayback()
    {
        if (_bundle is null)
        {
            return;
        }

        _playbackFailed = false;

        try
        {
            _processor.Play();
            IsPlaying = true;
            _timer.Start();
            StatusText = "播放中 · 频谱随音频实时刷新";
        }
        catch (Exception ex)
        {
            IsPlaying = false;
            _timer.Stop();
            StatusText = "播放失败：" + ex.Message;
        }
    }

    private void PausePlayback()
    {
        if (!IsPlaying)
        {
            return;
        }

        try
        {
            _processor.Pause();
        }
        catch (Exception)
        {
            // 状态已经由类库接管；暂停失败不阻塞界面。
        }

        IsPlaying = false;
        _timer.Stop();
        RefreshFrame(_processor.PositionSeconds, force: true);
        StatusText = "已暂停";
    }

    private void StopPlaybackInternal()
    {
        _timer.Stop();
        IsPlaying = false;

        try
        {
            _processor.Stop();
        }
        catch (Exception)
        {
            // 忽略：播放后端可能尚未打开。
        }
    }

    /// <summary>
    /// 跳到指定播放位置。进度条拖动结束后由窗口代码调用；
    /// 播放中和暂停状态都适用。
    /// </summary>
    public void SeekTo(double seconds)
    {
        if (_bundle is null)
        {
            return;
        }

        double clamped = Math.Clamp(seconds, 0, DurationSeconds);

        try
        {
            _processor.Seek(clamped);
        }
        catch (Exception ex)
        {
            StatusText = "定位失败：" + ex.Message;
            return;
        }

        PositionSeconds = clamped;
        PositionText = FormatTime(clamped);
        RefreshFrame(clamped, force: true);
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (_bundle is null)
        {
            return;
        }

        try
        {
            _processor.Update();
        }
        catch (Exception ex)
        {
            _timer.Stop();
            IsPlaying = false;
            StatusText = "播放更新失败：" + ex.Message;
            return;
        }

        if (IsUserSeeking || _playbackFailed)
        {
            return;
        }

        double position = _processor.PositionSeconds;
        PositionSeconds = position;
        PositionText = FormatTime(position);
        RefreshFrame(position);
    }

    private void OnRhythmFrame(object? sender, RhythmFrameEventArgs e)
    {
        RhythmViewModel.OnRhythm(e.Transform);
    }

    private void OnPlaybackStateChanged(object? sender, PlaybackStateChangedEventArgs e)
    {
        IsPlaying = e.State == AudioPlaybackState.Playing;

        if (!IsPlaying)
        {
            _timer.Stop();
        }
    }

    private void OnPositionChanged(object? sender, PlaybackPositionEventArgs e)
    {
        if (IsUserSeeking || _playbackFailed)
        {
            return;
        }

        PositionSeconds = e.PositionSeconds;
        PositionText = FormatTime(e.PositionSeconds);
    }

    private void OnPlaybackEnded(object? sender, EventArgs e)
    {
        _timer.Stop();
        IsPlaying = false;

        if (_playbackFailed)
        {
            StatusText = "音频播放失败 · 可视化仍可用";
            return;
        }

        PositionSeconds = DurationSeconds;
        PositionText = FormatTime(DurationSeconds);
        RefreshFrame(DurationSeconds, force: true);
        StatusText = "播放结束 · 可重新播放或选择新文件";
    }

    private void OnPlaybackMediaFailed(object? sender, ExceptionEventArgs e)
    {
        _playbackFailed = true;
        _timer.Stop();
        IsPlaying = false;

        try
        {
            _processor.Stop();
        }
        catch (Exception)
        {
            // 后端已经失败，停止失败不必再抛给界面。
        }

        PositionSeconds = 0;
        PositionText = FormatTime(0);
        RefreshFrame(0, force: true);
        StatusText = "音频播放失败：" + e.ErrorException.Message + " · 可视化仍可用";
    }

    #endregion

    #region 每帧刷新

    private void RefreshFrame(double seconds, bool force = false)
    {
        if (_bundle is null)
        {
            return;
        }

        AudioBarData bars = _bundle.Bars;

        if (_frameBuffer.Length != bars.BandCount)
        {
            _frameBuffer = new float[bars.BandCount];
        }

        bars.GetInterpolatedFrame(seconds, _frameBuffer);

        // 控件是 FrameworkElement，换新数组触发 AffectsRender；16 个 float 的分配可忽略。
        ChartValues = (float[])_frameBuffer.Clone();

        if ((force || _tickCounter % 3 == 0) && BandRows.Count == bars.BandCount)
        {
            for (int i = 0; i < BandRows.Count; i++)
            {
                double value = Math.Clamp(_frameBuffer[i], 0f, 1f);
                BandRows[i].LivePercent = value * 100.0;
                BandRows[i].LiveText = $"{value * 100:0}%";
            }
        }

        if (force || _tickCounter % 4 == 0)
        {
            UpdateTelemetry(bars, seconds);
        }

        _tickCounter++;
    }

    private void UpdateTelemetry(AudioBarData bars, double seconds)
    {
        int count = _frameBuffer.Length;

        if (count == 0)
        {
            return;
        }

        double sum = 0;
        float peak = 0f;
        int peakIndex = 0;

        for (int i = 0; i < count; i++)
        {
            float value = Math.Clamp(_frameBuffer[i], 0f, 1f);
            sum += value;

            if (value > peak)
            {
                peak = value;
                peakIndex = i;
            }
        }

        AverageEnergyText = $"{sum / count * 100:0}%";
        PeakValueText = $"{peak * 100:0}%";

        if (bars.Labels.Count > 0)
        {
            DominantBandText = bars.Labels[Math.Clamp(peakIndex, 0, bars.Labels.Count - 1)];
        }

        CurrentFrameText = $"#{bars.GetFrameIndexAt(seconds):N0}";
    }

    #endregion

    #region 格式化

    private static string FormatTime(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0)
        {
            seconds = 0;
        }

        TimeSpan span = TimeSpan.FromSeconds(seconds);

        return span.TotalHours >= 1
            ? $"{(int)span.TotalHours}:{span.Minutes:00}:{span.Seconds:00}"
            : $"{span.Minutes}:{span.Seconds:00}.{span.Milliseconds / 100}";
    }

    private static string FormatDbfs(double dbfs)
        => double.IsFinite(dbfs) ? $"{dbfs:0.0} dBFS" : "−∞ dBFS";

    private static string FormatCrestFactor(double crestFactorDb)
        => double.IsFinite(crestFactorDb) ? $"{crestFactorDb:0.0} dB" : "—";

    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB"];
        double value = bytes;
        int unit = 0;

        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit == 0 ? $"{bytes} B" : $"{value:0.0} {units[unit]}";
    }

    private static string FormatSourceFormat(SourceFormatInfo format)
    {
        var parts = new List<string>(3);

        if (!string.IsNullOrWhiteSpace(format.Container))
        {
            parts.Add(format.Container);
        }

        if (!string.IsNullOrWhiteSpace(format.Encoding))
        {
            parts.Add(format.Encoding);
        }

        if (format.BitrateKbps is int kbps && kbps > 0)
        {
            parts.Add($"{kbps} kbps");
        }

        return parts.Count > 0 ? string.Join(" · ", parts) : "—";
    }

    private static string FormatNormalization(NormalizationOptions options)
        => options.Enabled ? $"P{options.Percentile:0}" : "关闭";

    #endregion

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        _timer.Stop();
        _timer.Tick -= OnTick;

        _playback.MediaFailed -= OnPlaybackMediaFailed;

        _processor.RhythmSource.Frame -= OnRhythmFrame;
        _processor.PlaybackStateChanged -= OnPlaybackStateChanged;
        _processor.PositionChanged -= OnPositionChanged;
        _processor.PlaybackEnded -= OnPlaybackEnded;

        // 共享引擎的关闭与释放交给宿主生命周期；Core 会一并释放注入的播放后端。
        _processor.Dispose();
    }
}
