using CommunityToolkit.Mvvm.ComponentModel;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WallPaperAudioProcessing.Model.Records;

namespace AudioWPFDemo.ViewModels
{
    /// <summary>律动盘上可以单选的三个轴。</summary>
    public enum RhythmPreviewAxis
    {
        /// <summary>缩放，由低频驱动。</summary>
        Scale,

        /// <summary>位移，由中频的变化率驱动，安静时自动回中。</summary>
        Offset,

        /// <summary>旋转，由高频驱动。</summary>
        Rotation,
    }

    /// <summary>
    /// 律动盘的可视化载体：接收三轴变换，但只把当前选中的轴暴露给椭圆，
    /// 这样一次只演示一种律动，便于单独观察、调参。
    ///
    /// <para>
    /// 未选中的轴会输出静息值（缩放 1、位移 0、旋转 0），
    /// 所以切换类型时椭圆不会残留上一种运动。
    /// </para>
    /// </summary>
    public sealed partial class RhythmViewModel : ObservableObject, IRhythmable
    {
        /// <summary>位移预览的换算基准：把「视口比例」换成椭圆周围的像素位移。</summary>
        private const double PreviewExtentPixels = 200;

        private VisualTransform _transform = VisualTransform.Identity;

        /// <summary>当前在律动盘上演示的轴。</summary>
        [ObservableProperty]
        private RhythmPreviewAxis _axis = RhythmPreviewAxis.Scale;

        /// <summary>
        /// 律动盘上显示的图像。默认是项目里的 Deepseek.png，
        /// 用户可通过「更换盘图像」换成任意本地图片。
        /// </summary>
        [ObservableProperty]
        private ImageSource? _rhythmImage = CreateDefaultImage();

        /// <summary>原始缩放倍率（1.0 起）。</summary>
        public double Scale => _transform.Scale;

        /// <summary>原始水平位移（视口比例）。</summary>
        public double OffsetX => _transform.OffsetX;

        /// <summary>原始垂直位移（视口比例）。</summary>
        public double OffsetY => _transform.OffsetY;

        /// <summary>原始旋转角度（度）。</summary>
        public double Rotation => _transform.RotationDegrees;

        /// <summary>椭圆横向缩放（只有选中「缩放」时才变化）。</summary>
        public double RhythmScaleX => Axis == RhythmPreviewAxis.Scale ? _transform.Scale : 1d;

        /// <summary>椭圆纵向缩放（只有选中「缩放」时才变化）。</summary>
        public double RhythmScaleY => Axis == RhythmPreviewAxis.Scale ? _transform.Scale : 1d;

        /// <summary>椭圆水平位移，单位像素（只有选中「位移」时才变化）。</summary>
        public double RhythmOffsetX => Axis == RhythmPreviewAxis.Offset ? _transform.OffsetX * PreviewExtentPixels : 0d;

        /// <summary>椭圆垂直位移，单位像素（只有选中「位移」时才变化）。</summary>
        public double RhythmOffsetY => Axis == RhythmPreviewAxis.Offset ? _transform.OffsetY * PreviewExtentPixels : 0d;

        /// <summary>椭圆旋转角度（只有选中「旋转」时才变化）。</summary>
        public double RhythmRotation => Axis == RhythmPreviewAxis.Rotation ? _transform.RotationDegrees : 0d;

        /// <summary>当前轴的一行读数，卡片右上角显示。</summary>
        public string ValueText => Axis switch
        {
            RhythmPreviewAxis.Scale => $"× {Scale:0.000}",
            RhythmPreviewAxis.Offset => $"{OffsetX * 100:+0.0;-0.0;0.0}% / {OffsetY * 100:+0.0;-0.0;0.0}%",
            _ => $"{Rotation:+0.0;-0.0;0.0}°",
        };

        /// <inheritdoc />
        public void OnRhythm(VisualTransform transform)
        {
            _transform = transform;
            NotifyPreview(all: false);
        }

        partial void OnAxisChanged(RhythmPreviewAxis value) => NotifyPreview(all: true);

        /// <summary>
        /// 广播预览值。每帧只通知当前轴（其余是常量，不用刷）；
        /// 切换轴时全通知一遍，把上一个轴复位成静息值。
        /// </summary>
        /// <param name="all">是否通知全部三个轴。</param>
        private void NotifyPreview(bool all)
        {
            if (all || Axis == RhythmPreviewAxis.Scale)
            {
                OnPropertyChanged(nameof(RhythmScaleX));
                OnPropertyChanged(nameof(RhythmScaleY));
            }

            if (all || Axis == RhythmPreviewAxis.Offset)
            {
                OnPropertyChanged(nameof(RhythmOffsetX));
                OnPropertyChanged(nameof(RhythmOffsetY));
            }

            if (all || Axis == RhythmPreviewAxis.Rotation)
            {
                OnPropertyChanged(nameof(RhythmRotation));
            }

            OnPropertyChanged(nameof(ValueText));
        }

        /// <summary>从本地图片文件更换律动盘图像。</summary>
        /// <param name="path">图片路径，支持 WPF 能解码的格式（PNG / JPG / BMP / GIF / TIFF）。</param>
        public void SetImageFromFile(string path)
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;        // 读完立即释放文件句柄
            image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            image.DecodePixelWidth = 256;                        // 显示尺寸只有 146，不用解全分辨率
            image.UriSource = new Uri(path, UriKind.Absolute);
            image.EndInit();
            image.Freeze();

            RhythmImage = image;
        }

        /// <summary>加载项目自带的默认图片（作为资源编译进程序集）。</summary>
        private static ImageSource CreateDefaultImage()
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri("pack://application:,,,/Deepseek.png", UriKind.Absolute);
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 256;
            image.EndInit();
            image.Freeze();

            return image;
        }
    }
}
