using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AudioWPFDemo.Controls;
using AudioWPFDemo.ViewModels;

namespace AudioWPFDemo;

/// <summary>
/// 主窗口。交互相关的逻辑（拖动进度条、切换绘制模式、拖放文件）放在这里，
/// 数据与播放状态全部由 <see cref="MainViewModel"/> 负责。
/// </summary>
public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;

    public MainWindow()
    {
        InitializeComponent();

        _vm = new MainViewModel();
        DataContext = _vm;

        // 进度条：按下时暂停播放位置对滑块的写入，松开后一次性定位。
        // LostMouseCapture 是兜底：Alt+Tab 等情况下可能收不到 MouseUp。
        PositionSlider.PreviewMouseLeftButtonDown += OnSeekStart;
        PositionSlider.PreviewMouseLeftButtonUp += OnSeekEnd;
        PositionSlider.LostMouseCapture += OnSeekLostCapture;
    }

    private void OnSeekStart(object sender, MouseButtonEventArgs e)
    {
        _vm.IsUserSeeking = true;
    }

    private void OnSeekEnd(object sender, MouseButtonEventArgs e)
    {
        _vm.IsUserSeeking = false;
        _vm.SeekTo(PositionSlider.Value);
    }

    private void OnSeekLostCapture(object sender, MouseEventArgs e)
    {
        if (_vm.IsUserSeeking)
        {
            _vm.IsUserSeeking = false;
            _vm.SeekTo(PositionSlider.Value);
        }
    }

    private void Mode_Checked(object sender, RoutedEventArgs e)
    {
        // XAML 加载期间初始 IsChecked 也会触发 Checked，此时图表控件可能尚未创建。
        if (!IsLoaded || SpectrumChart is null || sender is not RadioButton radio)
        {
            return;
        }

        if (radio.Tag is string tag && Enum.TryParse<AudioBarChartMode>(tag, ignoreCase: true, out AudioBarChartMode mode))
        {
            SpectrumChart.Mode = mode;
        }
    }

    /// <summary>律动盘上切换要演示的轴（缩放 / 位移 / 旋转）。</summary>
    private void RhythmType_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _vm is null || sender is not RadioButton radio)
        {
            return;
        }

        if (radio.Tag is string tag && Enum.TryParse<RhythmPreviewAxis>(tag, ignoreCase: true, out RhythmPreviewAxis axis))
        {
            _vm.RhythmViewModel.Axis = axis;
        }
    }

    private void BandPreset_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _vm is null || sender is not RadioButton radio)
        {
            return;
        }

        if (radio.Tag is string tag && int.TryParse(tag, out int bandCount))
        {
            _vm.SetBandPreset(bandCount);
        }
    }

    private void WindowPreset_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _vm is null || sender is not RadioButton radio)
        {
            return;
        }

        if (radio.Tag is string tag && int.TryParse(tag, out int windowSize))
        {
            _vm.SetWindowSize(windowSize);
        }
    }

    private void EnvelopePreset_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _vm is null || sender is not RadioButton radio)
        {
            return;
        }

        if (radio.Tag is string tag && int.TryParse(tag, out int preset))
        {
            _vm.SetEnvelopePreset(preset);
        }
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop)
            ? DragDropEffects.Copy
            : DragDropEffects.None;

        e.Handled = true;
    }

    private async void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            e.Handled = true;
            await _vm.LoadFileAsync(files[0]);
        }
    }

    private void Window_Closing(object sender, CancelEventArgs e) => _vm.Dispose();
}
