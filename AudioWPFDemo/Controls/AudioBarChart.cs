using System;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace AudioWPFDemo.Controls;

/// <summary>
/// 柱状图绘制模式。
/// </summary>
public enum AudioBarChartMode
{
    /// <summary>垂直柱：从底部向上生长（可镜像为从中心向两侧）。</summary>
    Vertical,

    /// <summary>水平柱：从左侧向右生长（可镜像为从中心向两侧）。</summary>
    Horizontal,

    /// <summary>圆环柱：沿圆弧均匀排布，从内半径向外生长。</summary>
    Ring,
}

/// <summary>
/// 轻量级、零模板的音频直方图控件：直接重写 <see cref="OnRender"/> 用 <see cref="DrawingContext"/> 绘制，
/// 适合被 60~144 Hz 的播放循环高频刷新。
///
/// <para>
/// 三种绘制模式由 <see cref="Mode"/> 控制；颜色、间距、圆角、标签密度等全部是依赖属性，
/// 可以在资源字典里用 <c>Style</c> 统一调整（见 Themes/AudioBarChart.xaml）。
/// </para>
///
/// <para>
/// 数据约定：<see cref="Values"/> 中每个元素是 0~1 的强度，超出范围会被夹取。
/// 控件本身不做平滑/插值 —— 平滑应由数据层（AudioBarData）完成，这样视觉才和数据一致。
/// </para>
/// </summary>
public sealed class AudioBarChart : FrameworkElement
{
    #region 默认画刷

    private static readonly Brush DefaultBarBrush = Freeze(
        new LinearGradientBrush(
            Color.FromRgb(0x2F, 0x6B, 0xFF),
            Color.FromRgb(0x66, 0xA3, 0xFF),
            90));

    private static readonly Brush DefaultTrackBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xE9, 0xF0, 0xFB)));
    private static readonly Brush DefaultPeakBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B)));
    private static readonly Brush DefaultGridBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xE4, 0xEA, 0xF5)));
    private static readonly Brush DefaultLabelBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x92, 0x9F, 0xB4)));
    private static readonly Brush DefaultCenterPrimaryBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x13, 0x23, 0x3D)));
    private static readonly Brush DefaultCenterSecondaryBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x7C, 0x8A, 0xA0)));
    private static readonly Brush DefaultRingCoreBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xF8, 0xFA, 0xFF)));

    private static readonly Typeface NumericTypeface = new(
        new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    private static readonly Typeface NumericBoldTypeface = new(
        new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    private static readonly Typeface CjkTypeface = new(
        new FontFamily("Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    #endregion

    #region 峰值保持状态

    private float[] _peakValues = Array.Empty<float>();
    private double[] _peakHoldUntil = Array.Empty<double>();
    private double _lastRenderSeconds;

    #endregion

    #region 依赖属性

    /// <summary>柱状图数值（0~1）。传 null 时只绘制坐标网格。</summary>
    public static readonly DependencyProperty ValuesProperty =
        RegisterRender<float[]?>(nameof(Values), null);

    /// <summary>柱子的短标签（如 "60" / "1.2k"）。可空；仅 ShowLabels 为 true 时绘制。</summary>
    public static readonly DependencyProperty LabelsProperty =
        RegisterRender<string[]?>(nameof(Labels), null);

    /// <summary>绘制模式。</summary>
    public static readonly DependencyProperty ModeProperty =
        RegisterRender(nameof(Mode), AudioBarChartMode.Vertical);

    /// <summary>柱体填充画刷。资源字典里可换成任意渐变/图案。</summary>
    public static readonly DependencyProperty BarBrushProperty =
        RegisterRender<Brush?>(nameof(BarBrush), DefaultBarBrush);

    /// <summary>柱体底槽画刷。</summary>
    public static readonly DependencyProperty TrackBrushProperty =
        RegisterRender<Brush?>(nameof(TrackBrush), DefaultTrackBrush);

    /// <summary>峰值保持标记画刷。</summary>
    public static readonly DependencyProperty PeakBrushProperty =
        RegisterRender<Brush?>(nameof(PeakBrush), DefaultPeakBrush);

    /// <summary>网格线画刷。</summary>
    public static readonly DependencyProperty GridBrushProperty =
        RegisterRender<Brush?>(nameof(GridBrush), DefaultGridBrush);

    /// <summary>轴标签画刷。</summary>
    public static readonly DependencyProperty LabelBrushProperty =
        RegisterRender<Brush?>(nameof(LabelBrush), DefaultLabelBrush);

    /// <summary>圆环中心主读数画刷。</summary>
    public static readonly DependencyProperty CenterPrimaryBrushProperty =
        RegisterRender<Brush?>(nameof(CenterPrimaryBrush), DefaultCenterPrimaryBrush);

    /// <summary>圆环中心辅助文本画刷。</summary>
    public static readonly DependencyProperty CenterSecondaryBrushProperty =
        RegisterRender<Brush?>(nameof(CenterSecondaryBrush), DefaultCenterSecondaryBrush);

    /// <summary>圆环中心底板画刷。</summary>
    public static readonly DependencyProperty RingCoreBrushProperty =
        RegisterRender<Brush?>(nameof(RingCoreBrush), DefaultRingCoreBrush);

    /// <summary>垂直/水平模式是否从中心向两侧镜像生长。</summary>
    public static readonly DependencyProperty MirrorProperty =
        RegisterRender(nameof(Mirror), false);

    /// <summary>柱间空隙占单个槽位的比例（0~0.92）。</summary>
    public static readonly DependencyProperty BarGapRatioProperty =
        RegisterRender(nameof(BarGapRatio), 0.32);

    /// <summary>柱体圆角半径（像素）。</summary>
    public static readonly DependencyProperty BarCornerRadiusProperty =
        RegisterRender(nameof(BarCornerRadius), 4.0);

    /// <summary>是否绘制柱体底槽。</summary>
    public static readonly DependencyProperty ShowTrackProperty =
        RegisterRender(nameof(ShowTrack), true);

    /// <summary>是否绘制网格。</summary>
    public static readonly DependencyProperty ShowGridProperty =
        RegisterRender(nameof(ShowGrid), true);

    /// <summary>网格分段数。</summary>
    public static readonly DependencyProperty GridLineCountProperty =
        RegisterRender(nameof(GridLineCount), 4);

    /// <summary>是否绘制频带标签。</summary>
    public static readonly DependencyProperty ShowLabelsProperty =
        RegisterRender(nameof(ShowLabels), true);

    /// <summary>每隔几根柱子绘制一个标签。0 和 1 都表示全部绘制。</summary>
    public static readonly DependencyProperty LabelStrideProperty =
        RegisterRender(nameof(LabelStride), 2);

    /// <summary>是否显示峰值保持标记。</summary>
    public static readonly DependencyProperty ShowPeakHoldProperty =
        RegisterRender(nameof(ShowPeakHold), true);

    /// <summary>峰值保持时间（秒），之后按 <see cref="PeakFallSpeed"/> 回落。</summary>
    public static readonly DependencyProperty PeakHoldSecondsProperty =
        RegisterRender(nameof(PeakHoldSeconds), 0.6);

    /// <summary>峰值回落速度（归一化值/秒）。</summary>
    public static readonly DependencyProperty PeakFallSpeedProperty =
        RegisterRender(nameof(PeakFallSpeed), 0.7);

    /// <summary>圆环起始角度（度，0 为右侧、顺时针增加）。</summary>
    public static readonly DependencyProperty RingStartAngleProperty =
        RegisterRender(nameof(RingStartAngle), 135.0);

    /// <summary>圆环扫过角度（度）。</summary>
    public static readonly DependencyProperty RingSweepAngleProperty =
        RegisterRender(nameof(RingSweepAngle), 270.0);

    /// <summary>圆环内半径占外半径的比例。</summary>
    public static readonly DependencyProperty RingInnerRatioProperty =
        RegisterRender(nameof(RingInnerRatio), 0.46);

    /// <summary>是否在圆环中心绘制平均能量与峰值频带读数。</summary>
    public static readonly DependencyProperty ShowCenterTextProperty =
        RegisterRender(nameof(ShowCenterText), true);

    #endregion

    #region CLR 包装

    public float[]? Values
    {
        get => (float[]?)GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    public string[]? Labels
    {
        get => (string[]?)GetValue(LabelsProperty);
        set => SetValue(LabelsProperty, value);
    }

    public AudioBarChartMode Mode
    {
        get => (AudioBarChartMode)GetValue(ModeProperty);
        set => SetValue(ModeProperty, value);
    }

    public Brush? BarBrush
    {
        get => (Brush?)GetValue(BarBrushProperty);
        set => SetValue(BarBrushProperty, value);
    }

    public Brush? TrackBrush
    {
        get => (Brush?)GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    public Brush? PeakBrush
    {
        get => (Brush?)GetValue(PeakBrushProperty);
        set => SetValue(PeakBrushProperty, value);
    }

    public Brush? GridBrush
    {
        get => (Brush?)GetValue(GridBrushProperty);
        set => SetValue(GridBrushProperty, value);
    }

    public Brush? LabelBrush
    {
        get => (Brush?)GetValue(LabelBrushProperty);
        set => SetValue(LabelBrushProperty, value);
    }

    public Brush? CenterPrimaryBrush
    {
        get => (Brush?)GetValue(CenterPrimaryBrushProperty);
        set => SetValue(CenterPrimaryBrushProperty, value);
    }

    public Brush? CenterSecondaryBrush
    {
        get => (Brush?)GetValue(CenterSecondaryBrushProperty);
        set => SetValue(CenterSecondaryBrushProperty, value);
    }

    public Brush? RingCoreBrush
    {
        get => (Brush?)GetValue(RingCoreBrushProperty);
        set => SetValue(RingCoreBrushProperty, value);
    }

    public bool Mirror
    {
        get => (bool)GetValue(MirrorProperty);
        set => SetValue(MirrorProperty, value);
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

    public bool ShowTrack
    {
        get => (bool)GetValue(ShowTrackProperty);
        set => SetValue(ShowTrackProperty, value);
    }

    public bool ShowGrid
    {
        get => (bool)GetValue(ShowGridProperty);
        set => SetValue(ShowGridProperty, value);
    }

    public int GridLineCount
    {
        get => (int)GetValue(GridLineCountProperty);
        set => SetValue(GridLineCountProperty, value);
    }

    public bool ShowLabels
    {
        get => (bool)GetValue(ShowLabelsProperty);
        set => SetValue(ShowLabelsProperty, value);
    }

    public int LabelStride
    {
        get => (int)GetValue(LabelStrideProperty);
        set => SetValue(LabelStrideProperty, value);
    }

    public bool ShowPeakHold
    {
        get => (bool)GetValue(ShowPeakHoldProperty);
        set => SetValue(ShowPeakHoldProperty, value);
    }

    public double PeakHoldSeconds
    {
        get => (double)GetValue(PeakHoldSecondsProperty);
        set => SetValue(PeakHoldSecondsProperty, value);
    }

    public double PeakFallSpeed
    {
        get => (double)GetValue(PeakFallSpeedProperty);
        set => SetValue(PeakFallSpeedProperty, value);
    }

    public double RingStartAngle
    {
        get => (double)GetValue(RingStartAngleProperty);
        set => SetValue(RingStartAngleProperty, value);
    }

    public double RingSweepAngle
    {
        get => (double)GetValue(RingSweepAngleProperty);
        set => SetValue(RingSweepAngleProperty, value);
    }

    public double RingInnerRatio
    {
        get => (double)GetValue(RingInnerRatioProperty);
        set => SetValue(RingInnerRatioProperty, value);
    }

    public bool ShowCenterText
    {
        get => (bool)GetValue(ShowCenterTextProperty);
        set => SetValue(ShowCenterTextProperty, value);
    }

    #endregion

    #region 布局与渲染

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = double.IsInfinity(availableSize.Width) ? 360 : availableSize.Width;
        double height = double.IsInfinity(availableSize.Height) ? 220 : availableSize.Height;
        return new Size(width, height);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        double width = ActualWidth;
        double height = ActualHeight;

        if (width < 24 || height < 24)
        {
            return;
        }

        float[]? values = Values;
        int count = values?.Length ?? 0;

        UpdatePeakHold(values, count);

        switch (Mode)
        {
            case AudioBarChartMode.Ring:
                DrawRing(dc, width, height, values, count);
                break;

            case AudioBarChartMode.Horizontal:
                DrawLinear(dc, width, height, values, count, horizontal: true);
                break;

            default:
                DrawLinear(dc, width, height, values, count, horizontal: false);
                break;
        }
    }

    private void DrawLinear(DrawingContext dc, double width, double height, float[]? values, int count, bool horizontal)
    {
        string[]? labels = Labels;
        bool hasLabels = ShowLabels && count > 0 && labels is { Length: > 0 };

        double leftPad = horizontal ? (hasLabels ? 46 : 12) : 12;
        const double rightPad = 12;
        const double topPad = 12;
        double bottomPad = horizontal ? 10 : (hasLabels ? 22 : 10);

        Rect plot = new(
            leftPad,
            topPad,
            Math.Max(1, width - leftPad - rightPad),
            Math.Max(1, height - topPad - bottomPad));

        if (ShowGrid)
        {
            Pen gridPen = CreatePen(GridBrush, 1);
            int lines = Math.Max(1, GridLineCount);

            for (int i = 0; i <= lines; i++)
            {
                double fraction = i / (double)lines;

                if (horizontal)
                {
                    double x = plot.X + plot.Width * fraction;
                    dc.DrawLine(gridPen, new Point(x, plot.Y), new Point(x, plot.Bottom));
                }
                else
                {
                    double y = plot.Y + plot.Height * fraction;
                    dc.DrawLine(gridPen, new Point(plot.X, y), new Point(plot.Right, y));
                }
            }
        }

        if (count == 0 || values is null)
        {
            return;
        }

        double slot = (horizontal ? plot.Height : plot.Width) / count;
        double thickness = Math.Max(1, slot * (1.0 - Math.Clamp(BarGapRatio, 0, 0.92)));
        double radius = Math.Max(0, BarCornerRadius);
        int stride = LabelStride > 0 ? LabelStride : 1;

        for (int i = 0; i < count; i++)
        {
            double value = Math.Clamp(values[i], 0f, 1f);
            double peak = Math.Clamp(_peakValues[i], 0f, 1f);

            if (horizontal)
            {
                double y = plot.Y + slot * i + (slot - thickness) / 2.0;

                if (ShowTrack)
                {
                    DrawBar(dc, TrackBrush, new Rect(plot.X, y, plot.Width, thickness), thickness / 2.0);
                }

                double length = plot.Width * value;
                double x = Mirror ? plot.X + (plot.Width - length) / 2.0 : plot.X;

                if (length > 0.4)
                {
                    DrawBar(dc, BarBrush, new Rect(x, y, length, thickness), radius);
                }

                if (ShowPeakHold && peak > 0.01 && PeakBrush is not null)
                {
                    double peakLength = plot.Width * peak;

                    if (Mirror)
                    {
                        double center = plot.X + plot.Width / 2.0;
                        DrawBar(dc, PeakBrush, new Rect(center - peakLength / 2.0 - 1, y, 2.5, thickness), 1.2);
                        DrawBar(dc, PeakBrush, new Rect(center + peakLength / 2.0 - 1.5, y, 2.5, thickness), 1.2);
                    }
                    else
                    {
                        DrawBar(dc, PeakBrush, new Rect(plot.X + peakLength - 1.5, y, 3, thickness), 1.5);
                    }
                }

                if (hasLabels && i % stride == 0)
                {
                    DrawLabel(dc, labels!, plot, slot, i, horizontal: true);
                }
            }
            else
            {
                double x = plot.X + slot * i + (slot - thickness) / 2.0;

                if (ShowTrack)
                {
                    DrawBar(dc, TrackBrush, new Rect(x, plot.Y, thickness, plot.Height), thickness / 2.0);
                }

                double barHeight = plot.Height * value;
                double y = Mirror ? plot.Y + (plot.Height - barHeight) / 2.0 : plot.Bottom - barHeight;

                if (barHeight > 0.4)
                {
                    DrawBar(dc, BarBrush, new Rect(x, y, thickness, barHeight), radius);
                }

                if (ShowPeakHold && peak > 0.01 && PeakBrush is not null)
                {
                    double peakHeight = plot.Height * peak;

                    if (Mirror)
                    {
                        double center = plot.Y + plot.Height / 2.0;
                        DrawBar(dc, PeakBrush, new Rect(x, center - peakHeight / 2.0 - 1, thickness, 2.5), 1.2);
                        DrawBar(dc, PeakBrush, new Rect(x, center + peakHeight / 2.0 - 1.5, thickness, 2.5), 1.2);
                    }
                    else
                    {
                        DrawBar(dc, PeakBrush, new Rect(x, plot.Bottom - peakHeight - 1.5, thickness, 3), 1.5);
                    }
                }

                if (hasLabels && i % stride == 0)
                {
                    DrawLabel(dc, labels!, plot, slot, i, horizontal: false);
                }
            }
        }
    }

    private void DrawLabel(DrawingContext dc, string[] labels, Rect plot, double slot, int index, bool horizontal)
    {
        string text = labels[Math.Min(index, labels.Length - 1)];
        double maxWidth = Math.Max(12, slot * Math.Max(1, LabelStride));
        FormattedText formatted = CreateText(text, 9.5, LabelBrush, NumericTypeface, maxWidth);

        if (horizontal)
        {
            double y = plot.Y + slot * index + (slot - formatted.Height) / 2.0;
            double x = plot.X - 8 - Math.Min(formatted.Width, maxWidth);
            dc.DrawText(formatted, new Point(x, y));
        }
        else
        {
            double x = plot.X + slot * index + (slot - Math.Min(formatted.Width, maxWidth)) / 2.0;
            dc.DrawText(formatted, new Point(x, plot.Bottom + 4));
        }
    }

    private void DrawRing(DrawingContext dc, double width, double height, float[]? values, int count)
    {
        Point center = new(width / 2.0, height / 2.0);
        double outerRadius = Math.Min(width, height) / 2.0 - 18;

        if (outerRadius < 24)
        {
            return;
        }

        double innerRadius = outerRadius * Math.Clamp(RingInnerRatio, 0.08, 0.9);
        double sweep = Math.Clamp(RingSweepAngle, 10, 359.9);
        double startAngle = RingStartAngle;

        if (RingCoreBrush is not null && innerRadius > 4)
        {
            dc.DrawEllipse(RingCoreBrush, null, center, innerRadius - 2, innerRadius - 2);
        }

        if (ShowGrid)
        {
            Pen gridPen = CreatePen(GridBrush, 1);

            for (int i = 1; i <= 3; i++)
            {
                double radius = innerRadius + (outerRadius - innerRadius) * i / 3.0;
                dc.DrawEllipse(null, gridPen, center, radius, radius);
            }
        }

        if (count > 0 && values is not null)
        {
            double slot = sweep / count;
            double gap = slot * Math.Clamp(BarGapRatio, 0, 0.9);
            double halfWidth = (slot - gap) / 2.0;

            for (int i = 0; i < count; i++)
            {
                double middle = startAngle + slot * (i + 0.5);
                double a0 = middle - halfWidth;
                double a1 = middle + halfWidth;

                if (ShowTrack)
                {
                    StreamGeometry? track = CreateAnnularSector(center, innerRadius, outerRadius, a0, a1);

                    if (track is not null)
                    {
                        dc.DrawGeometry(TrackBrush, null, track);
                    }
                }

                double value = Math.Clamp(values[i], 0f, 1f);
                double valueRadius = innerRadius + (outerRadius - innerRadius) * value;

                if (valueRadius > innerRadius + 0.4)
                {
                    StreamGeometry? bar = CreateAnnularSector(center, innerRadius, valueRadius, a0, a1);

                    if (bar is not null)
                    {
                        dc.DrawGeometry(BarBrush, null, bar);
                    }
                }

                double peak = Math.Clamp(_peakValues[i], 0f, 1f);

                if (ShowPeakHold && peak > 0.01 && PeakBrush is not null)
                {
                    double peakRadius = innerRadius + (outerRadius - innerRadius) * peak;
                    StreamGeometry? peakGeometry = CreateAnnularSector(
                        center,
                        Math.Max(innerRadius, peakRadius - 1.5),
                        Math.Min(outerRadius, peakRadius + 1.5),
                        a0,
                        a1);

                    if (peakGeometry is not null)
                    {
                        dc.DrawGeometry(PeakBrush, null, peakGeometry);
                    }
                }
            }
        }

        if (ShowCenterText && count > 0 && values is not null)
        {
            DrawRingCenter(dc, center, innerRadius, values, count);
        }
    }

    private void DrawRingCenter(DrawingContext dc, Point center, double innerRadius, float[] values, int count)
    {
        if (innerRadius < 34)
        {
            return;
        }

        double sum = 0;
        int peakIndex = 0;
        float peakValue = -1f;

        for (int i = 0; i < count; i++)
        {
            float value = Math.Clamp(values[i], 0f, 1f);
            sum += value;

            if (value > peakValue)
            {
                peakValue = value;
                peakIndex = i;
            }
        }

        double average = sum / count;
        double bigSize = Math.Clamp(innerRadius * 0.36, 13, 30);

        FormattedText percent = CreateText(
            $"{average * 100:0}%", bigSize, CenterPrimaryBrush ?? LabelBrush, NumericBoldTypeface);

        FormattedText caption = CreateText(
            "平均能量", Math.Max(9, bigSize * 0.34), CenterSecondaryBrush ?? LabelBrush, CjkTypeface);

        double totalHeight = percent.Height + caption.Height + 4;
        double top = center.Y - totalHeight / 2.0 - 2;

        dc.DrawText(percent, new Point(center.X - percent.Width / 2.0, top));
        dc.DrawText(caption, new Point(center.X - caption.Width / 2.0, top + percent.Height + 2));

        string[]? labels = Labels;
        if (innerRadius > 62 && labels is { Length: > 0 } && peakIndex < labels.Length)
        {
            FormattedText peakLine = CreateText(
                $"峰值 {labels[peakIndex]}", 10, CenterSecondaryBrush ?? LabelBrush, CjkTypeface);

            dc.DrawText(peakLine, new Point(center.X - peakLine.Width / 2.0, top + totalHeight + 4));
        }
    }

    #endregion

    #region 峰值保持

    private void UpdatePeakHold(float[]? values, int count)
    {
        double now = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        double deltaSeconds = _lastRenderSeconds <= 0 ? 0 : Math.Clamp(now - _lastRenderSeconds, 0, 0.25);
        _lastRenderSeconds = now;

        if (_peakValues.Length != count || _peakHoldUntil.Length != count)
        {
            _peakValues = new float[count];
            _peakHoldUntil = new double[count];
        }

        if (!ShowPeakHold || values is null)
        {
            Array.Clear(_peakValues);
            return;
        }

        for (int i = 0; i < count; i++)
        {
            float value = Math.Clamp(values[i], 0f, 1f);

            if (value >= _peakValues[i])
            {
                _peakValues[i] = value;
                _peakHoldUntil[i] = now + Math.Max(0, PeakHoldSeconds);
            }
            else if (now > _peakHoldUntil[i])
            {
                _peakValues[i] = Math.Max(value, _peakValues[i] - (float)(PeakFallSpeed * deltaSeconds));
            }
        }
    }

    #endregion

    #region 绘制辅助

    private FormattedText CreateText(
        string text,
        double size,
        Brush? brush,
        Typeface typeface,
        double maxWidth = double.PositiveInfinity)
    {
        var formatted = new FormattedText(
            text ?? string.Empty,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            typeface,
            size,
            brush ?? LabelBrush ?? Brushes.Transparent,
            VisualTreeHelper.GetDpi(this).PixelsPerDip)
        {
            Trimming = TextTrimming.CharacterEllipsis,
        };

        if (!double.IsInfinity(maxWidth))
        {
            formatted.MaxTextWidth = maxWidth;
        }

        return formatted;
    }

    private static Pen CreatePen(Brush? brush, double thickness)
    {
        var pen = new Pen(brush ?? Brushes.Transparent, thickness);

        // 主题画刷可能被换成带绑定/动画的实例，冻结不了就退回非冻结状态。
        if (pen.CanFreeze)
        {
            pen.Freeze();
        }

        return pen;
    }

    private static void DrawBar(DrawingContext dc, Brush? brush, Rect rect, double radius)
    {
        if (brush is null || rect.Width <= 0.2 || rect.Height <= 0.2)
        {
            return;
        }

        double actualRadius = Math.Min(Math.Max(0, radius), Math.Min(rect.Width, rect.Height) / 2.0);
        dc.DrawRoundedRectangle(brush, null, rect, actualRadius, actualRadius);
    }

    /// <summary>
    /// 构造一段圆环扇形（内半径 r0 → 外半径 r1，角度区间 a0 → a1）。
    /// 角度单位为度，0 度指向右侧，顺时针为正（与 WPF 屏幕坐标一致）。
    /// </summary>
    private static StreamGeometry? CreateAnnularSector(
        Point center,
        double innerRadius,
        double outerRadius,
        double startAngleDegrees,
        double endAngleDegrees)
    {
        if (outerRadius <= innerRadius + 0.05 || endAngleDegrees <= startAngleDegrees)
        {
            return null;
        }

        double start = startAngleDegrees * Math.PI / 180.0;
        double end = endAngleDegrees * Math.PI / 180.0;
        bool isLargeArc = endAngleDegrees - startAngleDegrees > 180;

        Point outerStart = PointOnCircle(center, outerRadius, start);
        Point outerEnd = PointOnCircle(center, outerRadius, end);
        Point innerEnd = PointOnCircle(center, innerRadius, end);
        Point innerStart = PointOnCircle(center, innerRadius, start);

        var geometry = new StreamGeometry();

        using (StreamGeometryContext context = geometry.Open())
        {
            context.BeginFigure(outerStart, isFilled: true, isClosed: true);
            context.ArcTo(outerEnd, new Size(outerRadius, outerRadius), 0, isLargeArc, SweepDirection.Clockwise, true, false);
            context.LineTo(innerEnd, true, false);
            context.ArcTo(innerStart, new Size(innerRadius, innerRadius), 0, isLargeArc, SweepDirection.Counterclockwise, true, false);
        }

        geometry.Freeze();
        return geometry;
    }

    private static Point PointOnCircle(Point center, double radius, double radians)
        => new(center.X + radius * Math.Cos(radians), center.Y + radius * Math.Sin(radians));

    private static T Freeze<T>(T freezable) where T : Freezable
    {
        if (freezable.CanFreeze)
        {
            freezable.Freeze();
        }

        return freezable;
    }

    private static DependencyProperty RegisterRender<T>(string name, T defaultValue)
        => DependencyProperty.Register(
            name,
            typeof(T),
            typeof(AudioBarChart),
            new FrameworkPropertyMetadata(defaultValue, FrameworkPropertyMetadataOptions.AffectsRender));

    #endregion
}
