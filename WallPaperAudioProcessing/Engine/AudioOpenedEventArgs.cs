using WallPaperAudioProcessing.Model;
using WallPaperAudioProcessing.Model.Analysis;

namespace WallPaperAudioProcessing.Engine;

/// <summary>
/// 一段音频被打开、当前律动会话已完成切换时的事件参数。
/// </summary>
public sealed class AudioOpenedEventArgs : EventArgs
{
    /// <summary>创建参数。</summary>
    /// <param name="bundle">这次为律动构建的分析包。</param>
    /// <exception cref="ArgumentNullException"><paramref name="bundle"/> 为 null。</exception>
    public AudioOpenedEventArgs(AudioAnalysisBundle bundle)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        Bundle = bundle;
    }

    /// <summary>这次为律动构建的分析包（三带 / 512）。</summary>
    public AudioAnalysisBundle Bundle { get; }

    /// <summary>音频静态信息。</summary>
    public AudioFileInfo Info => Bundle.Info;

    /// <summary>音频时长（秒）。</summary>
    public double DurationSeconds => Bundle.Features.Duration;
}
