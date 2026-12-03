using WallPaperAudioProcessing.Model.Records;

namespace AudioWPFDemo.ViewModels
{
    /// <summary>
    /// 可以律动的接口类。
    ///
    /// <para>
    /// 实现它，就能在播放循环里收到类库 <c>TransformMapper</c> 算好的三轴变换
    /// （缩放 / 位移 / 旋转），自己决定哪些属性跟着动。
    /// </para>
    /// </summary>
    public interface IRhythmable
    {
        /// <summary>
        /// 律动函数，播放循环里每帧调用。
        /// </summary>
        /// <param name="transform">
        /// 三轴视觉变换。数值已经过各自的包络平滑、软死区和幅度映射，
        /// 直接消费即可，不要再平滑一次。
        /// ⚠ <see cref="VisualTransform.OffsetX"/> / <see cref="VisualTransform.OffsetY"/>
        /// 的单位是视口比例，不是像素，用到 WPF 的 TranslateTransform 时要自己乘上基准尺寸。
        /// </param>
        void OnRhythm(VisualTransform transform);
    }
}
