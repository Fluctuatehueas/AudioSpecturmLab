using System;
using System.Windows;
using System.Windows.Media;

namespace AudioWPFDemo.Controls;

/// <summary>
/// 时间轴能量条：把整首歌的能量概览画成一排柱子，并按播放进度分色。
///
/// <para>
/// 数据是静态的（加载文件时算一次），所以这个控件只做绘制，不参与分析。
/// 播放时只需要改 <see cref="Progress"/>，已播部分会立刻换成强调色。
/// </para>
///
/// <para>
/// 每根柱的高度来自 <see cref="Values"/>（0~1），超出范围会被夹取；
/// 宽度按柱数均分，柱数和数据长度一致。
/// </para>
/// </summary>
public sealed class EnergyHistogram : FrameworkElement
{
    private static readonly Brush DefaultPlayedBrush = Freeze(
        new LinearGradientBrush(
            Color.FromRgb(0x2F, 0x6B, 0xFF),
            Color.FromRgb(0x7F, 0xAE, 0xFF),
            90));

    private static readonly Brush DefaultUnplayedBrush =
        Freeze(new SolidColorBrush(Color.FromRgb(0xD9, 0xE4, 0xF5)));

    private static readonly Brush DefaultPlayheadBrush =
        Freeze(new SolidColorBrush(Color.FromRgb(0x1E, 0x4C, 0xBF)));

    /// <summary>能量序列（0~1），长度就是柱子数量。</summary>
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values),
        typeof(float[]),
        typeof(EnergyHistogram),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>播放进度（0~1），已播的柱子用 <see cref="PlayedBrush"/> 绘制。</summary>
    public static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(
        nameof(Progress),
        typeof(double),
        typeof(EnergyHistogram),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>已播部分的画刷。</summary>
    public static readonly DependencyProperty PlayedBrushProperty = DependencyProperty.Register(
        nameof(PlayedBrush),
        typeof(Brush),
        typeof(EnergyHistogram),
        new FrameworkPropertyMetadata(DefaultPlayedBrush, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>未播部分的画刷。</summary>
    public static readonly DependencyProperty UnplayedBrushProperty = DependencyProperty.Register(
        nameof(UnplayedBrush),
        typeof(Brush),
        typeof(EnergyHistogram),
        new FrameworkPropertyMetadata(DefaultUnplayedBrush, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>播放头的画刷。</summary>
    public static readonly DependencyProperty PlayheadBrushProperty = DependencyProperty.Register(
        nameof(PlayheadBrush),
        typeof(Brush),
        typeof(EnergyHistogram),
        new FrameworkPropertyMetadata(DefaultPlayheadBrush, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>柱间空隙占单个槽位的比例（0~0.8）。</summary>
    public static readonly DependencyProperty BarGapRatioProperty = DependencyProperty.Register(
        nameof(BarGapRatio),
        typeof(double),
        typeof(EnergyHistogram),
        new FrameworkPropertyMetadata(0.28, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>柱体圆角半径（像素）。</summary>
    public static readonly DependencyProperty BarCornerRadiusProperty = DependencyProperty.Register(
        nameof(BarCornerRadius),
        typeof(double),
        typeof(EnergyHistogram),
        new FrameworkPropertyMetadata(1.5, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>是否在进度位置画一条播放头。</summary>
    public static readonly DependencyProperty ShowPlayheadProperty = DependencyProperty.Register(
        nameof(ShowPlayhead),
        typeof(bool),
        typeof(EnergyHistogram),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    public float[]? Values
    {
        get => (float[]?)GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    public double Progress
    {
        get => (double)GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    public Brush? PlayedBrush
    {
        get => (Brush?)GetValue(PlayedBrushProperty);
        set => SetValue(PlayedBrushProperty, value);
    }

    public Brush? UnplayedBrush
    {
        get => (Brush?)GetValue(UnplayedBrushProperty);
        set => SetValue(UnplayedBrushProperty, value);
    }

    public Brush? PlayheadBrush
    {
        get => (Brush?)GetValue(PlayheadBrushProperty);
        set => SetValue(PlayheadBrushProperty, value);
    }

    public double BarGapRatio
    {
        get => (double)GetValue(BarGapRatioProperty);
        set => SetValue(BarGapRatioProperty, value);
    }

    public double BarCornerRadius
    {
        get => (double)GetValue(BarCornerRadiusProperty);
        set => SetValue(BarCornerRadiusProperty, value);
    }

    public bool ShowPlayhead
    {
        get => (bool)GetValue(ShowPlayheadProperty);
        set => SetValue(ShowPlayheadProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize) => new(
        double.IsInfinity(availableSize.Width) ? 240 : availableSize.Width,
        double.IsInfinity(availableSize.Height) ? 44 : availableSize.Height);

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        double width = ActualWidth;
        double height = ActualHeight;

        if (width < 8 || height < 6)
        {
            return;
        }

        float[]? values = Values;

        if (values is null || values.Length == 0)
        {
            // 没有数据时画一条底线，避免控件看起来像坏掉了。
            dc.DrawRoundedRectangle(
                UnplayedBrush ?? DefaultUnplayedBrush,
                null,
                new Rect(0, height - 2, width, 2),
                1,
                1);
            return;
        }

        int count = values.Length;
        double slot = width / count;
        double thickness = Math.Max(1, slot * (1.0 - Math.Clamp(BarGapRatio, 0, 0.8)));
        double radius = Math.Min(Math.Max(0, BarCornerRadius), thickness / 2.0);

        double progress = Math.Clamp(Progress, 0, 1);
        int playedCount = (int)Math.Round(progress * count);

        Brush playedBrush = PlayedBrush ?? DefaultPlayedBrush;
        Brush unplayedBrush = UnplayedBrush ?? DefaultUnplayedBrush;

        for (int i = 0; i < count; i++)
        {
            double value = Math.Clamp(values[i], 0f, 1f);
            double barHeight = Math.Max(2, value * height);
            double x = slot * i + (slot - thickness) / 2.0;
            double barRadius = Math.Min(radius, barHeight / 2.0);

            dc.DrawRoundedRectangle(
                i < playedCount ? playedBrush : unplayedBrush,
                null,
                new Rect(x, height - barHeight, thickness, barHeight),
                barRadius,
                barRadius);
        }

        if (ShowPlayhead && progress > 0 && progress < 1)
        {
            double x = progress * width;
            dc.DrawRectangle(
                PlayheadBrush ?? DefaultPlayheadBrush,
                null,
                new Rect(Math.Clamp(x - 1, 0, Math.Max(0, width - 2)), 0, 2, height));
        }
    }

    private static T Freeze<T>(T freezable) where T : Freezable
    {
        if (freezable.CanFreeze)
        {
            freezable.Freeze();
        }

        return freezable;
    }
}
