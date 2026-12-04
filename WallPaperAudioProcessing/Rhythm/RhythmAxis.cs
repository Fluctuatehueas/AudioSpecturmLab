namespace WallPaperAudioProcessing.Rhythm;

/// <summary>
/// 律动轴。四组值分别对应 <see cref="Model.Records.VisualTransform"/> 的四个分量。
///
/// <para>
/// 为什么位移拆成两个轴：视觉上「左右」和「上下」的观感不同，
/// 允许单独关掉 Y 轴（上下摆动更容易让人晕）。缩放和旋转各只有一个分量。
/// </para>
///
/// <para>
/// ⚠ 枚举值被当作数组下标使用，改动数值会破坏已有代码的兼容性。
/// </para>
/// </summary>
public enum RhythmAxis
{
    /// <summary>缩放倍率，1.0 为原尺寸。</summary>
    Scale = 0,

    /// <summary>水平位移，视口宽度的比例。</summary>
    OffsetX = 1,

    /// <summary>垂直位移，视口高度的比例。</summary>
    OffsetY = 2,

    /// <summary>旋转角度，单位为度。</summary>
    Rotation = 3,
}
