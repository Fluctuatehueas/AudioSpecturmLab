namespace WallPaperAudioProcessing.Model.Records;

/// <summary>
/// 某一时刻的视觉变换参数。渲染层直接消费这个。
///
/// <para>
/// 是 <c>readonly record struct</c>：值类型，不分配堆内存，可以每帧返回。
/// 用 record 是为了拿到值相等和 <c>ToString</c>，调试时打日志方便。
/// </para>
///
/// <para>
/// ⚠ <b>缩放的作用点应该是画面中心</b>，不是左上角。
/// 绕左上角缩放会把画面整体推向右下，那不是「呼吸」而是「漂移」。
/// </para>
///
/// <para>
/// 线程约定：值类型，拷贝即传值，无共享状态。
/// </para>
/// </summary>
/// <param name="Scale">
/// 缩放倍率。1.0 = 原尺寸。默认映射下范围是 [1.0, 1.35] ——
/// 刻意不允许小于 1，否则壁纸边缘会露出背景。
/// </param>
/// <param name="OffsetX">
/// 水平位移，单位是<b>视口宽度的比例</b>，不是像素。
/// 0.035 表示右移 3.5% 视口宽度，负值左移。
/// 用比例而不是像素，是为了让 1080p 和 4K 下的观感一致。
/// </param>
/// <param name="OffsetY">
/// 垂直位移，单位是<b>视口高度的比例</b>。正值向下。
/// </param>
/// <param name="RotationDegrees">旋转角度，单位是度。正值顺时针（WPF 约定）。</param>
public readonly record struct VisualTransform(
    float Scale,
    float OffsetX,
    float OffsetY,
    float RotationDegrees)
{
    /// <summary>静止状态：原尺寸、不偏移、不旋转。</summary>
    public static VisualTransform Identity => new(1f, 0f, 0f, 0f);

    /// <summary>
    /// 是否与静止状态完全相同。用来跳过无意义的渲染更新。
    ///
    /// <para>
    /// ⚠ 用精确比较而不是容差比较，因为这里问的是「这一帧有没有必要刷新」，
    /// 差一点点也是差，该刷就刷。别把它当「视觉上是否可分辨」用。
    /// </para>
    /// </summary>
    public bool IsIdentity => Scale == 1f && OffsetX == 0f && OffsetY == 0f && RotationDegrees == 0f;

    /// <summary>
    /// 把缩放和位移合成一个 3×2 仿射矩阵，顺序是「先缩放，再平移」。
    ///
    /// <para>
    /// 直接给 WPF 用：
    /// </para>
    /// <code>
    /// var t = mapper.Map(seconds);
    /// transform.Matrix = t.ToAffineMatrix();
    /// </code>
    ///
    /// <para>
    /// ⚠ 这里<b>不含旋转</b>。旋转必须绕画面中心，而绕中心旋转需要先平移到原点再转回来，
    /// 那是一个 3×3 矩阵才能表达的操作（WPF 的 <c>Matrix</c> 是 3×2，只够表示
    /// 仿射变换中的平移 + 线性部分，旋转要自己算）。硬塞进来会让矩心错位，
    /// 不如分开：位移缩放用这个矩阵，旋转用 <c>RotateTransform</c> 配合
    /// <c>RenderTransformOrigin="0.5,0.5"</c>。
    /// </para>
    /// </summary>
    /// <returns>矩阵 (M11, M12, M21, M22, OffsetX, OffsetY)。</returns>
    public (double M11, double M12, double M21, double M22, double OffsetX, double OffsetY)
        ToAffineMatrix() => (Scale, 0, 0, Scale, OffsetX, OffsetY);

    /// <summary>一行摘要，日志和调试用。</summary>
    public override string ToString()
        => $"scale {Scale:0.0000}  offset ({OffsetX:+0.0000;-0.0000;0.0000}, " +
           $"{OffsetY:+0.0000;-0.0000;0.0000})  rot {RotationDegrees:+0.00;-0.00;0.00}°";
}
