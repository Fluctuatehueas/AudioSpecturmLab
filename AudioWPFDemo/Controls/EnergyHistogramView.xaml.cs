using System.Windows;
using System.Windows.Controls;

namespace AudioWPFDemo.Controls;

/// <summary>
/// 「能量直方图」的 UserControl 外壳：只暴露数据和进度两个属性，
/// 具体绘制交给内部的 <see cref="EnergyHistogram"/>。
///
/// <para>
/// 静态数据来自 <c>MainViewModel.EnergyValues</c>，
/// <see cref="Progress"/> 直接绑播放位置的比例，所以它会跟着进度条走。
/// </para>
/// </summary>
public partial class EnergyHistogramView : UserControl
{
    /// <summary>能量序列（0~1）。</summary>
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values),
        typeof(float[]),
        typeof(EnergyHistogramView),
        new PropertyMetadata(null));

    /// <summary>播放进度（0~1）。</summary>
    public static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(
        nameof(Progress),
        typeof(double),
        typeof(EnergyHistogramView),
        new PropertyMetadata(0d));

    public EnergyHistogramView()
    {
        InitializeComponent();
    }

    /// <summary>能量序列（0~1）。</summary>
    public float[]? Values
    {
        get => (float[]?)GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    /// <summary>播放进度（0~1）。</summary>
    public double Progress
    {
        get => (double)GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }
}
