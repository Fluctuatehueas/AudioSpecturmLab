using CommunityToolkit.Mvvm.ComponentModel;
using WallPaperAudioProcessing.Model.Records;

namespace AudioWPFDemo.ViewModels;

/// <summary>
/// 「频带统计」卡片里的一行。静态统计来自 <see cref="BarSummary"/>，
/// 实时电平由 <see cref="MainViewModel"/> 在渲染循环里定时写入。
/// </summary>
public sealed partial class BandStatRow : ObservableObject
{
    public BandStatRow(BarSummary summary)
    {
        Label = summary.Label;
        BinText = $"bin {summary.StartBin}–{summary.EndBin} · {summary.BinCount} 个";
        StatsText = $"max {summary.Max:0.000} · mean {summary.Mean:0.000} · p95 {summary.P95:0.000}";
        StatsShort = $"max {summary.Max:0.00} · p95 {summary.P95:0.00}";
        IsUnstable = summary.IsUnstable;
        ToolTip = summary.Description +
            (summary.IsUnstable ? "\n⚠ 该频带覆盖的 bin 太少，数值会明显抖动（FFT 分辨率限制，不是 bug）。" : string.Empty);
    }

    /// <summary>频带名称，例如 "60-81 Hz"。</summary>
    public string Label { get; }

    /// <summary>bin 覆盖范围描述。</summary>
    public string BinText { get; }

    /// <summary>完整统计描述（作为工具提示）。</summary>
    public string StatsText { get; }

    /// <summary>紧凑统计，用于行内展示。</summary>
    public string StatsShort { get; }

    /// <summary>该频带 bin 数不足，视觉上会抖。</summary>
    public bool IsUnstable { get; }

    /// <summary>悬停提示。</summary>
    public string ToolTip { get; }

    /// <summary>实时电平百分比（0~100）。</summary>
    [ObservableProperty]
    private double livePercent;

    /// <summary>实时电平文本。</summary>
    [ObservableProperty]
    private string liveText = "0%";
}
