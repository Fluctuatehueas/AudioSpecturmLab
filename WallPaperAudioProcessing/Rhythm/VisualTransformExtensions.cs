using WallPaperAudioProcessing.Model.Records;

namespace WallPaperAudioProcessing.Rhythm;

/// <summary>
/// <see cref="VisualTransform"/> 的按轴访问辅助。
///
/// <para>
/// 有了它，写通用代码时不用再写四遍 <c>switch</c>：
/// 比如把四个轴统一绑定到某个属性表，可以先用 <see cref="RhythmAxis"/> 循环取值。
/// </para>
/// </summary>
public static class VisualTransformExtensions
{
    /// <summary>
    /// 取某个轴的分量。
    /// </summary>
    /// <param name="transform">视觉变换。</param>
    /// <param name="axis">轴。</param>
    /// <returns>该轴的值，单位见 <see cref="RhythmAxis"/>。</returns>
    /// <exception cref="ArgumentOutOfRangeException">传入了未定义的枚举值。</exception>
    public static float GetAxis(this VisualTransform transform, RhythmAxis axis) => axis switch
    {
        RhythmAxis.Scale => transform.Scale,
        RhythmAxis.OffsetX => transform.OffsetX,
        RhythmAxis.OffsetY => transform.OffsetY,
        RhythmAxis.Rotation => transform.RotationDegrees,
        _ => throw new ArgumentOutOfRangeException(
            nameof(axis), axis, "未定义的律动轴。"),
    };
}
